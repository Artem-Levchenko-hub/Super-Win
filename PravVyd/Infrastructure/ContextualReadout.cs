namespace PravVyd.Infrastructure;

// Вторая ступень персональной модели. Веса нормализации включены в матрицу.
// Оба фоновых потока используют уже вычисленные представления BERT.
// На потоке ввода нет ни загрузки весов, ни ожидания нейросети.
internal sealed class ContextualReadout(float[] weights)
{
    internal const string FileName = "sentences-v2.dat";
    private const int Hidden = 80, Classes = 5, Context = 87; // 5 × 8 оценок и их логиты, 6 длин, смещение
    private const int Tail = Classes * (Hidden + 1);
    private const int Small = (Hidden + 2) * (2 * BertEncoder.Width + Context) + Tail;
    private const int Wide = (Hidden + 2) * (2 * WideEncoder.Size + Context) + Tail;

    internal static ContextualReadout? Load(string folder, bool large) =>
        SentenceProfile.Numbers(folder, FileName, "PVS2"u8, Small, Wide, large) is { } data
            ? new ContextualReadout(data) : null;

    private static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-Math.Clamp(x, -20f, 20f)));

    internal MarkScores Predict(MarkScores source, MarkScores first, ReadOnlySpan<float> left,
        ReadOnlySpan<float> right, ReadOnlySpan<float> basic)
    {
        Span<float> x = stackalloc float[Context];
        basic[..32].CopyTo(x);
        SentenceProfile.Fill(x[32..], first);
        basic[32..64].CopyTo(x[40..]);
        for (int i = 32; i < 40; i++) x[40 + i] = SentenceProfile.Logit(x[i]);
        basic[64..70].CopyTo(x[80..]);
        x[^1] = 1;

        int stride = left.Length * 2 + Context;
        Span<float> hidden = stackalloc float[Hidden + 2];
        for (int i = 0; i < hidden.Length; i++)
        {
            var row = weights.AsSpan(i * stride, stride);
            float v = BertEncoder.Dot(left, row) + BertEncoder.Dot(right, row[left.Length..])
                + BertEncoder.Dot(x, row[^Context..]);
            hidden[i] = i < Hidden ? MathF.Tanh(v) : v;
        }
        float boundary = hidden[Hidden], question = hidden[Hidden + 1];
        hidden[Hidden] = 1;
        Span<float> logits = stackalloc float[Classes];
        for (int i = 0; i < Classes; i++)
            logits[i] = BertEncoder.Dot(hidden[..(Hidden + 1)],
                weights.AsSpan(weights.Length - Tail + i * (Hidden + 1)));

        // Порядок классов: продолжение, запятая, точка, вопрос, восклицание.
        float ask = Sigmoid(.7f * question + .3f * (logits[3] - logits[2]));
        float max = logits[0];
        foreach (float logit in logits) max = MathF.Max(logit, max);
        for (int i = 0; i < Classes; i++) logits[i] = MathF.Exp(logits[i] - max);
        float keep = logits[0] + logits[1], end = logits[2] + logits[3] + logits[4];
        float neural = MathF.Log((1e-8f + end) / (1e-8f + keep));
        float change = Sigmoid(.5f * (neural + boundary));
        if (!float.IsFinite(change + ask + keep + end)) return source;
        return source with
        {
            Boundary = source.Boundary > 0 ? source.Boundary : change,
            ContextBreak = change, ContextQuestion = ask, ContextComma = logits[1] / (keep + end)
        };
    }
}
