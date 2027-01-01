using System.IO;
using static PravVyd.Infrastructure.BertEncoder;

namespace PravVyd.Infrastructure;

internal readonly record struct MarkScores(float Comma, float Dash, float Colon, float Question, float Period,
    float Exclamation, float Plain, float InitialCapital = 0);

/// <summary>RUPunct_small. Одна оценка для каждой границы слов, включая конец фразы.</summary>
internal sealed class PunctuationModel
{
    private const int Max = 64;
    private readonly BertEncoder _encoder;
    private readonly Dense _classifier;

    public PunctuationModel()
    {
        using var reader = Open("ru-punct.pvb");
        _encoder = new BertEncoder(reader, 0x31505650, 806390, 51808, Max);
        _classifier = Linear(reader, Width, 33);
        if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Размер модели пунктуации");
    }

    public MarkScores[] Predict(string phrase, int limit = Max)
    {
        // Исходные знаки сохраняет редактор. Модели нужны только слова, без подсказки ответов.
        var parts = phrase.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 48) return [];
        var ids = new List<int>(Max);
        Span<int> start = stackalloc int[parts.Length];
        Span<int> first = stackalloc int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            var word = parts[i].AsSpan().TrimEnd(",.:!?;".AsSpan());
            if (word.Length > 32) return [];
            if (word.IsEmpty || word is "—" or "–" or "-")
            {
                start[i] = -1;
                continue;
            }
            first[i] = start[i] = ids.Count;
            // В словаре модели нет дефиса. У «кто-то» остаётся одна граница,
            // но обе части слова должны участвовать в расчёте контекста.
            var hyphen = word.IndexOf('-');
            if (hyphen > 0 && hyphen + 1 < word.Length)
            {
                _encoder.AppendWord(word[..hyphen], ids);
                start[i] = ids.Count;
                _encoder.AppendWord(word[(hyphen + 1)..], ids);
            }
            else
                _encoder.AppendWord(word, ids);
        }

        int offset = Math.Max(0, ids.Count - Math.Clamp(limit, 5, Max) + 2);
        Span<int> input = stackalloc int[Max];
        input[0] = 2;
        for (int i = offset; i < ids.Count; i++) input[i - offset + 1] = ids[i];
        int length = ids.Count - offset + 2;
        input[length - 1] = 3;
        _encoder.Forward(input[..length]);

        var result = new MarkScores[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (start[i] < offset) continue;
            var marks = Classify(1 + start[i] - offset);
            // Для «кто-то» знак относится к «то», а заглавная к «кто».
            if (first[i] != start[i])
                marks = marks with { InitialCapital = first[i] < offset ? 0 : Classify(1 + first[i] - offset).InitialCapital };
            result[i] = marks;
        }
        return result;
    }

    private MarkScores Classify(int token)
    {
        Span<float> scores = stackalloc float[33];
        Project(_encoder.Output(token), _classifier, scores);
        float max = float.NegativeInfinity, total = 0;
        foreach (float value in scores) max = Math.Max(max, value);
        for (int j = 0; j < scores.Length; j++) total += scores[j] = MathF.Exp(scores[j] - max);
        // Первый класс каждой тройки — заглавная первая буква. Сохраняем
        // оценку до суммирования, без повторного запуска модели.
        float capital = 0;
        for (int j = 0; j < scores.Length; j += 3)
        {
            capital += scores[j];
            scores[j] = (scores[j] + scores[j + 1] + scores[j + 2]) / total;
        }
        return new(scores[3], scores[9], scores[15], scores[6] + scores[24], scores[0],
            scores[12], scores[30], capital / total);
    }
}
