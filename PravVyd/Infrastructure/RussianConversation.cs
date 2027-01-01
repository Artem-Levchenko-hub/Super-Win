namespace PravVyd.Infrastructure;

internal static class RussianConversation
{
    private const int MaxLength = 512;
    private const int MaxWords = 32;

    private readonly record struct Word(int Start, int End)
    {
        public ReadOnlySpan<char> Read(ReadOnlySpan<char> text) => text[Start..End];
    }

    private readonly record struct Edit(int Start, int End, string? Text)
    {
        public string Apply(string source) => string.Concat(source.AsSpan(0, Start), Text, source.AsSpan(End));
    }

    public static string? Correct(string text, bool extended, bool clipped = false, bool pending = false,
        bool places = true)
    {
        if (text.Length is < 3 or > MaxLength)
            return null;

        Span<char> lower = stackalloc char[text.Length];
        text.AsSpan().ToLowerInvariant(lower);
        Span<Word> buffer = stackalloc Word[MaxWords];
        var words = buffer[..ReadWords(text, buffer)];
        clipped |= words.Length == MaxWords && words[0].Start > 0;

        for (var i = words.Length - 1; i >= 0; i--)
        {
            var place = places ? FindPlace(text, lower, words, i, extended) : default;
            if (place.Text is not null)
            {
                var corrected = place.Apply(text);
                // Оба изменения принадлежат одной группе: глагол и подтверждённое обстоятельство места.
                return i >= 2 && UseStudyVerb(text, lower, words, i - 2, clipped, extended, pending)
                    ? corrected.Remove(words[i - 2].End - 3, 1)
                    : corrected;
            }
            if (UseStudyVerb(text, lower, words, i, clipped, extended, pending))
                return text.Remove(words[i].End - 3, 1);

            var enumeration = FindEnumeration(text, lower, words, i);
            if (enumeration.Text is not null)
                return enumeration.Apply(text);

            var mark = FindMark(text, lower, words, i, extended, clipped);
            if (mark.Text is not null)
                return mark.Apply(text);
        }
        return null;
    }

    private static int ReadWords(string text, Span<Word> words)
    {
        var count = 0;
        var start = text.Length;
        while (start > 0 && count < words.Length)
        {
            while (start > 0 && IsSeparator(text[start - 1]))
                start--;
            var end = start;
            while (start > 0 && !IsSeparator(text[start - 1]))
                start--;
            if (start < end)
                words[count++] = new Word(start, end);
        }
        words[..count].Reverse();
        return count;
    }

    private static bool IsSeparator(char ch) => char.IsWhiteSpace(ch) ||
        ch is ',' or '.' or '!' or '?' or ':' or ';' or '…' or '—' or '–' or '(' or ')' or '«' or '»' or '"';

    private static bool PlainGap(string text, Word left, Word right) =>
        right.Start == left.End + 1 && text[left.End] == ' ';

    private static bool CommaGap(string text, Word left, Word right) =>
        right.Start == left.End + 2 && text[left.End] == ',' && text[left.End + 1] == ' ';

    private static bool EndsSentence(string text, Word word) =>
        word.End < text.Length && text[word.End] is '.' or '!' or '?' or '…';

    private static bool StartsClause(string text, ReadOnlySpan<Word> words, int i, bool clipped)
    {
        if (i == 0)
            return !clipped;
        var gap = text.AsSpan(words[i - 1].End, words[i].Start - words[i - 1].End);
        foreach (var ch in gap)
        {
            if (ch is '.' or '!' or '?' or '…' or ':' or ';' or '—')
                return true;
        }
        return false;
    }

    private static bool Pronoun(ReadOnlySpan<char> word) => word is "я" or "ты" or "он" or "она" or "оно" or "мы" or "вы" or "они";

    private static bool StudySubject(ReadOnlySpan<char> word) => word is
        "он" or "она" or "кто" or "сын" or "брат" or "сестра" or "друг" or "подруга" or "коллега" or "знакомый"
        or "знакомая" or "студент" or "студентка" or "школьник" or "школьница" or "ученик" or "ученица"
        or "одногруппник" or "одногруппница" or "одноклассник" or "одноклассница" or "ребёнок" or "ребенок"
        or "парень" or "девушка" or "мальчик" or "девочка";

    private static bool StudyGovernor(ReadOnlySpan<char> word) => word is
        "ли" or "может" or "мог" or "могла" or "могут" or "хочет" or "хотел" or "хотела" or "хотят" or "хотели"
        or "нужно" or "надо" or "можно" or "нельзя" or "должен" or "должна" or "должны" or "будет" or "будут"
        or "решил" or "решила" or "решили" or "собирается" or "собирался" or "собиралась" or "продолжает"
        or "пришёл" or "пришел" or "пришла" or "пришли" or "пошёл" or "пошел" or "пошла" or "пошли"
        or "приехал" or "приехала" or "приехали" or "уехал" or "уехала" or "уехали" or "поедет"
        or "поступил" or "поступила" or "отправился" or "отправилась" or "отправил" or "отправила" or "направил"
        or "позвал" or "позвала" or "попросил" or "попросила" or "привёл" or "привел" or "привела"
        or "остался" or "осталась" or "планирует" or "предпочитает" or "стоит" or "пора";

    private static bool UseStudyVerb(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words,
        int i, bool clipped, bool extended, bool pending)
    {
        var target = words[i];
        if (i == 0 || target.Read(lower) is not "учиться" || !PlainGap(text, words[i - 1], target))
            return false;

        var subject = i - 1;
        while (subject > 0 && i - subject <= 3 && PlainGap(text, words[subject - 1], words[subject]) &&
            words[subject].Read(lower) is "сейчас" or "теперь" or "уже" or "ещё" or "еще" or "пока" or "всё" or "все" or "не")
            subject--;
        if (!StudySubject(words[subject].Read(lower)) || subject == 0 && clipped)
            return false;
        if (subject > 0 && PlainGap(text, words[subject - 1], words[subject]) &&
            (StudyGovernor(words[subject - 1].Read(lower)) || words[subject - 1].Read(lower) is "и" or "или" or "либо"))
            return false;

        if (EndsSentence(text, target))
            return true;

        // «Учиться приехал» и «учиться в школе хочет» сохраняют инфинитив.
        for (var j = i + 1; j < words.Length && PlainGap(text, words[j - 1], words[j]); j++)
        {
            if (StudyGovernor(words[j].Read(lower)))
                return false;
        }
        if (i + 1 >= words.Length || !PlainGap(text, target, words[i + 1]))
            return false;
        var next = words[i + 1].Read(lower);
        // До знака или явного конца ещё возможно «учиться в школе не хочет».
        int last = next is "дома" ? i + 1 : i + 2;
        if (last >= words.Length) return false;
        if (words[last].End < text.Length && text[words[last].End] == ',')
        {
            // «Она учиться в Китае, по её словам, пока не хочет». Ждём начала второй части.
            if (last + 2 >= words.Length || !CommaGap(text, words[last], words[last + 1]) ||
                words[last + 1].Read(lower) is not ("и" or "а" or "но") ||
                !Pronoun(words[last + 2].Read(lower))) return false;
        }
        else if (pending && (words[last].End == text.Length ||
            text[words[last].End] is not ('.' or '?' or '!' or ';' or ':'))) return false;
        if (next is "дома" && i - subject > 1)
            return true;
        if (i + 2 >= words.Length || !PlainGap(text, words[i + 1], words[i + 2]))
            return false;
        return StudyPlace(next, words[i + 2].Read(lower), extended);
    }

    private static bool StudyPlace(ReadOnlySpan<char> prep, ReadOnlySpan<char> location, bool extended) =>
        prep is "в" or "во" && (IsLocation(location, extended) || location is "школе" or "университете" or "институте"
            or "академии" or "гимназии" or "колледже" or "лицее" or "магистратуре" or "аспирантуре") ||
        prep is "на" && location is "курсах" or "факультете";

    // Только самостоятельная часть «мой друг сейчас учится в школе».
    // Исключаем зависимый инфинитив и общий союз «знаю, что ... и ...».
    internal static bool StudyStatement(ReadOnlySpan<string> words)
    {
        if (words.Length < 4 || words[^3] is not ("учится" or "учиться") ||
            !StudyPlace(words[^2], words[^1], true)) return false;
        var subject = words[..^3];
        if (subject[^1] is "сейчас" or "уже" or "теперь") subject = subject[..^1];
        return subject.Length > 0 && subject[^1] != "кто" && StudySubject(subject[^1]) &&
            subject[..^1] is [] or ["мой" or "моя" or "наш" or "наша"] or ["у", "меня" or "нас"];
    }

    private static Edit FindPlace(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool extended)
    {
        if (i == 0 || !PlainGap(text, words[i - 1], words[i]))
            return default;
        var token = words[i];
        var place = token.Read(lower);
        var preposition = words[i - 1].Read(lower);
        var isPlace = preposition switch
        {
            "в" or "во" => IsLocation(place, extended) || IsDestination(place, extended),
            "из" or "изо" => IsOrigin(place, extended),
            "на" => place is "урале" or "урал" or "алтае" or "алтай" or "украине" or "украину",
            "с" or "со" => place is "урала" or "алтая" or "украины",
            "по" => place is "китаю" or "японии" or "россии" or "германии" or "франции" or "италии"
                or "москве" or "петербургу" or "европе" or "азии" or "сибири" or "уралу" or "алтаю",
            _ => false,
        };
        if (!isPlace)
            return default;

        var raw = token.Read(text);
        if (place.StartsWith("санкт-петербург", StringComparison.Ordinal))
        {
            if (!raw[1..6].SequenceEqual(place[1..6]) || !raw[7..].SequenceEqual(place[7..]) ||
                char.IsUpper(raw[0]) && char.IsUpper(raw[6]))
                return default;
            return new Edit(token.Start, token.End, "Санкт-П" + place[7..].ToString());
        }
        if (!raw.SequenceEqual(place))
            return default;
        return new Edit(token.Start, token.Start + 1, char.ToUpperInvariant(raw[0]).ToString());
    }

    private static bool IsLocation(ReadOnlySpan<char> w, bool extended) => w is
        "китае" or "россии" or "японии" or "германии" or "франции" or "италии" or "казахстане" or "корее" or "индии"
        or "украине" or "беларуси" or "польше" or "турции" or "европе" or "азии" or "америке" or "сибири"
        or "москве" or "петербурге" or "санкт-петербурге" or "казани" or "екатеринбурге" or "новосибирске"
        or "пекине" or "шанхае" or "токио" or "париже" or "берлине" or "лондоне" || extended && w is
        "канаде" or "бразилии" or "мексике" or "испании" or "португалии" or "армении" or "грузии" or "узбекистане"
        or "вьетнаме" or "таиланде" or "египте" or "норвегии" or "швеции" or "финляндии" or "австрии" or "швейцарии"
        or "израиле" or "чехии" or "сербии" or "австралии" or "риме" or "варшаве" or "праге";

    private static bool IsDestination(ReadOnlySpan<char> w, bool extended) => w is
        "китай" or "россию" or "японию" or "германию" or "францию" or "италию" or "казахстан" or "корею" or "индию"
        or "украину" or "беларусь" or "польшу" or "турцию" or "европу" or "азию" or "америку" or "сибирь"
        or "москву" or "петербург" or "санкт-петербург" or "казань" or "екатеринбург" or "новосибирск"
        or "пекин" or "шанхай" or "токио" or "париж" or "берлин" or "лондон" || extended && w is
        "канаду" or "бразилию" or "мексику" or "испанию" or "португалию" or "армению" or "грузию" or "узбекистан"
        or "вьетнам" or "таиланд" or "египет" or "норвегию" or "швецию" or "финляндию" or "австрию" or "швейцарию"
        or "израиль" or "чехию" or "сербию" or "австралию" or "рим" or "варшаву" or "прагу";

    private static bool IsOrigin(ReadOnlySpan<char> w, bool extended) => w is
        "китая" or "россии" or "японии" or "германии" or "франции" or "италии" or "казахстана" or "кореи" or "индии"
        or "украины" or "беларуси" or "польши" or "турции" or "европы" or "азии" or "америки" or "сибири"
        or "москвы" or "петербурга" or "санкт-петербурга" or "казани" or "екатеринбурга" or "новосибирска"
        or "пекина" or "шанхая" or "токио" or "парижа" or "берлина" or "лондона" || extended && w is
        "канады" or "бразилии" or "мексики" or "испании" or "португалии" or "армении" or "грузии" or "узбекистана"
        or "вьетнама" or "таиланда" or "египта" or "норвегии" or "швеции" or "финляндии" or "австрии" or "швейцарии"
        or "израиля" or "чехии" or "сербии" or "австралии" or "рима" or "варшавы" or "праги";

    private static Edit FindEnumeration(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        var current = words[i];
        var value = current.Read(lower);
        if (value is "итакдалее")
            return new Edit(current.Start, current.End, EnumerationCase(current.Read(text), "и так далее"));
        if (i == 0 || !PlainGap(text, words[i - 1], current))
            return default;
        var previous = words[i - 1];
        if (previous.Read(lower) is "и" && value is "такдалее")
            return new Edit(current.Start, current.End, EnumerationCase(current.Read(text), "так далее"));
        if (value is "далее" && i >= 3 && previous.Read(text).SequenceEqual("итак") &&
            PlainGap(text, words[i - 2], previous) && CommaGap(text, words[i - 3], words[i - 2]))
            return new Edit(previous.Start, previous.End, "и так");
        return default;
    }

    private static string? EnumerationCase(ReadOnlySpan<char> source, string replacement)
    {
        var upper = 0;
        foreach (var ch in source)
            upper += char.IsUpper(ch) ? 1 : 0;
        if (upper == 0)
            return replacement;
        if (upper == source.Length)
            return replacement.ToUpperInvariant();
        return upper == 1 && char.IsUpper(source[0])
            ? string.Concat(char.ToUpperInvariant(replacement[0]).ToString(), replacement.AsSpan(1))
            : null;
    }

    private static bool SpeechVerb(ReadOnlySpan<char> word) => word is
        "сказал" or "сказала" or "сказали" or "ответил" or "ответила" or "ответили"
        or "сообщил" or "сообщила" or "сообщили" or "объяснил" or "объяснила" or "объяснили";

    private static Edit FindMark(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i,
        bool extended, bool clipped)
    {
        if (i + 1 >= words.Length || !PlainGap(text, words[i], words[i + 1]))
            return default;
        var token = words[i];
        var word = token.Read(lower);
        var next = words[i + 1].Read(lower);
        // Второй инфинитив зависит от того же сказуемого. Перед ним закрывается придаточное.
        if (extended && next is "и" && i >= 2 && i + 2 < words.Length &&
            word is "работает" or "работают" or "устроено" or "устроен" or "устроена" or "устроены" or "выглядит" &&
            PlainGap(text, words[i + 1], words[i + 2]) &&
            (words[i + 2].Read(lower) is "улучшить" or "исправить" or "добавить" or "предложить" or "сделать"
                or "применить" or "реализовать" or "обновить" or "изменить" or "повторить" or "сравнить" ||
                // «Узнать, как это работает и объяснить ли это коллегам».
                i + 3 < words.Length && words[i + 3].Read(lower) is not "ли" &&
                words[i + 2].Read(lower) is "рассказать" or "объяснить" or "показать" or "описать" or "подсказать"))
        {
            for (int j = i - 1; j >= 1 && j >= i - 4 && PlainGap(text, words[j], words[j + 1]); j--)
            {
                if (words[j].Read(lower) is "как" && CommaGap(text, words[j - 1], words[j]) &&
                    words[j - 1].Read(lower) is "посмотреть" or "проверить" or "узнать" or "выяснить"
                        or "понять" or "разобраться" or "изучить")
                    return new Edit(token.End, token.End, ",");
            }
        }
        if (i > 0 && PlainGap(text, words[i - 1], token))
        {
            var previous = words[i - 1].Read(lower);
            var nextIsSubject = Pronoun(next) || next is "это" or "всё" or "все" or "должно";
            if ((word is "идее" && previous is "по" || extended && word is "что" && previous is "если") &&
                nextIsSubject && IntroStart(text, lower, words, i - 1, clipped))
                return new Edit(token.End, token.End, ",");
            if (word is "вот" && previous is "так" && IsReportingAfter(text, lower, words, i, clipped))
                return new Edit(token.End, token.End, ",");
            if (extended && word is "всему" && previous is "по" && nextIsSubject && i >= 2 &&
                PlainGap(text, words[i - 2], words[i - 1]) && words[i - 2].Read(lower) is "судя" &&
                IntroStart(text, lower, words, i - 2, clipped))
                return new Edit(token.End, token.End, ",");

            if (SpeechVerb(word) && Pronoun(previous))
            {
                if (next is "у" && i + 3 < words.Length && PlainGap(text, words[i + 1], words[i + 2]) &&
                    PlainGap(text, words[i + 2], words[i + 3]) && words[i + 2].Read(lower) is
                        "него" or "неё" or "нее" or "них" or "нас" or "меня" or "тебя" or "вас" &&
                    HasExistentialPredicate(text, lower, words, i + 3))
                    return new Edit(token.End, token.End, ":");
                if (next is "что" && i >= 3 && i + 2 < words.Length && PlainGap(text, words[i + 1], words[i + 2]) &&
                    words[i + 2].Read(lower) is not ("угодно" or "попало" or "ли" or "бы" or "ни" or "к" or "за") &&
                    IsReportingAfter(text, lower, words, i - 2, clipped))
                    return new Edit(token.End, token.End, ",");
            }
        }
        return default;
    }

    private static bool HasExistentialPredicate(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        var verb = words[i].Read(lower);
        if (verb is "нет" or "будет" or "будут" or "была" or "было" or "были")
            return true;
        // «Есть» также означает «принимать пищу»: ждём подтверждения значения существования.
        return verb is "есть" && i + 1 < words.Length && PlainGap(text, words[i], words[i + 1]) &&
            words[i + 1].Read(lower) is "возможность" or "ответ" or "ответы" or "вариант" or "варианты" or "план" or "планы"
                or "вопрос" or "вопросы" or "время" or "идея" or "идеи" or "задача" or "задачи" or "проблема" or "проблемы"
                or "предложение" or "предложения" or "опыт" or "доступ" or "поддержка" or "права" or "разрешение" or "право"
                or "данные" or "информация" or "деньги" or "результат" or "доказательства" or "причина" or "выбор"
                or "решение" or "команда" or "группа" or "документы" or "договор" or "ресурсы" or "связь";
    }

    private static bool IntroStart(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool clipped) =>
        StartsClause(text, words, i, clipped) || i > 0 && PlainGap(text, words[i - 1], words[i]) &&
        words[i - 1].Read(lower) is "а" or "ну" or "но" or "и" && StartsClause(text, words, i - 1, clipped);

    private static bool IsReportingAfter(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool clipped) =>
        i > 0 && i + 2 < words.Length && words[i].Read(lower) is "вот" && words[i - 1].Read(lower) is "так" &&
        PlainGap(text, words[i - 1], words[i]) && IntroStart(text, lower, words, i - 1, clipped) &&
        (PlainGap(text, words[i], words[i + 1]) || CommaGap(text, words[i], words[i + 1])) &&
        Pronoun(words[i + 1].Read(lower)) && PlainGap(text, words[i + 1], words[i + 2]) &&
        (SpeechVerb(words[i + 2].Read(lower)) || words[i + 2].Read(lower) is "думаю" or "решили");
}
