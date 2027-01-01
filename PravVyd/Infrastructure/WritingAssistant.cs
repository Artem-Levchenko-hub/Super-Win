using PravVyd.Settings;

namespace PravVyd.Infrastructure;

internal readonly record struct WritingEdit(string Before, string After)
{
    internal const int MaxLiveSuffix = 50;
    internal bool Live { get; init; }
    internal bool ExpandWord { get; init; }
    // Одна граница с точным положением знака и, если поле позволяет, заглавной.
    internal bool SentenceMark(int offset) =>
        offset > 0 && offset + 1 < Before.Length && After.Length == Before.Length + 1 &&
        Before[offset] == ' ' && After[offset] is '.' or '?' or '!' && After[offset + 1] == ' ' &&
        Before.AsSpan(offset + 1).SequenceEqual(After.AsSpan(offset + 2));

    internal bool SentenceStart(int offset) =>
        offset > 0 && offset + 1 < Before.Length && After.Length == Before.Length + 1 &&
        Before[offset] == ' ' && After[offset] is '.' or '?' or '!' && After[offset + 1] == ' ' &&
        char.IsLower(Before[offset + 1]) && After[offset + 2] == char.ToUpperInvariant(Before[offset + 1]) &&
        Before.AsSpan(offset + 2).SequenceEqual(After.AsSpan(offset + 3));

    internal bool InsertsComma(int offset) =>
        offset > 0 && offset + 1 < Before.Length && After.Length == Before.Length + 1 &&
        Before[offset] == ' ' && After[offset] == ',' &&
        Before.AsSpan(offset).SequenceEqual(After.AsSpan(offset + 1));

    internal bool RevisesComma(int offset) =>
        Live && offset > 0 && offset + 2 < Before.Length && After.Length == Before.Length &&
        Before[offset] == ',' && Before[offset + 1] == ' ' && char.IsLetter(Before[offset + 2]) &&
        After[offset] is '.' or '?' or '!' && After[offset + 1] == ' ' &&
        (After[offset + 2] == Before[offset + 2] ||
            After[offset + 2] == char.ToUpperInvariant(Before[offset + 2])) &&
        Before.AsSpan(0, offset).SequenceEqual(After.AsSpan(0, offset)) &&
        Before.AsSpan(offset + 3).SequenceEqual(After.AsSpan(offset + 3));

    internal bool IsSafeLiveEdit
    {
        get
        {
            int at = Start;
            if (Before.Length - at is <= 0 or > MaxLiveSuffix || After.Length <= at) return false;
            if (!ExpandWord) return After.Length <= Before.Length || InsertionsOnly(at) || SentenceStart(at);
            // Заменить часть слова на более длинную можно только с известным
            // запасом длины в редакторе. Остальные слова должны совпадать.
            int extra = After.Length - Before.Length;
            if (extra is < 1 or > 6) return false;
            int end = Before.Length;
            while (end > at && Before[end - 1] == After[end - 1 + extra]) end--;
            return end > at && end - at <= 20 &&
                Before[at..end].All(char.IsLetter) && After[at..(end + extra)].All(char.IsLetter);
        }
    }

    private static readonly char[] Separators = " ,—:;.!?-".ToCharArray();

    // Пропускаем замену пользовательского слова, но допускаем запятые и дефисы рядом с ним.
    internal bool ChangesPersonal(WordDictionary dictionary)
    {
        var oldWords = Before.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        var newWords = After.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        int start = 0, end = oldWords.Length, tail = newWords.Length;
        while (start < end && start < tail && oldWords[start] == newWords[start]) start++;
        while (end > start && tail > start && oldWords[end - 1] == newWords[tail - 1]) { end--; tail--; }
        int next = start;
        for (int i = start; i < end; i++)
        {
            if (!dictionary.IsPersonal(oldWords[i])) continue;
            if (!Live) return true;
            // Перестановка соседнего глагола допустима, если пользовательские
            // слова сохранены буквально, в том же порядке и с тем же регистром.
            while (next < tail && newWords[next] != oldWords[i]) next++;
            if (next == tail) return true;
            next++;
        }
        return false;
    }

    public bool InsertionsOnly(int offset)
    {
        if ((uint)offset > (uint)Before.Length || After.Length <= Before.Length || After.Length - Before.Length > 8) return false;
        int i = offset;
        for (int j = offset; j < After.Length && i < Before.Length; j++)
            if (Before[i] == After[j]) i++;
        return i == Before.Length;
    }

    internal bool CapitalsOnly(int offset)
    {
        if (After.Length != Before.Length || (uint)offset >= (uint)Before.Length ||
            Before[offset] == After[offset]) return false;
        for (int i = offset; i < Before.Length; i++)
            if (Before[i] != After[i] && char.ToUpperInvariant(Before[i]) != After[i]) return false;
        return true;
    }

    // Сохраняем одинаковый конец при правке предыдущего слова. При двойном
    // пробеле первый пробел уже в поле, а конечный знак вставим отдельно.
    internal (int Remove, string Text, int Keep, char? Mark)? Replacement(int offset, bool finish)
    {
        if ((uint)offset >= (uint)Before.Length || Before.Length - offset > RussianPunctuation.MaxSuffix ||
            After.Length > Before.Length && !(Live && ExpandWord && !finish && IsSafeLiveEdit)) return null;
        int left = Before.Length, right = After.Length;
        char? mark = null;
        if (finish)
        {
            if (Before[^1] != ' ' || right < 2 || After[^1] != ' ' || After[^2] is not ('.' or '!' or '?'))
                return null;
            mark = After[^2];
            left--;
            right -= 2;
        }
        if (offset > right || offset > left) return null;
        int keep = 0;
        while (right > offset && left > offset && Before[left - 1] == After[right - 1])
        {
            left--;
            right--;
            keep++;
        }
        return (left - offset, After[offset..right], keep, mark);
    }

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
internal sealed class WritingAssistant(WordDictionary dictionary, WritingMode initial, string? modelFolder = null) : IDisposable
{
    private readonly NeuralContext _network = new();
    private readonly PunctuationContext _marks = new(modelFolder);
    // Быстрая модель работает независимо. Дополнительная может опоздать или отсутствовать.
    private readonly PunctuationContext? _sentences = modelFolder != null && WideEncoder.Supported &&
        System.IO.File.Exists(System.IO.Path.Combine(modelFolder, SentenceProfile.WideName))
        ? new PunctuationContext(modelFolder, large: true) : null;
    private volatile WritingMode _mode = initial;
    private long _forecast, _reverse;
    private string _text = "", _next = "";
    private string? _unknown;
    private bool _russian;
    private bool _clipped;
    private string? _afterStop;
    private (string Word, Task<TextInputGuard.Match> Check)? _connector;
    internal Task<TextInputGuard.Match>? ConnectorCheck => _connector?.Check;
    internal volatile bool CapitalizeAfterStop;
    internal volatile bool LiveSentences;
    private int _pauseAt = -1;
    private int _automaticComma = -1;
    internal void NotePause()
    {
        if (LiveSentences && Mode == WritingMode.Extended && _russian && _connector == null && _text.Length > 0)
            _pauseAt = _text.Length;
    }
    private readonly TypingLiteral _literal = new();
    internal bool InLiteral => _literal.Open;
    internal void LiteralBackspace() => _literal.Backspace();
    internal void LiteralSpace(int skipped = 0) => _literal.Space(skipped);
    private int _corrections;
    public int[]? Field { get; private set; }
    public WritingMode Mode { get => _mode; set => _mode = value; }
    public int Corrections => Volatile.Read(ref _corrections);
    public bool Loaded => _network.Loaded;
    public bool Failed => _network.Failed;
    public bool PunctuationLoaded => _marks.Loaded;
    public bool PunctuationFailed => _marks.Failed;
    internal bool PersonalBoundaries => _marks.Calibrated;
    internal bool DetailedBoundaries => _sentences?.Loaded == true && !_sentences.Failed;
    public bool HasContext => Field is not null || InLiteral;
    public bool NeedsRightContext => _unknown is not null && Mode == WritingMode.Extended;
    public bool NeedsPreview => Mode == WritingMode.Extended && !InLiteral && HasContext && _afterStop is null &&
        _connector is null && (_russian || NeedsRightContext);

    public void Clear(bool keepLiteral = false)
    {
        bool retain = keepLiteral && InLiteral;
        _text = _next = "";
        _pauseAt = _automaticComma = -1;
        if (!keepLiteral) _literal.Reset();
        _afterStop = null;
        _connector = null;
        _unknown = null;
        _forecast = _reverse = 0;
        if (!retain) Field = null;
        _clipped = false;
        _network.Clear();
        _marks.Clear();
        _sentences?.Clear();
    }

    private static bool Letters(string word, bool russian) => russian ? RussianPunctuation.IsWord(word)
        : word.Length is > 0 and <= 32 && word.All(char.IsAsciiLetter);

    private bool Same(int[]? field) => field is not null && field.AsSpan().SequenceEqual(Field);

    private bool Known(string word, bool russian) =>
        russian ? dictionary.IsRussian(word) : dictionary.IsEnglish(word);

    private bool CanCheck(string word, bool russian) => word.Length is >= 4 and <= 20 &&
        word.All(char.IsLower) && !Known(word, russian) && !dictionary.ProtectedSpelling(word);

    private static string Title(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // Не ждём UIA на пробеле после «в», «и» или короткого местоимения.
    // Сразу после автозамены редактор может ещё обрабатывать её, когда
    // пользователь уже набрал «я». Ничего не передаём модели
    // до подтверждения и не продолжаем цепочку из непроверенных слов.
    internal bool DeferConnector(string word, Task<TextInputGuard.Match>? check)
    {
        if (!_russian || !HasContext || _text.Length == 0 || Mode == WritingMode.Off ||
            _connector != null || check == null)
            return false;
        bool subject = LiveSentences && Mode == WritingMode.Extended && word is "я" or "мы" or "ты" or "вы" or "он";
        if (!subject && word is not ("в" or "и" or "а" or "к" or "с" or "у" or "о" or "но" or "на" or "во" or "по" or "за" or "не" or "из" or "до"))
            return false;
        _connector = (word, check);
        return true;
    }

    public void Remember(string text, bool russian, int[]? field, bool restart = false, bool clipped = false)
    {
        var mode = Mode;
        // Токен с кавычкой не пройдёт Letters. Защитим цитату до этого
        // сброса, без записи её слов в контекст или личный словарь.
        if (restart || field != null && Field != null && !Same(field)) _literal.Reset();
        if (mode == WritingMode.Extended && LiveSentences && russian && _literal.Remember(text))
        {
            var anchor = field ?? Field;
            Clear(keepLiteral: true);
            if (InLiteral) Field = anchor;
            return;
        }
        if (InLiteral) Clear();
        if (_afterStop is not null || _connector is not null) Clear();
        if (CapitalizeAfterStop && mode != WritingMode.Off && russian && field is not null &&
            text.Length > 1 && text[^1] is '.' or '?' or '!')
        {
            var tail = text[(text.LastIndexOf(' ') + 1)..];
            if (RussianPunctuation.IsWord(tail.TrimEnd('.', '?', '!')) && RussianPunctuation.EndsSentence(tail))
            {
                // Оставляем только последнее слово со знаком для повторной сверки в редакторе.
                Clear();
                Field = field;
                _russian = true;
                _afterStop = tail;
                return;
            }
        }
        if (mode == WritingMode.Off || field is null || text.Length == 0 ||
            text.Split(' ').Any(w => w != "—" && !Letters(w.EndsWith(',') || w.EndsWith(':') ? w[..^1] : w, russian)))
        {
            Clear();
            return;
        }
        if (restart || !Same(field) || _russian != russian) Clear();
        Field = field;
        _russian = russian;
        _clipped |= clipped;
        _text = _text.Length == 0 ? text : _text + " " + text;
        var maxWords = mode == WritingMode.Extended ? 31 : 9;
        var maxChars = mode == WritingMode.Extended ? 224 : 96;
        while ((_text.Length > maxChars || _text.Count(c => c == ' ') >= maxWords) && _text.IndexOf(' ') is >= 0 and var space)
        {
            _text = _text[(space + 1)..];
            _pauseAt = _pauseAt > space ? _pauseAt - space - 1 : -1;
            _automaticComma = _automaticComma > space ? _automaticComma - space - 1 : -1;
            _clipped = true;
        }

        _unknown = null;
        _forecast = _reverse = 0;
        _next = "";
        if (mode == WritingMode.Extended)
        {
            var last = _text[(_text.LastIndexOf(' ') + 1)..];
            if (CanCheck(last, russian)) _unknown = last;
            if (russian) _marks.Remember(_text);
            if (russian && LiveSentences) _sentences?.Remember(_text);
        }

        // Прогноз для следующего слова готовится, пока человек его набирает.
        if (russian || mode == WritingMode.Extended)
            _forecast = _network.Submit(Title(_text), "", russian, mode);
    }

    // Проверяем неизвестное слово между левым контекстом и новым знакомым словом.
    // Уже допустимое «руку» не превращаем в here при переходе на английский.
    public void Preview(string? input, bool russian, int[]? field)
    {
        if (!NeedsPreview || !Same(field) || russian != _russian || input is not { Length: >= 1 and <= 22 }
            || input.Length == 1 && input != "Я" && !(russian && LiveSentences && input is "я" or "у" or "в" or "а" or "и")
            || !Letters(input, russian) || !Known(input, russian)) return;
        if (russian) _marks.Preview(_text, input);
        if (russian && LiveSentences) _sentences?.Preview(_text, input);
        if (!NeedsRightContext) return;
        _next = input;
        var left = _text[..^_unknown!.Length].TrimEnd();
        _reverse = _network.Submit(Title(left), input, russian, Mode);
    }

    internal (string Tail, char Lower, char Upper)? CapitalAfter(char letter, int[]? field) =>
        Mode != WritingMode.Off && CapitalizeAfterStop && Same(field) && _afterStop is { } tail &&
        letter is >= 'а' and <= 'я' or 'ё' ? (tail, letter, char.ToUpperInvariant(letter)) : null;

    // Если ответ о конце предложения опоздал, пробел даёт ещё одну возможность
    // заменить только первую букву. В редакторе снова сверим оба слова и конец поля.
    internal WritingEdit? CapitalOnSpace(string original)
    {
        if (!RussianPunctuation.IsWord(original.TrimEnd(',', '.', '!', '?')) ||
            CapitalAfter(original[0], Field) is not { } stroke) return null;
        string prefix = stroke.Tail + " ";
        return new WritingEdit(prefix + original, prefix + stroke.Upper + original[1..]);
    }

    internal bool ConfirmsCapital(int[]? field, Task<TextInputGuard.Match>? check) =>
        CapitalizeAfterStop && Mode != WritingMode.Off && _afterStop is not null && Same(field) &&
        check is { IsCompletedSuccessfully: true } && check.Result.PrefixMatches && Same(check.Result.Field);

    // Вызывается после подтверждения конца текста в редакторе сообщений.
    // Разрешение относится к одной границе, не ко всем правкам регистра в этом окне.
    internal WritingEdit TitleInEditor(WritingEdit edit)
    {
        int offset = edit.Start;
        if (!CapitalizeAfterStop || !LiveSentences || Mode != WritingMode.Extended ||
            !edit.Live || !edit.SentenceMark(offset) && !edit.RevisesComma(offset)) return edit;
        int at = offset + 2;
        if (edit.After[at] is not (>= 'а' and <= 'я' or 'ё')) return edit;
        var title = edit with { After = edit.After[..at] + char.ToUpperInvariant(edit.After[at]) + edit.After[(at + 1)..] };
        return title.ChangesPersonal(dictionary) ? edit : title;
    }

    private bool DeclinedBoundary(WritingEdit edit)
    {
        if (!LiveSentences || Mode != WritingMode.Extended || dictionary.Learning is not { } learning ||
            learning.Session is not int session || Field is not { } field) return false;
        return MarkSample.Undo(edit, field, session, 0) is { } sample &&
            learning.PreferredMark(sample.Previous, sample.Last, sample.Next) is ' ' or ',';
    }

    public WritingEdit? Plan(string original, bool russian, string? direct, int[]? field, bool places = true,
        bool canCheckLimit = false, bool checkSpace = false)
    {
        if (InLiteral) return null;
        if (_connector is { } link)
        {
            _connector = null;
            if (russian && direct is null && Same(field) && link.Check.IsCompletedSuccessfully &&
                link.Check.Result.PrefixMatches && Same(link.Check.Result.Field))
                Remember(link.Word, true, field);
            else
                Clear();
        }
        var mode = Mode;
        if (mode == WritingMode.Off || direct is not null) return null;
        var bare = original.TrimEnd(',', '.', '!', '?');
        if (!Letters(bare, russian) || original.Length - bare.Length > 2) return null;
        var same = _afterStop == null && Same(field) && russian == _russian;
        var prefix = same ? _text + " " : "";
        var before = prefix + original;

        var scores = same && russian && mode == WritingMode.Extended ? _marks.Read(prefix + bare) : [];
        if (same && russian && mode == WritingMode.Extended && LiveSentences)
        {
            // Используем уже готовый прогноз. Ни ожидания фоновой модели,
            // ни обращения к редактору для построения варианта не требуется.
            // В незнакомом поле можно вставить знак без замены букв.
            var deep = _sentences?.Read(prefix + bare) ?? [];
            var split = RussianSentences.Boundary(before, scores, _clipped,
                CapitalizeAfterStop && places, _pauseAt, deep, dictionary.Learning, _automaticComma);
            var improved = split ?? RussianSentences.Connect(before, _clipped, _pauseAt) ??
                RussianFluency.Correct(before, _clipped);
            if (improved != null)
            {
                // Если редактор подтвердит только один дополнительный символ,
                // вводим пояснение двоеточием вместо более длинного «, что».
                if (checkSpace && improved.Length == before.Length + 5)
                {
                    int at = new WritingEdit(before, improved).Start;
                    if (improved.AsSpan(at, 5).SequenceEqual(", что") &&
                        improved.AsSpan(at + 5).SequenceEqual(before.AsSpan(at)))
                    {
                        // «Он сказал: у меня» меняет говорящего. Пропускаем
                        // пояснение, если нельзя сохранить исходное лицо.
                        improved = before.AsSpan(at).StartsWith(" у них ", StringComparison.Ordinal)
                            ? before.Insert(at, ":") : before;
                    }
                }
                var edit = new WritingEdit(before, improved) { Live = true };
                if (edit.IsSafeLiveEdit && !edit.ChangesPersonal(dictionary))
                    return edit;
            }
            if (scores.Length > 0 && deep.Length > 0)
                scores = PunctuationContext.Commas(scores, deep, before);
        }
        if (same && russian && mode == WritingMode.Extended &&
            RussianPunctuation.BeforeNewSentence(_text, bare, scores, _clipped) is char mark)
        {
            var immediate = new WritingEdit(before, _text + mark + " " + original);
            if (!DeclinedBoundary(immediate)) return immediate;
        }
        if (RussianPunctuation.DelayedBoundary(before, scores, _clipped) is { } boundary)
        {
            var delayed = new WritingEdit(before, before.Insert(boundary.Offset, boundary.Mark.ToString()));
            if (!DeclinedBoundary(delayed)) return delayed;
        }
        if (russian && RussianWritingRules.Correct(before, mode == WritingMode.Extended, scores, same && _clipped,
            pending: true, places: places) is { } corrected
            && corrected != before)
        {
            var proposal = new WritingEdit(before, corrected);
            if (!proposal.ChangesPersonal(dictionary))
            {
                if (corrected.Length <= before.Length || proposal.InsertionsOnly(proposal.Start))
                    return proposal;
                if (same && mode == WritingMode.Extended && LiveSentences &&
                    (canCheckLimit || checkSpace && corrected.Length == before.Length + 1))
                {
                    var growing = proposal with { Live = true, ExpandWord = true };
                    if (growing.IsSafeLiveEdit) return growing;
                }
            }
            // Если изменение самого слова не подходит, не теряем контекст и знаки вокруг него.
            if (RussianPunctuation.Insert(before, scores, mode == WritingMode.Extended, clipped: same && _clipped) is { } marks)
                return new WritingEdit(before, marks);
            return null;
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

    // К отпусканию пробела модель могла закончить разбор последнего слова.
    // Ничего не ждём. Не разрешаем произвольную правку из фонового потока.
    internal WritingEdit? OnSpaceReleased(int[] field, bool capitals)
    {
        if (!LiveSentences || Mode != WritingMode.Extended || !_russian || !Same(field) ||
            _connector != null || InLiteral || _text.Length < 7 || !char.IsLetter(_text[^1])) return null;
        var marks = _marks.Read(_text);
        var deep = _sentences?.Read(_text) ?? [];
        if (marks.Length == 0 && deep.Length == 0) return null;
        string? after = RussianSentences.Boundary(_text, marks, _clipped, CapitalizeAfterStop && capitals,
            _pauseAt, deep, dictionary.Learning, _automaticComma);
        if (after == null) return null;
        var edit = new WritingEdit(_text, after) { Live = true };
        return edit.IsSafeLiveEdit && !edit.ChangesPersonal(dictionary) ? edit : null;
    }

    // Второй пробел — явный конец фразы. Первый уже находится в поле.
    public WritingEdit? Finish(int[]? field)
    {
        if (_connector is not null || !_russian || Mode == WritingMode.Off || !Same(field) || !_text.Contains(' ') ||
            !char.IsLetter(_text[^1])) return null;
        bool full = Mode == WritingMode.Extended;
        var result = RussianPunctuation.Insert(_text, full ? _marks.Read(_text) : [],
            full, finish: true, clipped: _clipped);
        if (result is null) return null;
        // У «он учиться пришёл» продолжение возможно вплоть до явного конца фразы.
        // В «он учиться␠␠» меняем только «ься␠» на «ся.␠» той же длины.
        if (result.Length == _text.Length + 1 && _text.EndsWith("ться", StringComparison.OrdinalIgnoreCase) &&
            !dictionary.IsPersonal(_text[(_text.LastIndexOf(' ') + 1)..]) &&
            RussianWritingRules.Correct(result, full, clipped: _clipped) is { } corrected &&
            corrected == result.Remove(result.Length - 4, 1))
            result = corrected;
        if (result.Length == _text.Length + 1 && _text.Contains("учиться ", StringComparison.OrdinalIgnoreCase) &&
            RussianConversation.Correct(result, full, _clipped, places: false) is { } study && study.Length == _text.Length &&
            _text.Length - new WritingEdit(_text, study).Start < RussianPunctuation.MaxSuffix &&
            !new WritingEdit(_text, study).ChangesPersonal(dictionary))
            result = study;
        return new WritingEdit(_text + " ", result + " ");
    }

    public bool Clipped => _clipped;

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

    public void Applied(string result, bool russian, int[] field, bool clipped = false, bool finish = false,
        string? before = null)
    {
        Interlocked.Increment(ref _corrections);
        if (finish)
        {
            Clear();
            if (CapitalizeAfterStop) Remember(result.TrimEnd(), russian, field);
        }
        else
        {
            int boundary = result.LastIndexOfAny(['.', '!', '?']);
            if (boundary >= 0 && boundary + 2 < result.Length && result[boundary + 1] == ' ')
            {
                result = result[(boundary + 2)..];
                clipped = false;
            }
            Remember(result, russian, field, restart: true, clipped: clipped);
            // Запоминаем происхождение только однозначной одиночной вставки.
            // При любом сбросе контекста или несовпадении исходной строки
            // запятая снова считается пользовательской.
            if (russian && LiveSentences && before != null && result.Length == before.Length + 1 &&
                _text == result && boundary < 0)
            {
                var edit = new WritingEdit(before, result);
                int at = edit.Start;
                if (edit.InsertsComma(at)) _automaticComma = at;
            }
        }
    }

    public void Dispose()
    {
        _network.Dispose();
        _marks.Dispose();
        _sentences?.Dispose();
    }
}
