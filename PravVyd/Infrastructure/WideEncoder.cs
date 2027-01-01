using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;
using static PravVyd.Infrastructure.BertEncoder;

namespace PravVyd.Infrastructure;

/// <summary>Дополнительная модель для компьютеров с AVX-512 BW. Матрицы и активации
/// умножаются целочисленно. Поток клавиатуры не ждёт расчёта.</summary>
internal sealed class WideEncoder : IPunctuationEncoder
{
    public const int Size = 768;
    private const int Inner = 3072, Head = 64, Max = 64, Words = 88311;
    private readonly Dictionary<string, int> _tokens;
    private readonly byte[] _embeddings;
    private readonly float[] _scales, _positions;
    private readonly Norm _normalization;
    private readonly Block[] _blocks = new Block[12];
    private readonly float[] _x = new float[Max * Size], _q = new float[Max * Size],
        _k = new float[Max * Size], _v = new float[Max * Size], _a = new float[Max * Size],
        _temp = new float[Max * Inner];
    private readonly byte[] _quantized = new byte[Max * Inner];
    private readonly float[] _low = new float[Max], _step = new float[Max];

    private sealed record Matrix(float[] Scale, float[] Sum, byte[] Weights, float[] Bias);
    private sealed record Block(Matrix Q, Matrix K, Matrix V, Matrix Attention, Norm AttentionNorm,
        Matrix Intermediate, Matrix Output, Norm OutputNorm);
    internal static bool Supported => Avx512BW.IsSupported;

    internal WideEncoder(BinaryReader reader)
    {
        if (!Supported) throw new PlatformNotSupportedException();
        const int vocabBytes = 1423559;
        if (reader.ReadUInt32() != 0x314C5650 || reader.ReadInt32() != vocabBytes)
            throw new InvalidDataException("Формат старшей модели");
        var words = Encoding.UTF8.GetString(reader.ReadBytes(vocabBytes)).TrimEnd('\n').Split('\n');
        if (words.Length != Words || words[2] != "[CLS]" || words[3] != "[SEP]")
            throw new InvalidDataException("Словарь старшей модели");
        _tokens = new(Words, StringComparer.Ordinal);
        for (int i = 0; i < Words; i++) _tokens[words[i]] = i;
        _scales = Read(reader, Words);
        _embeddings = reader.ReadBytes(Words * Size);
        _positions = Read(reader, Max * Size);
        _normalization = Normal();
        for (int i = 0; i < _blocks.Length; i++)
            _blocks[i] = new(Layer(), Layer(), Layer(), Layer(), Normal(),
                Layer(Size, Inner), Layer(Inner, Size), Normal());

        Norm Normal() => new(Read(reader, Size), Read(reader, Size));
        Matrix Layer(int input = Size, int output = Size)
        {
            var scale = Read(reader, output);
            var sum = new float[output];
            for (int i = 0; i < output; i++) sum[i] = reader.ReadInt32();
            var packed = reader.ReadBytes(input * output);
            return new(scale, sum, packed, Read(reader, output));
        }
    }

    public void AppendWord(ReadOnlySpan<char> word, List<int> ids) => BertEncoder.AppendWord(_tokens, word, ids);

    public ReadOnlySpan<float> Output(int index) => Row(_x, index);
    private static Span<float> Row(float[] matrix, int i) => matrix.AsSpan(i * Size, Size);

    public void Forward(ReadOnlySpan<int> ids)
    {
        int n = ids.Length;
        for (int i = 0; i < n; i++)
        {
            int token = ids[i];
            var x = Row(_x, i);
            var w = _embeddings.AsSpan(token * Size, Size);
            float scale = _scales[token];
            for (int j = 0; j < Size; j++) x[j] = (sbyte)w[j] * scale + _positions[i * Size + j];
            Normalize(x, _normalization);
        }
        foreach (var block in _blocks) Encode(block, n);
    }

    private void Encode(Block b, int n)
    {
        Prepare(_x, n, Size);
        Mat(b.Q, n, Size, _q);
        Mat(b.K, n, Size, _k);
        Mat(b.V, n, Size, _v);
        Span<float> scores = stackalloc float[Max];
        for (int i = 0; i < n; i++)
        {
            var output = Row(_a, i);
            output.Clear();
            for (int h = 0; h < Size; h += Head)
            {
                var query = Row(_q, i).Slice(h, Head);
                float largest = float.NegativeInfinity;
                for (int j = 0; j < n; j++)
                {
                    scores[j] = Dot(query, Row(_k, j).Slice(h, Head)) * .125f;
                    largest = Math.Max(largest, scores[j]);
                }
                float sum = 0;
                for (int j = 0; j < n; j++) sum += scores[j] = MathF.Exp(scores[j] - largest);
                var part = output.Slice(h, Head);
                for (int j = 0; j < n; j++)
                {
                    var value = Row(_v, j).Slice(h, Head);
                    float p = scores[j] / sum;
                    for (int d = 0; d < Head; d++) part[d] += p * value[d];
                }
            }
        }
        Prepare(_a, n, Size);
        Mat(b.Attention, n, Size, _q);
        Residual(n, b.AttentionNorm);
        Prepare(_x, n, Size);
        Mat(b.Intermediate, n, Size, _temp);
        Gelu(_temp.AsSpan(0, n * Inner));
        Prepare(_temp, n, Inner);
        Mat(b.Output, n, Inner, _q);
        Residual(n, b.OutputNorm);
    }

    private void Residual(int n, Norm norm)
    {
        for (int i = 0; i < n; i++)
        {
            var x = Row(_x, i);
            var r = Row(_q, i);
            for (int d = 0; d < Size; d++) x[d] += r[d];
            Normalize(x, norm);
        }
    }

    // 0..127 на входе и -127..127 у весов. Сумма двух произведений всегда помещается в short.
    private void Prepare(float[] source, int n, int width)
    {
        for (int i = 0; i < n; i++)
        {
            var row = source.AsSpan(i * width, width);
            float min = 0, max = 0;
            foreach (float x in row) { min = MathF.Min(min, x); max = MathF.Max(max, x); }
            float scale = MathF.Max(max - min, 1e-8f) / 127f;
            _low[i] = min;
            _step[i] = scale;
            var bytes = _quantized.AsSpan(i * width, width);
            float inv = 1f / scale;
            for (int k = 0; k < width; k++) bytes[k] = (byte)((row[k] - min) * inv + .5f);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<int> Dot4(int x, Vector512<sbyte> w) =>
        Avx512BW.MultiplyAddAdjacent(Avx512BW.MultiplyAddAdjacent(Vector512.Create(x).AsByte(), w),
            Vector512.Create((short)1));

    // Блок из четырёх токенов на 16 выходов. Буферы рассчитаны на Max,
    // кратный четырём. Строки дополнения никогда не попадают во внимание.
    private void Mat(Matrix m, int n, int width, float[] output)
    {
        int cols = m.Scale.Length;
        var inputs = MemoryMarshal.Cast<byte,int>(_quantized);
        int step = width / 4;
        for (int col = 0; col < cols; col += 16)
        {
            var bias = Vector512.Create(m.Bias, col);
            var sum = Vector512.Create(m.Sum, col);
            var scale = Vector512.Create(m.Scale, col);
            var matrix = MemoryMarshal.Cast<byte,Vector512<sbyte>>(m.Weights.AsSpan(col * width, 16 * width));
            for (int i = 0; i < n; i += 4)
            {
                Vector512<int> a = default, b = default, c = default, d = default;
                var x = inputs.Slice(i * step, 4 * step);
                for (int j = 0; j < matrix.Length; j++)
                {
                    var w = matrix[j];
                    a += Dot4(x[j], w);
                    b += Dot4(x[j + step], w);
                    c += Dot4(x[j + 2 * step], w);
                    d += Dot4(x[j + 3 * step], w);
                }
                Save(a, i); Save(b, i + 1); Save(c, i + 2); Save(d, i + 3);
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Save(Vector512<int> acc, int r)
            {
                var z = (Vector512.ConvertToSingle(acc) * _step[r] + sum * _low[r]) * scale + bias;
                z.CopyTo(output, r * cols + col);
            }
        }
    }
}
