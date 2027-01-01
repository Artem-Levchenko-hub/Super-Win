using System.IO;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace PravVyd.Infrastructure;

internal interface IPunctuationEncoder
{
    void AppendWord(ReadOnlySpan<char> word, List<int> ids);
    ReadOnlySpan<float> Output(int index);
    void Forward(ReadOnlySpan<int> ids);
}

/// <summary>Общая часть двух трёхслойных BERT. Буферы переиспользуются только на потоке модели.</summary>
internal sealed class BertEncoder : IPunctuationEncoder
{
    public const int Width = 312;
    private const int Middle = 600, Heads = 12, Head = Width / Heads, Max = 64;
    private readonly Dictionary<string, int> _tokens;
    public string[] Words { get; }
    private readonly byte[] _embeddings;
    private readonly float[] _scales, _positions;
    private readonly Norm _inputNorm;
    private readonly Block[] _blocks;
    private readonly float[] _x = new float[Max * Width], _q = new float[Max * Width],
        _k = new float[Max * Width], _v = new float[Max * Width], _a = new float[Max * Width];
    private readonly float[] _temp = new float[Middle];

    internal sealed record Norm(float[] Weight, float[] Bias);
    internal sealed record Dense(float[] Weight, float[] Bias);
    private sealed record Block(Dense Q, Dense K, Dense V, Dense Attention, Norm AttentionNorm,
        Dense Intermediate, Dense Output, Norm OutputNorm);

    internal static BinaryReader Open(string name) => new(Assembly.GetExecutingAssembly()
        .GetManifestResourceStream("PravVyd.Resources." + name)
        ?? throw new InvalidDataException("Нет локальной модели"));

    internal static float[] Read(BinaryReader reader, int count)
    {
        var data = new float[count];
        reader.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()));
        return data;
    }

    internal static Norm Normalization(BinaryReader reader) => new(Read(reader, Width), Read(reader, Width));

    internal static Dense Linear(BinaryReader reader, int input = Width, int output = Width)
    {
        var scale = Read(reader, output);
        var matrix = new float[output * input];
        var bytes = reader.ReadBytes(matrix.Length);
        if (bytes.Length != matrix.Length) throw new EndOfStreamException();
        for (int row = 0; row < output; row++)
            for (int i = row * input; i < (row + 1) * input; i++)
                matrix[i] = (sbyte)bytes[i] * scale[row];
        return new Dense(matrix, Read(reader, output));
    }

    // У модели пропущенного слова перед позициями хранятся также смещения выходного словаря.
    public BertEncoder(BinaryReader reader, uint magic, int vocabBytes, int vocabCount,
        int positions, Span<float> outputBias = default)
    {
        if (reader.ReadUInt32() != magic || reader.ReadInt32() != vocabBytes || positions > Max)
            throw new InvalidDataException("Формат модели");
        Words = Encoding.UTF8.GetString(reader.ReadBytes(vocabBytes)).TrimEnd('\n').Split('\n');
        if (Words.Length != vocabCount || Words[2] != "[CLS]" || Words[3] != "[SEP]" || Words[4] != "[MASK]")
            throw new InvalidDataException("Словарь модели");
        _tokens = new(vocabCount, StringComparer.Ordinal);
        for (int i = 0; i < vocabCount; i++) _tokens[Words[i]] = i;
        _scales = Read(reader, vocabCount);
        _embeddings = reader.ReadBytes(vocabCount * Width);
        reader.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(outputBias));
        _positions = Read(reader, positions * Width);
        _inputNorm = Normalization(reader);
        _blocks = new Block[3];
        for (int i = 0; i < _blocks.Length; i++)
            _blocks[i] = new(Linear(reader), Linear(reader), Linear(reader), Linear(reader), Normalization(reader),
                Linear(reader, Width, Middle), Linear(reader, Middle, Width), Normalization(reader));
    }

    // WordPiece. При неизвестной части меняем всё слово на один UNK.
    public void AppendWord(ReadOnlySpan<char> word, List<int> ids) => AppendWord(_tokens, word, ids);

    internal static void AppendWord(Dictionary<string, int> tokens, ReadOnlySpan<char> word, List<int> ids)
    {
        var start = ids.Count;
        for (int offset = 0; offset < word.Length;)
        {
            int end = word.Length;
            int id = 1;
            for (; end > offset; end--)
                if (tokens.TryGetValue((offset > 0 ? "##" : "") + word[offset..end].ToString(), out id))
                    break;
            if (end == offset)
            {
                ids.RemoveRange(start, ids.Count - start);
                ids.Add(1);
                return;
            }
            ids.Add(id);
            offset = end;
        }
    }

    public List<int> Tokenize(string text)
    {
        var ids = new List<int>();
        foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int n = part.Length;
            while (n > 0 && char.IsPunctuation(part[n - 1])) n--;
            AppendWord(part.AsSpan(0, n), ids);
            for (; n < part.Length; n++) ids.Add(_tokens.GetValueOrDefault(part[n].ToString(), 1));
        }
        return ids;
    }

    public ReadOnlySpan<float> Output(int index) => Row(_x, index);

    void IPunctuationEncoder.Forward(ReadOnlySpan<int> ids) => Forward(ids);

    public void Forward(ReadOnlySpan<int> ids, int mask = -1)
    {
        int n = ids.Length;
        for (int i = 0; i < n; i++)
        {
            var x = Row(_x, i);
            Embedding(ids[i], x);
            Add(x, Row(_positions, i));
            Normalize(x, _inputNorm);
        }
        for (int i = 0; i < _blocks.Length; i++)
            Encode(_blocks[i], n, i == _blocks.Length - 1 ? mask : -1);
    }

    public void Embedding(int id, Span<float> row)
    {
        float scale = _scales[id];
        var bytes = _embeddings.AsSpan(id * Width, Width);
        for (int j = 0; j < Width; j++) row[j] = (sbyte)bytes[j] * scale;
    }

    private static Span<float> Row(float[] matrix, int row) => matrix.AsSpan(row * Width, Width);

    private void Encode(Block b, int n, int only)
    {
        for (int i = 0; i < n; i++)
        {
            var x = Row(_x, i);
            if (only < 0 || i == only) Project(x, b.Q, Row(_q, i));
            Project(x, b.K, Row(_k, i));
            Project(x, b.V, Row(_v, i));
        }
        // Для прогноза слова в последнем слое нужен только MASK. Для пунктуации — все позиции.
        Span<float> scores = stackalloc float[Max];
        for (int i = 0; i < n; i++)
        {
            if (only >= 0 && i != only) continue;
            var output = Row(_a, i);
            output.Clear();
            for (int h = 0; h < Heads; h++)
            {
                var query = Row(_q, i).Slice(h * Head, Head);
                float largest = float.NegativeInfinity;
                for (int j = 0; j < n; j++)
                {
                    scores[j] = Dot(query, Row(_k, j).Slice(h * Head, Head)) / MathF.Sqrt(Head);
                    largest = Math.Max(largest, scores[j]);
                }
                float sum = 0;
                for (int j = 0; j < n; j++) sum += scores[j] = MathF.Exp(scores[j] - largest);
                var part = output.Slice(h * Head, Head);
                for (int j = 0; j < n; j++)
                {
                    var value = Row(_v, j).Slice(h * Head, Head);
                    float p = scores[j] / sum;
                    for (int d = 0; d < Head; d++) part[d] += p * value[d];
                }
            }
            var x = Row(_x, i);
            var residual = Row(_q, i);
            Project(output, b.Attention, residual);
            Add(x, residual);
            Normalize(x, b.AttentionNorm);
            Project(x, b.Intermediate, _temp);
            Gelu(_temp);
            Project(_temp, b.Output, residual);
            Add(x, residual);
            Normalize(x, b.OutputNorm);
        }
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count)
            sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        float value = Vector.Sum(sum);
        for (; i < a.Length; i++) value += a[i] * b[i];
        return value;
    }

    public static void Project(ReadOnlySpan<float> x, Dense layer, Span<float> y)
    {
        for (int j = 0; j < y.Length; j++)
            y[j] = layer.Bias[j] + Dot(x, layer.Weight.AsSpan(j * x.Length, x.Length));
    }

    private static void Add(Span<float> to, ReadOnlySpan<float> add)
    {
        for (int i = 0; i < to.Length; i++) to[i] += add[i];
    }

    public static void Normalize(Span<float> x, Norm norm)
    {
        float sum = 0;
        foreach (float v in x) sum += v;
        float mean = sum / x.Length, variance = 0;
        foreach (float v in x) variance += (v - mean) * (v - mean);
        float scale = 1 / MathF.Sqrt(variance / x.Length + 1e-12f);
        for (int i = 0; i < x.Length; i++) x[i] = (x[i] - mean) * scale * norm.Weight[i] + norm.Bias[i];
    }

    public static void Gelu(Span<float> x)
    {
        for (int i = 0; i < x.Length; i++)
        {
            float v = x[i];
            x[i] = 0.5f * v * (1 + MathF.Tanh(0.79788456f * (v + 0.044715f * v * v * v)));
        }
    }
}
