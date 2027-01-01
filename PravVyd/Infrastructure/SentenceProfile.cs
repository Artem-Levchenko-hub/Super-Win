using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PravVyd.Infrastructure;

/// <summary>Локальная калибровка двух моделей. Только числовые коэффициенты,
/// без истории, текстов или индексов пользовательских слов.</summary>
internal sealed class SentenceProfile
{
    internal static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PravVyd");
    internal const string FileName = "sentences-v1.dat";
    internal const string WideName = "ru-punct-big.pvb";
    internal const int LookAhead = 6;
    private const int Context = 70; // 4 позиции × 8 оценок × 2 представления + 6 признаков длины
    private const int Standard = 2 * BertEncoder.Width + Context + 1;
    private const int Wide = 2 * WideEncoder.Size + Context + 1;
    private readonly float[]? _weights;
    private readonly ContextualReadout? _readout;
    internal bool Contextual => _readout != null;

    private SentenceProfile(float[]? weights, ContextualReadout? readout) =>
        (_weights, _readout) = (weights, readout);

    internal static SentenceProfile? Load(string? folder, bool large)
    {
        if (folder is null) return null;
        var weights = Numbers(folder, FileName, "PVS1"u8, Standard, Wide, large);
        var readout = ContextualReadout.Load(folder, large);
        return weights == null && readout == null ? null : new SentenceProfile(weights, readout);
    }

    internal static float[]? Numbers(string folder, string name, ReadOnlySpan<byte> magic, int small, int wide, bool large)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(folder, name));
            int length = magic.Length + (small + wide) * sizeof(float);
            if (file.Length < 1 || file.Length > length + 8192) return null;
            var encrypted = new byte[file.Length];
            file.ReadExactly(encrypted);
            var data = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            if (data.Length != length || !data.AsSpan(0, magic.Length).SequenceEqual(magic)) return null;
            var weights = MemoryMarshal.Cast<byte, float>(data.AsSpan(magic.Length));
            foreach (float value in weights)
                if (!float.IsFinite(value) || MathF.Abs(value) > 10000) return null;
            return (large ? weights[small..] : weights[..small]).ToArray();
        }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static float Logit(float value)
    {
        float p = Math.Clamp(value, 0, 1);
        return MathF.Log((.0001f + p) / (1.0001f - p));
    }

    // Последнее слово слева и первое справа уже прошли BERT. Их векторы
    // включают контекст всей фразы. Прогноз на соседних позициях позволяет
    // отличить границу от запятой внутри предложения.
    internal void Apply(IPunctuationEncoder encoder, MarkScores[] marks, ReadOnlySpan<int> start, int offset)
    {
        Span<float> x = stackalloc float[Context];
        for (int k = Math.Max(2, marks.Length - LookAhead); k < marks.Length; k++)
        {
            int seen = marks.Length - k;
            if (start[k - 1] < offset || start[k] < offset) continue;
            var left = encoder.Output(1 + start[k - 1] - offset);
            var right = encoder.Output(1 + start[k] - offset);
            Fill(x, marks[k - 1]);
            Fill(x[8..], marks[k]);
            Fill(x[16..], marks[k - 2]);
            Fill(x[24..], seen > 1 ? marks[k + 1] : default);
            for (int i = 0; i < 32; i++) x[32 + i] = Logit(x[i]);
            x[64] = MathF.Log(k);
            x[65] = MathF.Min(k / 6f, 1);
            x[66..].Clear();
            x[65 + Math.Min(4, seen)] = 1;

            ref var mark = ref marks[k - 1];
            if (_weights != null)
            {
                var weights = _weights.AsSpan();
                float logit = _weights[^1] + BertEncoder.Dot(left, weights)
                    + BertEncoder.Dot(right, weights[left.Length..])
                    + BertEncoder.Dot(x, weights[(2 * left.Length)..]);
                mark = mark with { Boundary = 1f / (1f + MathF.Exp(-logit)) };
            }
            if (_readout != null) mark = _readout.Predict(mark, marks[0], left, right, x);
        }
    }

    internal static void Fill(Span<float> x, MarkScores score)
    {
        x[0] = score.Plain;
        x[1] = score.Period;
        x[2] = score.Question;
        x[3] = score.Exclamation;
        x[4] = score.Comma;
        x[5] = score.Colon;
        x[6] = score.Dash;
        x[7] = score.InitialCapital;
    }
}
