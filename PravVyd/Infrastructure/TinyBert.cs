using System.IO;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace PravVyd.Infrastructure;

/// <summary>RuBERT-tiny для одного пропуска. Один экземпляр принадлежит одному рабочему потоку.</summary>
internal sealed class TinyBert
{
    private const int Width = 312, Middle = 600, Heads = 12, Head = Width / Heads, Max = 48, Vocab = 29564;
    private readonly Dictionary<string, int> _tokens;
    private readonly string[] _words;
    private readonly byte[] _embeddings;
    private readonly float[] _scales, _bias, _positions;
    private readonly int[] _russian, _english;
    private readonly Norm _inputNorm, _finalNorm;
    private readonly Block[] _blocks;
    private readonly Dense _transform;
    private readonly float[] _x = new float[Max * Width], _q = new float[Max * Width],
        _k = new float[Max * Width], _v = new float[Max * Width], _a = new float[Max * Width];
    private readonly float[] _temp = new float[Middle], _embedding = new float[Width];

    private sealed record Norm(float[] Weight, float[] Bias);
    private sealed record Dense(float[] Weight, float[] Bias);
    private sealed record Block(Dense Q, Dense K, Dense V, Dense Attention, Norm AttentionNorm,
        Dense Intermediate, Dense Output, Norm OutputNorm);

    internal readonly record struct Choice(string Word, float Score);

    public TinyBert()
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("PravVyd.Resources.ru-en.pvb")
            ?? throw new InvalidDataException("Нет локальной модели");
        using var reader = new BinaryReader(resource);
        if (reader.ReadUInt32() != 0x31425650 || reader.ReadInt32() != 241082)
            throw new InvalidDataException("Формат модели");
        _words = Encoding.UTF8.GetString(reader.ReadBytes(241082)).TrimEnd('\n').Split('\n');
        if (_words.Length != Vocab || _words[4] != "[MASK]")
            throw new InvalidDataException("Словарь модели");
        _tokens = new(Vocab, StringComparer.Ordinal);
        for (int i = 0; i < Vocab; i++) _tokens[_words[i]] = i;
        _russian = Enumerable.Range(0, Vocab).Where(i => _words[i].All(c =>
            c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё')).ToArray();
        _english = Enumerable.Range(0, Vocab).Where(i => _words[i].All(char.IsAsciiLetter)).ToArray();

        float[] Read(int count)
        {
            var data = new float[count];
            reader.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()));
            return data;
        }
        Norm Normalization() => new(Read(Width), Read(Width));
        Dense Linear(int input = Width, int output = Width)
        {
            var scale = Read(output);
            var matrix = new float[output * input];
            var bytes = reader.ReadBytes(matrix.Length);
            if (bytes.Length != matrix.Length) throw new EndOfStreamException();
            for (int row = 0; row < output; row++)
                for (int i = row * input; i < (row + 1) * input; i++)
                    matrix[i] = (sbyte)bytes[i] * scale[row];
            return new Dense(matrix, Read(output));
        }

        _scales = Read(Vocab);
        _embeddings = reader.ReadBytes(Vocab * Width);
        _bias = Read(Vocab);
        _positions = Read(Max * Width);
        _inputNorm = Normalization();
        _blocks = new Block[3];
        for (int i = 0; i < _blocks.Length; i++)
            _blocks[i] = new(Linear(), Linear(), Linear(), Linear(), Normalization(),
                Linear(Width, Middle), Linear(Middle, Width), Normalization());
        _transform = Linear();
        _finalNorm = Normalization();
        if (resource.ReadByte() != -1) throw new InvalidDataException("Размер модели");
    }

    // WordPiece с сохранением регистра. Обрабатываются только обычные слова RU/EN и пунктуация.
    private List<int> Tokenize(string text)
    {
        var ids = new List<int>();
        foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int n = part.Length;
            while (n > 0 && char.IsPunctuation(part[n - 1])) n--;
            var start = ids.Count;
            for (int offset = 0; offset < n;)
            {
                int end = n;
                int id = 1;
                for (; end > offset; end--)
                    if (_tokens.TryGetValue((offset > 0 ? "##" : "") + part[offset..end], out id))
                        break;
                if (end == offset)
                {
                    ids.RemoveRange(start, ids.Count - start);
                    ids.Add(1);
                    break;
                }
                ids.Add(id);
                offset = end;
            }
            for (; n < part.Length; n++) ids.Add(_tokens.GetValueOrDefault(part[n].ToString(), 1));
        }
        return ids;
    }

    public Choice[] Predict(string before, string after, bool russian, int tokenLimit)
    {
        var left = Tokenize(before);
        var right = Tokenize(after);
        int budget = Math.Clamp(tokenLimit, 6, Max) - 4;
        int r = Math.Min(right.Count, budget / 2);
        int l = Math.Min(left.Count, budget - r);
        Span<int> ids = stackalloc int[Max];
        int n = 0;
        ids[n++] = 2; // CLS
        for (int i = left.Count - l; i < left.Count; i++) ids[n++] = left[i];
        int mask = n;
        ids[n++] = 4;
        for (int i = 0; i < r; i++) ids[n++] = right[i];
        ids[n++] = 18; // .
        ids[n++] = 3;  // SEP
        for (int i = 0; i < n; i++)
        {
            var x = Row(_x, i);
            Embedding(ids[i], x);
            Add(x, Row(_positions, i));
            Normalize(x, _inputNorm);
        }
        for (int i = 0; i < _blocks.Length; i++)
            Encode(_blocks[i], n, i == _blocks.Length - 1 ? mask : -1);

        var z = _temp.AsSpan(0, Width);
        Project(Row(_x, mask), _transform, z);
        Gelu(z);
        Normalize(z, _finalNorm);
        // Веса выхода совпадают с таблицей входных эмбеддингов. В памяти она остаётся int8.
        var top = new PriorityQueue<Choice, float>(32);
        foreach (var id in russian ? _russian : _english)
        {
            if (l > 0 && char.IsUpper(_words[id][0])) continue;
            Embedding(id, _embedding);
            var score = Dot(z, _embedding) + _bias[id];
            if (top.Count == 32 && score <= top.Peek().Score) continue;
            if (top.Count == 32) top.Dequeue();
            top.Enqueue(new Choice(_words[id], score), score);
        }
        var result = new Choice[top.Count];
        for (int i = result.Length - 1; i >= 0; i--) result[i] = top.Dequeue();
        return result;
    }

    private void Embedding(int id, Span<float> row)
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
        // В последнем слое нужен только выход MASK. Все K и V уже посчитаны.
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

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count)
            sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        float value = Vector.Sum(sum);
        for (; i < a.Length; i++) value += a[i] * b[i];
        return value;
    }

    private static void Project(ReadOnlySpan<float> x, Dense layer, Span<float> y)
    {
        for (int j = 0; j < y.Length; j++)
            y[j] = layer.Bias[j] + Dot(x, layer.Weight.AsSpan(j * x.Length, x.Length));
    }

    private static void Add(Span<float> to, ReadOnlySpan<float> add)
    {
        for (int i = 0; i < to.Length; i++) to[i] += add[i];
    }

    private static void Normalize(Span<float> x, Norm norm)
    {
        float sum = 0;
        foreach (float v in x) sum += v;
        float mean = sum / x.Length, variance = 0;
        foreach (float v in x) variance += (v - mean) * (v - mean);
        float scale = 1 / MathF.Sqrt(variance / x.Length + 1e-12f);
        for (int i = 0; i < x.Length; i++) x[i] = (x[i] - mean) * scale * norm.Weight[i] + norm.Bias[i];
    }

    private static void Gelu(Span<float> x)
    {
        for (int i = 0; i < x.Length; i++)
        {
            float v = x[i];
            x[i] = 0.5f * v * (1 + MathF.Tanh(0.79788456f * (v + 0.044715f * v * v * v)));
        }
    }
}
