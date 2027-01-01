namespace PravVyd.Infrastructure;

// Внутри цитаты помним только позиции разделителей и состояние до каждого
// из них. Так Backspace после пробела может как убрать, так и вернуть кавычку.
internal sealed class TypingLiteral
{
    private readonly List<(int At, string Before)> _marks = [];
    private string _closing = "";
    private int _length;
    internal bool Open => _closing.Length > 0;

    internal void Reset()
    {
        _marks.Clear();
        _length = 0;
        _closing = "";
    }

    internal void Space(int skipped)
    {
        if (Open) _length += skipped + 1;
    }

    internal void Backspace()
    {
        if (_length == 0) return;
        _length--;
        if (_marks.Count > 0 && _marks[^1].At == _length)
        {
            _closing = _marks[^1].Before;
            _marks.RemoveAt(_marks.Count - 1);
        }
        if (_length == 0) Reset();
    }

    internal bool Remember(string text)
    {
        if (!Open && _length > 0) Reset();
        bool skip = Open;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            // «Жаль(((» и «Жаль (((» — смайлики, не начало ремарки.
            if (c == '(' && (i > 0 || i + 1 < text.Length && text[i + 1] == '(')) continue;
            string before = _closing;
            if (Open && _closing[^1] == c) _closing = _closing[..^1];
            else if (RussianFluency.Closing(c) is not '\0' and var end && _closing.Length < 16)
                _closing += end;
            else continue;
            if (_marks.Count == 32) _marks.RemoveAt(0);
            _marks.Add((_length + i, before));
            skip = true;
        }
        if (skip) _length += text.Length + 1;
        return skip;
    }
}

internal static class RussianFluency
{
    private const int MaxLength = 265;
    private const int MaxWords = 32;
    private const int MaxEditedSuffix = 50;

    private readonly record struct Word(int Start, int End, bool Literal)
    {
        public ReadOnlySpan<char> Read(ReadOnlySpan<char> text) => Literal ? default : text[Start..End];
    }

    private readonly record struct Edit(int Start, int End, string? Replacement)
    {
        public string Apply(string text) => string.Concat(text.AsSpan(0, Start), Replacement, text.AsSpan(End));
    }

    internal static string? Correct(string text, bool clipped)
    {
        if (text.Length is < 3 or > MaxLength)
            return null;

        Span<char> lower = stackalloc char[text.Length];
        text.AsSpan().ToLowerInvariant(lower);
        Span<Word> buffer = stackalloc Word[MaxWords];
        var words = buffer[..ReadWords(text, buffer)];
        var firstEditable = Math.Max(0, text.Length - MaxEditedSuffix);

        for (var i = words.Length - 1; i >= 0 && words[i].End >= firstEditable; i--)
        {
            var edit = words[i].Read(lower) switch
            {
                "будем" or "надо" or "нужно" => FindDuplicateModal(text, lower, words, i, clipped),
                "что" or "как" or "чтобы" => FindRepeatedLink(text, lower, words, i, clipped),
                "о" or "об" => FindGovernment(text, lower, words, i),
                "на" => FindDirection(text, lower, words, i),
                "по" => FindCause(text, lower, words, i),
                "из" => FindCompoundPreposition(text, lower, words, i),
                "бы" => FindPurpose(text, lower, words, i),
                _ => default,
            };
            if (edit.Replacement is not null && edit.Start >= firstEditable)
                return edit.Apply(text);
        }
        return null;
    }

    internal static char Closing(char ch) => ch switch
    {
        '«' => '»', '„' => '“', '“' => '”', '‘' => '’',
        '(' => ')', '[' => ']', '{' => '}', '<' => '>',
        '"' or '\'' or '`' => ch,
        _ => '\0',
    };

    private static int ReadWords(ReadOnlySpan<char> text, Span<Word> words)
    {
        // Слова в кавычках, скобках и фрагментах кода остаются непрозрачными для правил.
        Span<char> closing = stackalloc char[16];
        var depth = 0;
        var count = 0;
        var cursor = 0;
        while (cursor < text.Length)
        {
            var ch = text[cursor];
            if (IsSeparator(ch))
            {
                cursor++;
                if (depth > 0 && ch == closing[depth - 1])
                {
                    depth--;
                    continue;
                }

                var end = Closing(ch);
                if (end != '\0')
                {
                    if (depth == closing.Length)
                        return 0;
                    closing[depth++] = end;
                }
                else if (ch is '»' or '”' or '’' or ')' or ']' or '}' or '>')
                    return 0;
                continue;
            }

            var start = cursor++;
            while (cursor < text.Length && !IsSeparator(text[cursor]))
                cursor++;
            if (count == words.Length)
                return 0;
            words[count++] = new Word(start, cursor, depth > 0);
        }
        return count;
    }

    private static bool IsSeparator(char ch) => char.IsWhiteSpace(ch) ||
        ch is ',' or '.' or '!' or '?' or ':' or ';' or '…' or '—' or '–' or '«' or '»' or '„' or '“' or '”'
            or '‘' or '’' or '"' or '\'' or '`' or '(' or ')' or '[' or ']' or '{' or '}' or '<' or '>';

    private static bool PlainGap(string text, Word left, Word right) =>
        right.Start == left.End + 1 && text[left.End] == ' ';

    private static bool ClauseGap(string text, Word left, Word right) => PlainGap(text, left, right) ||
        right.Start == left.End + 2 && text[left.End] == ',' && text[left.End + 1] == ' ';

    private static bool RussianContent(ReadOnlySpan<char> word)
    {
        if (word.IsEmpty || word is "бы" or "ли" or "ни" or "угодно" or "попало" or "за" or "к" or "то")
            return false;
        foreach (var ch in word)
            if (ch is not ((>= 'а' and <= 'я') or 'ё'))
                return false;
        return true;
    }

    private static bool HasClauseContent(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int link)
    {
        if (link + 1 == words.Length || !PlainGap(text, words[link], words[link + 1]))
            return false;
        var next = words[link + 1].Read(lower);
        // «Как обычно» и «как следует» могут описывать действие целиком, сохраняя его дополнение.
        return RussianContent(next) && (words[link].Read(lower) is not "как" || next is not
            ("будто" or "обычно" or "следует" or "положено" or "надо" or "можно" or "нужно" or "раз"
                or "всегда" or "раньше" or "минимум" or "максимум" or "есть"));
    }

    private static bool UnsafeModalScope(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int start, bool clipped) =>
        start == 0 ? clipped : ClauseGap(text, words[start - 1], words[start]) &&
            words[start - 1].Read(lower) is "не" or "нет" or "ни" or "или" or "либо";

    private static bool DropCase(string text, ReadOnlySpan<char> lower, Word removed, Word kept)
    {
        var original = removed.Read(text);
        if (original.SequenceEqual(removed.Read(lower)))
            return true;
        if (!char.IsUpper(text[kept.Start]) || !char.IsUpper(text[kept.End - 1]))
            return false;
        foreach (var ch in original)
            if (char.IsLower(ch))
                return false;
        return true;
    }

    private static Edit FindDuplicateModal(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool clipped)
    {
        if (i < 1 || i + 1 == words.Length || !PlainGap(text, words[i - 1], words[i]) ||
            !PlainGap(text, words[i], words[i + 1]) || UnsafeModalScope(text, lower, words, i - 1, clipped) ||
            !DropCase(text, lower, words[i], words[i - 1]))
            return default;

        var first = words[i - 1].Read(lower);
        var second = words[i].Read(lower);
        var next = words[i + 1].Read(lower);
        if (second is "будем" && first is "давай" or "давайте" && next is
            "попробуем" or "проверим" or "посмотрим" or "сделаем" or "продолжим" or "уточним" or "обсудим"
            or "разберём" or "разберем" or "выберем" or "исправим" or "оформим" or "добавим" or "заменим" or "отправим")
            return new Edit(words[i - 1].End, words[i].End, "");

        if ((first is "надо" && second is "нужно" || first is "нужно" && second is "надо") && next is
            "проверить" or "проверять" or "посмотреть" or "сделать" or "отправить" or "уточнить" or "обсудить"
            or "открыть" or "закрыть" or "исправить" or "обновить" or "продолжить" or "добавить" or "подготовить"
            or "сохранить" or "ответить" or "созвониться" or "позвонить" or "помочь" or "разобраться" or "написать")
            return new Edit(words[i - 1].End, words[i].End, "");
        return default;
    }

    private static Edit FindRepeatedLink(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool clipped)
    {
        if (i < 4 || !HasClauseContent(text, lower, words, i) || UnsafeModalScope(text, lower, words, i - 4, clipped) ||
            !PlainGap(text, words[i - 4], words[i - 3]) || !PlainGap(text, words[i - 3], words[i - 2]) ||
            !PlainGap(text, words[i - 2], words[i - 1]) || !ClauseGap(text, words[i - 1], words[i]))
            return default;

        var preposition = words[i - 2].Read(lower);
        var pronoun = words[i - 1].Read(lower);
        if (!preposition.SequenceEqual(words[i - 4].Read(lower)) || !pronoun.SequenceEqual(words[i - 3].Read(lower)) ||
            !DropCase(text, lower, words[i - 2], words[i - 4]) || !DropCase(text, lower, words[i - 1], words[i - 3]))
            return default;

        return words[i].Read(lower) switch
        {
            "что" when preposition is "из-за" && pronoun is "того" => new Edit(words[i - 3].End, words[i - 1].End, ""),
            "чтобы" when preposition is "для" && pronoun is "того" => new Edit(words[i - 3].End, words[i - 1].End, ""),
            "как" when preposition is "после" && pronoun is "того" || preposition is "перед" && pronoun is "тем"
                => new Edit(words[i - 3].End, words[i - 1].End, ""),
            _ => default,
        };
    }

    private static Edit FindGovernment(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        if (i < 1 || i + 2 >= words.Length || !PlainGap(text, words[i - 1], words[i]) ||
            !PlainGap(text, words[i], words[i + 1]) || !ClauseGap(text, words[i + 1], words[i + 2]) ||
            words[i + 1].Read(lower) is not "том" || !HasClauseContent(text, lower, words, i + 2))
            return default;

        var governor = words[i - 1].Read(lower);
        var link = words[i + 2].Read(lower);
        // При сокращении запятая после «том» остаётся и относится к тому же придаточному.
        var explanation = link is "что" or "как" or "почему" or "зачем" && (Explains(governor) ||
            i >= 2 && governor is "мне" or "нам" or "тебе" or "вам" or "ему" or "ей" or "им" &&
            PlainGap(text, words[i - 2], words[i - 1]) && Explains(words[i - 2].Read(lower)));
        var certainty = link is "что" && governor is "уверен" or "уверена" or "уверены";
        if (explanation || certainty)
        {
            if (DropCase(text, lower, words[i], words[i - 1]) && DropCase(text, lower, words[i + 1], words[i - 1]))
                return new Edit(words[i - 1].End, words[i + 1].End, "");
            return default;
        }

        var replacement = governor switch
        {
            "сомневаюсь" or "сомневаешься" or "сомневается" or "сомневаемся" or "сомневаются" or "сомневался" or "сомневалась"
                when link is "что" => "в том",
            "заключается" or "заключалось" or "заключалась" or "состоит" or "состоял" or "состояла" or "состояло"
                when link is "что" or "чтобы" => "в том",
            "связано" or "связана" or "связаны" or "связан" when link is "что" => "с тем",
            "рассчитываю" or "рассчитываешь" or "рассчитывает" or "рассчитываем" or "рассчитывал" or "рассчитывала"
                or "опираюсь" or "опирается" or "опирался" or "опиралась" when link is "что" => "на то",
            _ => null,
        };
        return ReplacePair(text, words[i], words[i + 1], replacement);
    }

    private static bool Explains(ReadOnlySpan<char> word) => word is
        "объясни" or "объясните" or "объяснить" or "объяснил" or "объяснила" or "объяснили" or "объясню" or "объясняет";

    private static Edit FindDirection(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        if (i < 1 || i + 2 >= words.Length || !PlainGap(text, words[i - 1], words[i]) ||
            !PlainGap(text, words[i], words[i + 1]) || !PlainGap(text, words[i + 1], words[i + 2]) ||
            words[i + 1].Read(lower) is not "встречу" || words[i - 1].Read(lower) is not
                ("идти" or "идёт" or "идет" or "идут" or "шли" or "шёл" or "шел" or "шла" or "пошёл" or "пошел"
                or "пошла" or "пошли" or "пойдём" or "пойдем" or "двигались" or "двигаться" or "движутся" or "направились"))
            return default;

        var next = words[i + 2].Read(lower);
        if (next is "ветру" && (!char.IsUpper(text[words[i + 2].Start]) || char.IsUpper(text[words[i + 1].End - 1])) ||
            next is "друг" && i + 3 < words.Length && PlainGap(text, words[i + 2], words[i + 3]) &&
            words[i + 3].Read(lower) is "другу")
            return ReplacePair(text, words[i], words[i + 1], "навстречу");
        return default;
    }

    private static Edit FindCause(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        if (i < 1 || i + 2 >= words.Length || !ClauseGap(text, words[i - 1], words[i]) ||
            !PlainGap(text, words[i], words[i + 1]) || !PlainGap(text, words[i + 1], words[i + 2]) ||
            words[i + 1].Read(lower) is not "тому" || words[i + 2].Read(lower) is not "что" ||
            !HasClauseContent(text, lower, words, i + 2))
            return default;

        return words[i - 1].Read(lower) is "опоздал" or "опоздала" or "опоздали" or "задержался" or "задержалась"
            or "задержались" or "передумал" or "передумала" or "передумали" or "отказался" or "отказалась" or "отказались"
            ? ReplacePair(text, words[i], words[i + 1], "потому") : default;
    }

    private static Edit FindCompoundPreposition(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        if (i + 3 >= words.Length || !PlainGap(text, words[i], words[i + 1]) || !PlainGap(text, words[i + 1], words[i + 2]) ||
            !ClauseGap(text, words[i + 2], words[i + 3]) || words[i + 1].Read(lower) is not "за" ||
            words[i + 2].Read(lower) is not "того" || words[i + 3].Read(lower) is not "что" || !HasClauseContent(text, lower, words, i + 3))
            return default;
        if (char.IsUpper(text[words[i + 1].Start]) && !char.IsUpper(text[words[i].End - 1]))
            return default;
        return new Edit(words[i].End, words[i + 1].Start, "-");
    }

    private static Edit FindPurpose(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        if (i >= 2 && i + 2 < words.Length && words[i - 1].Read(lower) is "что" &&
            Wants(words[i - 2].Read(lower)) && words[i + 1].Read(lower) is "это" or "всё" or "все" &&
            words[i + 2].Read(lower) is "работало" or "получилось" or "заработало" or "открывалось" or "было" or "сохранялось" &&
            ClauseGap(text, words[i - 2], words[i - 1]) && PlainGap(text, words[i - 1], words[i]) &&
            PlainGap(text, words[i], words[i + 1]) && PlainGap(text, words[i + 1], words[i + 2]) &&
            words[i - 1].Read(text) is "что" && words[i].Read(text) is "бы")
            return new Edit(words[i - 2].End, words[i].End, ", чтобы");

        if (i < 2 || i + 2 >= words.Length || !PlainGap(text, words[i - 1], words[i]) || !PlainGap(text, words[i], words[i + 1]) ||
            !PlainGap(text, words[i + 1], words[i + 2]) || words[i + 1].Read(lower) is not
                ("я" or "ты" or "он" or "она" or "мы" or "вы" or "они" or "это" or "всё" or "все") ||
            words[i + 2].Read(lower) is not ("помог" or "помогла" or "помогли" or "приехал" or "приехала" or "приехали"
                or "позвонил" or "позвонила" or "позвонили" or "получилось" or "заработало"))
            return default;

        var previous = words[i - 1].Read(lower);
        if (previous is "чтобы" && ClauseGap(text, words[i - 2], words[i - 1]) && Wants(words[i - 2].Read(lower)) &&
            DropCase(text, lower, words[i], words[i - 1]))
            return new Edit(words[i - 1].End, words[i].End, "");
        if (previous is "что" && i >= 3 && ClauseGap(text, words[i - 2], words[i - 1]) && words[i - 2].Read(lower) is "бы" &&
            PlainGap(text, words[i - 3], words[i - 2]) && Wants(words[i - 3].Read(lower)))
            return ReplacePair(text, words[i - 1], words[i], "чтобы");
        return default;
    }

    private static bool Wants(ReadOnlySpan<char> word) => word is
        "хочу" or "хочешь" or "хочет" or "хотим" or "хотите" or "хотят" or "хотел" or "хотела" or "хотели" or "хотелось";

    private static Edit ReplacePair(string text, Word first, Word second, string? replacement)
    {
        if (replacement is null)
            return default;

        var original = text.AsSpan(first.Start, second.End - first.Start);
        var upper = 0;
        var lower = 0;
        foreach (var ch in original)
        {
            upper += char.IsUpper(ch) ? 1 : 0;
            lower += char.IsLower(ch) ? 1 : 0;
        }
        if (upper == 0)
            return new Edit(first.Start, second.End, replacement);
        if (lower == 0)
            return new Edit(first.Start, second.End, replacement.ToUpperInvariant());
        if (upper == 1 && char.IsUpper(original[0]))
            return new Edit(first.Start, second.End,
                string.Concat(char.ToUpperInvariant(replacement[0]).ToString(), replacement.AsSpan(1)));
        return default;
    }
}
