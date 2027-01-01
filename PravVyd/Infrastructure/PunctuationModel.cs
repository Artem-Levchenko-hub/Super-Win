using System.IO;
using System.Security.Cryptography;
using static PravVyd.Infrastructure.BertEncoder;

namespace PravVyd.Infrastructure;

internal readonly record struct MarkScores(float Comma, float Dash, float Colon, float Question, float Period,
    float Exclamation, float Plain, float InitialCapital = 0, float Boundary = 0,
    float ContextBreak = 0, float ContextQuestion = 0, float ContextComma = 0);

/// <summary>RUPunct. Одна оценка для каждой границы слов, включая конец фразы.</summary>
internal sealed class PunctuationModel
{
    private const int Max = 64;
    private readonly IPunctuationEncoder _encoder;
    private readonly Dense _classifier;
    private readonly SentenceProfile? _profile;
    internal bool Calibrated => _profile != null;
    internal bool Contextual => _profile?.Contextual == true;

    public PunctuationModel(string? folder = null, bool large = false)
    {
        using var reader = large ? OpenWide(folder!) : Open("ru-punct.pvb");
        _encoder = large ? new WideEncoder(reader) : new BertEncoder(reader, 0x31505650, 806390, 51808, Max);
        _classifier = Linear(reader, large ? WideEncoder.Size : Width, 33);
        if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Размер модели пунктуации");
        _profile = SentenceProfile.Load(folder, large);
    }

    private static BinaryReader OpenWide(string folder)
    {
        const string hash = "6B789A7FC14073AAA11CDB3E502E7D01956D855E5572C1EE4E8C362CC47042E9";
        var file = File.OpenRead(Path.Combine(folder, SentenceProfile.WideName));
        try
        {
            if (file.Length != 155905459 || Convert.ToHexString(SHA256.HashData(file)) != hash)
                throw new InvalidDataException("Файл дополнительной модели повреждён");
            file.Position = 0;
            return new BinaryReader(file);
        }
        catch
        {
            file.Dispose();
            throw;
        }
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
            bool single = parts[i].AsSpan().TrimEnd(",.:!?;".AsSpan()).Length == 1;
            var marks = Classify(1 + start[i] - offset, single);
            // Для «кто-то» знак относится к «то», а заглавная к «кто».
            if (first[i] != start[i])
                marks = marks with { InitialCapital = first[i] < offset ? 0 : Classify(1 + first[i] - offset, false).InitialCapital };
            result[i] = marks;
        }
        _profile?.Apply(_encoder, result, start, offset);
        return result;
    }

    private MarkScores Classify(int token, bool single)
    {
        Span<float> scores = stackalloc float[33];
        Project(_encoder.Output(token), _classifier, scores);
        float max = float.NegativeInfinity, total = 0;
        foreach (float value in scores) max = Math.Max(max, value);
        for (int j = 0; j < scores.Length; j++) total += scores[j] = MathF.Exp(scores[j] - max);
        // «Я», «У» и «В» часто попадают в третий класс тройки (слово
        // целиком прописными). Для одной буквы он равнозначен первому.
        float capital = 0;
        for (int j = 0; j < scores.Length; j += 3)
        {
            capital += scores[j] + (single ? scores[j + 2] : 0);
            scores[j] = (scores[j] + scores[j + 1] + scores[j + 2]) / total;
        }
        return new(scores[3], scores[9], scores[15], scores[6] + scores[24], scores[0],
            scores[12], scores[30], capital / total);
    }
}
