using PravVyd.Settings;

namespace PravVyd.Infrastructure;

internal readonly record struct WritingEdit(string Before, string After)
{
    public bool IsSingleInsertion(int offset) => After.Length == Before.Length + 1 &&
        Before.AsSpan(offset).SequenceEqual(After.AsSpan(offset + 1));

    // Не перепечатываем начало фразы, которое используется только для проверки контекста.
    public int Start
    {
        get
        {
            int i = 0;
            while (i < Before.Length && i < After.Length && Before[i] == After[i]) i++;
            return i;
        }
    }
}

/// <summary>Короткое окно ввода. Решение живёт только до следующего пробела в том же поле.</summary>
internal sealed class WritingAssistant(WordDictionary dictionary, WritingMode initial) : IDisposable
{
    private readonly NeuralContext _network = new();
    private volatile WritingMode _mode = initial;
    private long _forecast, _reverse;
    private string _text = "", _next = "";
    private string? _unknown;
    private bool _russian;
    private int _corrections;
    public int[]? Field { get; private set; }
    public WritingMode Mode { get => _mode; set => _mode = value; }
    public int Corrections => Volatile.Read(ref _corrections);
    public bool Loaded => _network.Loaded;
    public bool Failed => _network.Failed;
    public bool HasContext => Field is not null;
    public bool NeedsRightContext => _unknown is not null && Mode == WritingMode.Extended;

    public void Clear()
    {
        _text = _next = "";
        _unknown = null;
        _forecast = _reverse = 0;
        Field = null;
        _network.Clear();
    }

    private static bool Letters(string word, bool russian) => word.Length is > 0 and <= 32 &&
        word.All(c => russian ? c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё' : char.IsAsciiLetter(c));

    private bool Same(int[]? field) => field is not null && field.AsSpan().SequenceEqual(Field);

    private bool Known(string word, bool russian) =>
        russian ? dictionary.IsRussian(word) : dictionary.IsEnglish(word);

    private bool CanCheck(string word, bool russian) => word.Length is >= 4 and <= 20 &&
        word.All(char.IsLower) && !Known(word, russian) && !dictionary.ProtectedSpelling(word);

    private static string Title(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    public void Remember(string text, bool russian, int[]? field, bool restart = false)
    {
        var mode = Mode;
        if (mode == WritingMode.Off || field is null || text.Length == 0 ||
            text.Split(' ').Any(w => !Letters(w.EndsWith(',') ? w[..^1] : w, russian)))
        {
            Clear();
            return;
        }
        if (restart || !Same(field) || _russian != russian) Clear();
        Field = field;
        _russian = russian;
        _text = _text.Length == 0 ? text : _text + " " + text;
        var maxWords = mode == WritingMode.Extended ? 13 : 5;
        while ((_text.Length > 112 || _text.Count(c => c == ' ') >= maxWords) && _text.IndexOf(' ') is >= 0 and var space)
            _text = _text[(space + 1)..];

        _unknown = null;
        _forecast = _reverse = 0;
        _next = "";
        if (mode == WritingMode.Extended)
        {
            var last = _text[(_text.LastIndexOf(' ') + 1)..];
            if (CanCheck(last, russian)) _unknown = last;
        }

        // Прогноз для следующего слова готовится, пока человек его набирает.
        if (russian || mode == WritingMode.Extended)
            _forecast = _network.Submit(Title(_text), "", russian, mode);
    }

    // Проверяем неизвестное слово между левым контекстом и новым знакомым словом.
    // Уже допустимое «руку» не превращаем в here при переходе на английский.
    public void Preview(string? input, bool russian, int[]? field)
    {
        if (!NeedsRightContext || !Same(field) || russian != _russian || input is not { Length: >= 2 and <= 22 }
            || !Letters(input, russian) || !Known(input, russian)) return;
        _next = input;
        var left = _text[..^_unknown!.Length].TrimEnd();
        _reverse = _network.Submit(Title(left), input, russian, Mode);
    }

    public WritingEdit? Plan(string original, bool russian, string? direct, int[]? field)
    {
        var mode = Mode;
        if (mode == WritingMode.Off || direct is not null) return null;
        var bare = original.TrimEnd(',', '.', '!', '?');
        if (!Letters(bare, russian) || original.Length - bare.Length > 2) return null;
        var same = Same(field) && russian == _russian;
        var prefix = same ? _text + " " : "";
        var before = prefix + original;

        if (russian && RussianWritingRules.Correct(before, mode == WritingMode.Extended) is { } corrected
            && corrected != before)
        {
            // Защищаем только изменяемые слова. Личные слова могут остаться рядом с запятой.
            var oldWords = before.Replace(",", "").Split(' ');
            var newWords = corrected.Replace(",", "").Split(' ');
            int start = 0, end = oldWords.Length, tail = newWords.Length;
            while (start < end && start < tail && oldWords[start] == newWords[start]) start++;
            while (end > start && tail > start && oldWords[end - 1] == newWords[tail - 1]) { end--; tail--; }
            if (!oldWords[start..end].Any(w => dictionary.IsPersonal(w.TrimEnd('.', '!', '?'))))
                return new WritingEdit(before, corrected);
        }

        if (!same) return null;
        if (NeedsRightContext && _unknown is { } unknown && bare == _next && CanCheck(unknown, russian) &&
            _network.TryRead(_reverse) is { } right &&
            Choose(unknown, right, mode) is { } prior && Known(prior, russian))
            return new WritingEdit(before, _text[..^unknown.Length] + prior + " " + original);

        if (!CanCheck(bare, russian)) return null;
        var candidate = _network.TryRead(_forecast) is { } ranked ? Choose(bare, ranked, mode) : null;
        if (candidate is null && russian)
            candidate = dictionary.UniqueRussianTypo(bare);
        if (candidate is null || !Known(candidate, russian)) return null;
        return new WritingEdit(before, prefix + candidate + original[bare.Length..]);
    }

    internal static string? Choose(string word, TinyBert.Choice[] scores, WritingMode mode)
    {
        if (scores.Length == 0 || mode == WritingMode.Off) return null;
        var threshold = Math.Max(5.2f, scores[0].Score - (mode == WritingMode.Economy ? 1.6f : 2.8f));
        TinyBert.Choice? best = null;
        foreach (var item in scores)
        {
            if (item.Score < threshold && best is null) return null;
            if (best is { } found && found.Score - item.Score > 1.2f) break;
            var option = item.Word.ToLowerInvariant();
            if (option.Length < 4 || option == best?.Word || !OneEdit(word, option)) continue;
            if (best is not null) return null; // Почти равные оценки, лучше сохранить набор.
            best = new TinyBert.Choice(option, item.Score);
        }
        return best?.Word;
    }

    private static bool OneEdit(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        if (a.Length != b.Length)
            return a.Length > b.Length ? a[(i + 1)..].SequenceEqual(b[i..]) : b[(i + 1)..].SequenceEqual(a[i..]);
        return i < a.Length && (a[(i + 1)..].SequenceEqual(b[(i + 1)..]) ||
            (i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a[(i + 2)..].SequenceEqual(b[(i + 2)..])));
    }

    public void Applied(string result, bool russian, int[] field)
    {
        Interlocked.Increment(ref _corrections);
        Remember(result, russian, field, restart: true);
    }

    public void Dispose() => _network.Dispose();
}
