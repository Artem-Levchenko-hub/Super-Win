using System.IO;
using static PravVyd.Infrastructure.BertEncoder;

namespace PravVyd.Infrastructure;

/// <summary>RuBERT-tiny для одного пропуска. Один экземпляр принадлежит одному рабочему потоку.</summary>
internal sealed class TinyBert
{
    private const int Max = 48, Vocab = 29564;
    private readonly BertEncoder _encoder;
    private readonly float[] _bias = new float[Vocab], _embedding = new float[Width];
    private readonly int[] _russian, _english;
    private readonly Dense _transform;
    private readonly Norm _finalNorm;

    internal readonly record struct Choice(string Word, float Score);

    public TinyBert()
    {
        using var reader = Open("ru-en.pvb");
        _encoder = new BertEncoder(reader, 0x31425650, 241082, Vocab, Max, _bias);
        _russian = Enumerable.Range(0, Vocab).Where(i => _encoder.Words[i].All(c =>
            c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё')).ToArray();
        _english = Enumerable.Range(0, Vocab).Where(i => _encoder.Words[i].All(char.IsAsciiLetter)).ToArray();
        _transform = Linear(reader);
        _finalNorm = Normalization(reader);
        if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Размер модели");
    }

    public Choice[] Predict(string before, string after, bool russian, int tokenLimit)
    {
        var left = _encoder.Tokenize(before);
        var right = _encoder.Tokenize(after);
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
        _encoder.Forward(ids[..n], mask);
        Span<float> z = stackalloc float[Width];
        Project(_encoder.Output(mask), _transform, z);
        Gelu(z);
        Normalize(z, _finalNorm);
        // Веса выхода совпадают с таблицей входных эмбеддингов. В памяти она остаётся int8.
        var top = new PriorityQueue<Choice, float>(32);
        foreach (var id in russian ? _russian : _english)
        {
            if (l > 0 && char.IsUpper(_encoder.Words[id][0])) continue;
            _encoder.Embedding(id, _embedding);
            var score = Dot(z, _embedding) + _bias[id];
            if (top.Count == 32 && score <= top.Peek().Score) continue;
            if (top.Count == 32) top.Dequeue();
            top.Enqueue(new Choice(_encoder.Words[id], score), score);
        }
        var result = new Choice[top.Count];
        for (int i = result.Length - 1; i >= 0; i--) result[i] = top.Dequeue();
        return result;
    }
}
