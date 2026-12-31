namespace PravVyd.Infrastructure;

internal static class RussianWritingRules
{
    private const int MaxWords = 32;
    private const int MaxLength = 512;

    private readonly record struct Word(int Start, int End, int EndWithMarks)
    {
        public bool IsPlain => End == EndWithMarks;
        public ReadOnlySpan<char> Read(ReadOnlySpan<char> text) => text[Start..End];
    }

    private readonly record struct Edit(int Start, int End, string? Replacement)
    {
        public string Apply(string text) => string.Concat(text.AsSpan(0, Start), Replacement, text.AsSpan(End));
    }

    public static string? Correct(string text, bool extended, ReadOnlySpan<MarkScores> scores = default,
        bool clipped = false, bool pending = false, bool places = true)
    {
        if (text.Length is 0 or > MaxLength)
            return null;

        // Разбираем только короткий хвост, без строк и коллекций на каждое слово.
        Span<char> lower = stackalloc char[text.Length];
        text.AsSpan().ToLowerInvariant(lower);
        Span<Word> buffer = stackalloc Word[MaxWords];
        var start = Math.Max(text.LastIndexOf('—'), text.LastIndexOf(':'));
        if (start >= 0 && (start + 2 >= text.Length || text[start + 1] != ' ')) return null;
        var count = ReadWords(lower, buffer, start < 0 ? 0 : start + 2);
        if (count == 0)
            return null;

        var words = buffer[..count];
        var last = words[^1];
        if (extended && FindPairEdit(text, lower, words) is { Replacement: not null } pair)
            return pair.Apply(text);

        var spelling = FindSpelling(last.Read(lower), extended) ?? FindInflection(text, lower, words);
        var replacement = spelling is null ? null : MatchCase(last.Read(text), spelling);
        var comma = FindComma(text, lower, words, extended);

        if (replacement is not null)
        {
            var changed = new Edit(last.Start, last.End, replacement).Apply(text);
            if (comma >= 0 && changed.Length < text.Length) changed = changed.Insert(comma, ",");
            return changed;
        }
        return RussianConversation.Correct(text, extended, clipped, pending, places) ??
            RussianGrammar.Correct(text, extended) ??
            RussianPunctuation.Insert(text, scores, extended, clipped: clipped, rule: comma);
    }

    private static int ReadWords(ReadOnlySpan<char> text, Span<Word> words, int endWithMarks)
    {
        var count = 0;
        while (endWithMarks < text.Length)
        {
            var start = endWithMarks;
            var end = start;
            while (end < text.Length && text[end] is (>= 'а' and <= 'я') or 'ё')
                end++;
            if (end > start && end < text.Length && text[end] == '-')
            {
                var hyphen = end++;
                while (end < text.Length && text[end] is (>= 'а' and <= 'я') or 'ё')
                    end++;
                if (end == hyphen + 1) return 0;
            }
            if (end == start || count == words.Length)
                return 0;

            endWithMarks = end;
            var sentenceEnd = false;
            if (endWithMarks < text.Length && text[endWithMarks] == ',')
                endWithMarks++;
            else
            {
                while (endWithMarks < text.Length && text[endWithMarks] is '.' or '!' or '?')
                {
                    sentenceEnd = true;
                    endWithMarks++;
                }
            }

            words[count++] = new Word(start, end, endWithMarks);
            if (endWithMarks == text.Length)
                break;
            if (text[endWithMarks++] != ' ' || endWithMarks == text.Length)
                return 0;
            if (sentenceEnd)
                count = 0;
        }
        return count;
    }

    private static string? FindSpelling(ReadOnlySpan<char> word, bool extended)
    {
        var common = word switch
        {
            "здраствуйте" or "здравствуте" => "здравствуйте",
            "здраствуй" => "здравствуй",
            "пожалуста" or "пожалуйсто" => "пожалуйста",
            "раотает" or "рабтает" or "рабоатет" or "рабоает" or "работет" => "работает",
            "раотают" or "рабтают" or "рабоают" => "работают",
            "раотать" or "рабтать" or "рабоать" => "работать",
            "раотал" or "рабтал" => "работал",
            "раотала" or "рабтала" => "работала",
            "спосибо" or "спсибо" => "спасибо",
            "извените" => "извините",
            "извени" => "извини",
            "извеняюсь" => "извиняюсь",
            "сдесь" => "здесь",
            "сечас" or "сеичас" => "сейчас",
            "севодня" or "сегдня" => "сегодня",
            "завтро" => "завтра",
            "вчира" => "вчера",
            "провильно" or "правельно" => "правильно",
            "неправельно" => "неправильно",
            "интерестно" => "интересно",
            "интерестный" => "интересный",
            "извесно" => "известно",
            "извесный" => "известный",
            "чесно" => "честно",
            "бешенный" => "бешеный",
            "бешенная" => "бешеная",
            "бешенное" => "бешеное",
            "бешенные" => "бешеные",
            "бешенного" => "бешеного",
            "бешенную" => "бешеную",
            "бешенной" => "бешеной",
            "будующий" => "будущий",
            "будующее" => "будущее",
            "следущий" => "следующий",
            "следущая" => "следующая",
            "следущее" => "следующее",
            "вообше" => "вообще",
            "врядли" or "врятли" => "вряд ли",
            "впринципе" => "в принципе",
            "вобщем" => "в общем",
            "вобщемто" => "в общем-то",
            "почемуто" => "почему-то",
            "почемунибудь" => "почему-нибудь",
            "чтото" => "что-то",
            "чтонибудь" => "что-нибудь",
            "ктонибудь" => "кто-нибудь",
            "какнибудь" => "как-нибудь",
            "какойнибудь" => "какой-нибудь",
            "когданибудь" => "когда-нибудь",
            "гденибудь" => "где-нибудь",
            "всётаки" => "всё-таки",
            "всетаки" => "все-таки",
            "изза" => "из-за",
            "навероне" or "навреное" => "наверное",
            "помоему" => "по-моему",
            "немогу" => "не могу",
            "ненадо" => "не надо",
            "неполучается" => "не получается",
            "неполучится" => "не получится",
            "неполучиться" => "не получиться",
            "всмысле" => "в смысле",
            "незнаю" => "не знаю",
            "незнаешь" => "не знаешь",
            "несмогу" => "не смогу",
            "нехочу" => "не хочу",
            "какбудто" or "какбуто" => "как будто",
            "чтоли" => "что ли",
            "потомучто" => "потому что",
            _ => null,
        };
        if (common is not null || !extended)
            return common;

        return word switch
        {
            "адресс" => "адрес",
            "адресса" => "адреса",
            "адрессу" => "адресу",
            "адрессом" => "адресом",
            "агенство" => "агентство",
            "будте" => "будьте",
            "впечетление" => "впечатление",
            "девченка" or "девчёнка" => "девчонка",
            "инциндент" => "инцидент",
            "прецендент" => "прецедент",
            "каличество" => "количество",
            "компютер" => "компьютер",
            "програма" => "программа",
            "програмирую" => "программирую",
            "празник" => "праздник",
            "попробывать" => "попробовать",
            "подскользнуться" => "поскользнуться",
            "путешевствие" => "путешествие",
            "прийдти" or "придти" => "прийти",
            "прийду" => "приду",
            "прийдет" => "придет",
            "прийдёт" => "придёт",
            "паралельно" => "параллельно",
            "симпотичный" => "симпатичный",
            "симпотичная" => "симпатичная",
            "учавствовать" => "участвовать",
            "учавствую" => "участвую",
            "чуство" or "чусвтво" => "чувство",
            "чуствовать" => "чувствовать",
            _ => null,
        };
    }

    private static string? FindInflection(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words)
    {
        var last = words[^1];
        var word = last.Read(lower);
        if (!word.EndsWith("тся", StringComparison.Ordinal) && !word.EndsWith("ться", StringComparison.Ordinal))
            return null;

        var previous = words.Length > 1 && words[^2].IsPlain ? words[^2].Read(lower) : default;
        // «Пока не ставится» и «может пока не ставиться» отличаются управляющим глаголом.
        if (word is "ставиться" or "ставится" or "грузиться" or "грузится" or "крепиться" or "крепится")
        {
            int k = words.Length - 2;
            if (previous is "не") k--;
            bool adverb = k >= 0 && words[k].IsPlain && words[k].Read(lower) is "пока" or "сейчас" or "теперь"
                or "вообще" or "никак" or "всё" or "все" or "автоматически" or "иногда" or "почему-то";
            if (adverb) k--;
            var subject = k >= 0 && words[k].IsPlain ? words[k].Read(lower) : default;
            if (NeedsInfinitive(subject) || subject is "может" or "мог" or "могла" or "могло" or "могли"
                or "должен" or "должна" or "должно" or "должны" or "перестал" or "перестало" or "перестала")
                return word.EndsWith("тся", StringComparison.Ordinal) ? string.Concat(word[..^2], "ься") : null;
            // «Файл пока грузиться не будет». В незаконченной утвердительной фразе
            // управляющее слово может быть справа. В вопросе оно часто стоит до подлежащего.
            if (previous is not "не" && last.IsPlain) return null;
            for (int j = k - 1; j >= 0 && words[j].IsPlain; j--)
            {
                var earlier = words[j].Read(lower);
                if (earlier is "что" or "если" or "когда" or "почему" or "как") break;
                if (NeedsInfinitive(earlier) || earlier is "может" or "мог" or "могла" or "могло" or "могли"
                    or "перестал" or "перестало" or "перестала") return null;
            }
            bool finiteSubject = subject is "он" or "она" or "оно" or "это" or "запятая" or "точка" or "знак" or "тире"
                or "программа" or "приложение" or "модель" or "версия" or "игра" or "обновление" or "файл" or "сайт"
                or "страница" or "проект" or "ничего" or "всё" or "все" or "почему" ||
                k >= 1 && words[k - 1].IsPlain && words[k - 1].Read(lower) is "у" &&
                subject is "меня" or "нас" or "вас" or "них" or "тебя" or "него" or "нее" or "неё";
            if (word.EndsWith("ться", StringComparison.Ordinal) &&
                (finiteSubject || previous is "не" && adverb && (subject.IsEmpty || subject is "ну" or "но" or "а")))
                return string.Concat(word[..^3], "ся");
        }
        if (word is "получиться" && words.Length >= 3)
        {
            int who = words.Length - (previous is "не" or "всё" or "все" or "точно" or "тоже" ? 3 : 2);
            // «У нас получится», но «может у нас получиться», «должно получиться».
            if (who >= 1 && words[who - 1].IsPlain && words[who - 1].Read(lower) is "у" &&
                words[who].IsPlain && words[who].Read(lower) is "нас" or "вас" or "меня" or "тебя" or "них" or "него" or "нее" or "неё" &&
                (who == 1 || !words[who - 2].IsPlain || words[who - 2].Read(lower) is "что" or "думаешь" or "думаете"
                    or "надеюсь" or "думаю" or "если" or "а" or "когда" or "теперь" or "точно" or "но" or "и"))
                return "получится";
        }
        if (word is "нравиться" && previous is "мне" or "тебе" or "нам" or "вам" or "им" &&
            (words.Length == 2 || words[^3].Read(lower) is "это" or "что" or "очень" or "но" or "а" or "почему" or "и"))
            return "нравится";
        if (NeedsInfinitive(previous) || previous is "может" && words.Length > 2 &&
            words[^3].IsPlain && words[^3].Read(lower) is "он" or "она" or "оно" or "это")
        {
            return word switch
            {
                "учится" or "лечится" or "нравится" or "делится" or "трудится" or "злится" or "ленится"
                    or "торопится" or "веселится" or "гордится" or "мирится" or "встретится" or "согласится"
                    or "появится" or "изменится" or "справится" or "договорится" or "получится" or "вернутся"
                    or "проснутся" or "улыбнутся" or "улыбатся" or "заниматся" or "пытатся" or "старатся"
                    or "встречатся" or "кататся" or "остановится" or "разобратся" or "проверятся"
                    or "научится" or "добавится" or "открытся" => string.Concat(word[..^2], "ься"),
                "боится" or "боиться" => "бояться",
                "старается" or "стараеться" => "стараться",
                "занимается" or "занимаеться" => "заниматься",
                "встречается" or "встречаеться" => "встречаться",
                "пытается" or "пытаеться" => "пытаться",
                "смеется" or "смеётся" => "смеяться",
                _ => null,
            };
        }

        // Эти формы с «ь» отсутствуют. Формы вроде «учиться» проверяем только при явном подлежащем и конце фразы.
        var finite = word switch
        {
            "кажеться" or "хочеться" or "получаеться" or "являеться" or "удаёться"
                or "удаеться" or "остаеться" or "остаёться" or "стараеться" or "встречаеться"
                or "занимаеться" or "пытаеться" or "делаеться" => true,
            _ => false,
        };
        var sentenceEnd = !last.IsPlain && text[last.End] is '.' or '!' or '?';
        if (sentenceEnd && previous is "он" or "она" or "оно" or "это")
            finite |= word is "учиться" or "лечиться" or "нравиться" or "делиться" or "трудиться"
                or "злиться" or "лениться" or "торопиться" or "веселиться" or "гордиться" or "мириться"
                or "встретиться" or "согласиться" or "появиться" or "измениться" or "справиться" or "получиться";
        if (sentenceEnd && previous is "они")
            finite |= word is "вернуться" or "проснуться" or "улыбнуться";
        return finite ? string.Concat(word[..^3], "ся") : null;
    }

    private static bool NeedsInfinitive(ReadOnlySpan<char> previous) => previous is
        "хочу" or "хочешь" or "хочет" or "хотим" or "хотите" or "хотят" or "хочется" or "хотел" or "хотела"
        or "могу" or "можешь" or "можем" or "можете" or "могут" or "нужно" or "можно" or "нельзя" or "надо"
        or "должен" or "должна" or "должны" or "должно" or "придётся" or "придется" or "пора"
        or "буду" or "будешь" or "будет" or "будем" or "будете" or "будут" or "собираюсь" or "планирую";

    private static Edit FindPairEdit(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words)
    {
        if (words.Length >= 2 && words[^2].IsPlain)
        {
            var a = words[^2].Read(lower);
            var b = words[^1].Read(lower);
            if (b is "нибудь" && a is "какой" or "какая" or "какое" or "какую" or "какие" or "каком" or "каких"
                or "какого" or "какому" or "каким" or "какими" or "как" or "кто" or "что" or "где" or "когда"
                or "кому" or "куда" or "зачем" or "откуда" or "кого" or "чего" or "чем" or "чём" or "сколько"
                or "почему" or "чей" or "чья" or "чьё" or "чьи" or "кем" or "чему" or "ком" ||
                a is "из" && b is "за" or "под" || a is "всё" or "все" && b is "таки")
                return new Edit(words[^2].End, words[^1].Start, "-");
        }
        if (words.Length < 3)
            return default;

        var last = words[^1];
        var previous = words[^2];
        var left = words[^3];
        var word = last.Read(lower);
        var prev = previous.Read(lower);
        if (left.IsPlain && previous.IsPlain && prev is "то" &&
            (left.Read(lower) is "где" or "почему" or "куда" or "когда" or "зачем" or "откуда" &&
                word is "я" or "ты" or "мы" or "он" or "она" or "они" or "вы" or "это" or "тут" or "там" or "здесь"
                or "рядом" or "далеко" or "запятые" or "знаки" or "буквы" or "слова" or "ошибки" or "запятая"
                or "страница" or "программа" or "приложения" or "сайт" or "файлы" or "пропал" or "был" or "были" or "была" ||
             left.Read(lower) is "где" && word is "снова" or "уже" or "ещё" or "еще" or "работает" or "сработало"
                or "получилось" or "пропало" or "появилось" or "сломалось" or "можно" or "нельзя" or "есть" or "так" or "около" ||
             left.Read(lower) is "как" && word is "раз" or "сейчас" or "странно" or "плохо" or "недавно" or "давно" ||
             left.Read(lower) is "что" && word is "пошло" or "случилось" or "произошло" or "сломалось" or "изменилось" ||
             left.Read(lower) is "кто" && word is "сказал" or "сделал" or "прислал" or "написал" or "звонил"))
            return new Edit(left.End, previous.Start, "-");
        if (previous.IsPlain && prev is "и" && left.IsPlain &&
            left.Read(lower) is "одно" && word is "тоже")
            return new Edit(last.Start, last.End, MatchCase(last.Read(text), "то же"));

        if (previous.IsPlain && prev is "тоже" && left.IsPlain && left.Read(lower) is "это" &&
            word is "самое" && !last.IsPlain && text[last.End] is '.' or '!' or '?')
            return new Edit(previous.Start, previous.End, MatchCase(previous.Read(text), "то же"));

        if (word is "согласен" or "согласна" or "согласны" && IsAgreement(words[..^1], lower))
            return JoinPair(text, left, previous, "тоже");

        if (prev is "так" && previous.IsPlain && word is "думаю" or "думаешь" or "думает" or "думаем"
            or "думают" or "считаю" or "считаешь" or "считает" or "считаем" or "считают" &&
            IsAgreement(words[..^2], lower))
            return JoinPair(text, words[^4], left, "тоже");

        if (words.Length == 3 && left.IsPlain && left.Read(lower) is "чтобы" && previous.IsPlain &&
            prev is "ни" && word is "случилось" or "произошло")
            return new Edit(left.Start, left.End, MatchCase(left.Read(text), "что бы"));

        if (words.Length == 4 && words[0].IsPlain && words[0].Read(lower) is "чтобы" && left.IsPlain &&
            left.Read(lower) is "я" or "ты" or "он" or "она" or "мы" or "вы" or "они" && previous.IsPlain &&
            prev is "ни" && word is "делал" or "делала" or "делали" or "сделал" or "сделала" or "сделали"
                or "говорил" or "говорила" or "говорили" or "сказал" or "сказала" or "сказали")
            return new Edit(words[0].Start, words[0].End, MatchCase(words[0].Read(text), "что бы"));

        // После «что бы ты» ждём ещё слово. В «что бы ты ни решил» склейка не нужна.
        if (words.Length >= 5 && words[^4].IsPlain && words[^4].Read(lower) is "что" &&
            left.IsPlain && left.Read(lower) is "бы" && previous.IsPlain &&
            prev is "я" or "ты" or "он" or "она" or "мы" or "вы" or "они" &&
            word is "пришел" or "пришёл" or "пришла" or "пришли" or "сделал" or "сделала" or "сделали"
                or "помог" or "помогла" or "помогли" or "успел" or "успела" or "успели"
                or "написал" or "написала" or "написали" or "проверил" or "проверила" or "проверили"
                or "работал" or "работала" or "работали" or "был" or "была" or "были")
        {
            var verb = words[^5];
            if (WantsClause(verb.Read(lower)))
            {
                var pair = JoinPair(text, words[^4], left, "чтобы");
                if (verb.IsPlain && pair.Replacement is not null)
                    return new Edit(verb.End, pair.End, ", " + pair.Replacement);
                return pair;
            }
        }
        return default;
    }

    private static bool IsAgreement(ReadOnlySpan<Word> words, ReadOnlySpan<char> lower) => words.Length >= 3 &&
        words[^1].IsPlain && words[^1].Read(lower) is "же" && words[^2].IsPlain && words[^2].Read(lower) is "то" &&
        words[^3].IsPlain && words[^3].Read(lower) is "я" or "ты" or "он" or "она" or "мы" or "вы" or "они";

    private static Edit JoinPair(string text, Word first, Word second, string together)
    {
        var replacement = MatchCase(text.AsSpan(first.Start, second.End - first.Start), together);
        return new Edit(first.Start, second.End, replacement);
    }

    private static int FindComma(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, bool extended)
    {
        // Ждём следующее слово, когда оно отличает придаточное от «что угодно», «что ли», «что к чему».
        for (var i = Math.Max(0, words.Length - 2); i < words.Length; i++)
        {
            var marker = words[i];
            var next = i + 1 < words.Length ? words[i + 1].Read(lower) : default;
            var connector = marker.Read(lower);
            if (i == 0)
            {
                if (marker.IsPlain && connector is "может" && next is "я" or "ты" or "мы" or "вы" or "они")
                    return marker.End;
                continue;
            }

            var previous = words[i - 1];
            if (!previous.IsPlain || char.IsUpper(text[marker.Start]) && !char.IsUpper(text[previous.End - 1]))
                continue;

            var before = previous.Read(lower);
            if (connector is "но" && before is not ("ну" or "хотя" or "или" or "а"))
                return previous.End;
            if (connector is "а" && i >= 2 && before is not ("ну" or "класс" or "группа" or "пункт" or "раздел"
                or "часть" or "вариант" or "витамин" or "тип" or "буква" or "литера") && next is "я" or "ты"
                    or "он" or "она" or "мы" or "вы" or "они" or "затем" or "потом" or "также")
                return previous.End;
            if (connector is "чтобы" && (marker.IsPlain || !next.IsEmpty) && (WantsClause(before) || before is "так" ||
                extended && before is "сделай" or "сделаем" or "сделать" or "сделал" or "сделали" or "нужно"
                    or "надо" or "важно" or "хочется" or "главное" or "желательно" or "необходимо"))
                return previous.End;
            if (extended && marker.IsPlain && !next.IsEmpty)
            {
                // Просьбы в переписке. «Покажи как есть» и «скажи как можно раньше» неоднозначны.
                bool howClause = connector is "как" && next is "я" or "ты" or "мы" or "вы" or "он" or "она" or "они"
                    or "это" or "оно" or "работает" or "работают" or "выглядит" or "выглядят" or "лучше"
                    or "сделать" or "проверить" or "понять" or "исправить" or "настроить" or "открыть"
                    or "запустить" or "установить" or "добавить" or "найти" or "убрать" or "включить" or "отключить";
                if ((howClause || connector is "почему" or "где" or "когда" or "зачем" or "куда" or "насколько") &&
                    before is "подскажи" or "покажи" or "объясни" or "проверь" or "посмотри" or "расскажи"
                        or "напиши" or "скажи" or "узнай" or "выясни" or "понимаю" or "понять" or "знаю" &&
                    next is not ("есть" or "можно" or "надо" or "нужно" or "следует" or "угодно" or "попало" or "то" or "нибудь"
                        or "обычно" or "всегда" or "раньше" or "будто" or "бы" or "раз"))
                    return previous.End;
                // Косвенные падежи часто зависят от предлога: «во время которого»,
                // «благодаря которому». Не ставим запятую внутри такой конструкции.
                if (connector is "который" or "которая" or "которое" or "которые" or "которую" &&
                    before.Length >= 3 && before is not ("для" or "при" or "про" or "под" or "над" or "без"
                        or "через" or "среди" or "между" or "после" or "около" or "перед" or "вокруг" or "как"
                        or "или" or "уже" or "именно" or "только" or "вот" or "это" or "что" or "спустя"
                        or "включая" or "исключая" or "несмотря" or "сквозь"))
                    return previous.End;
            }
            if (connector is not "что" || !marker.IsPlain)
                continue;

            if (before is "потому" && i >= 2 && words[i - 2].IsPlain)
                return words[i - 2].Read(lower) switch
                {
                    "не" or "именно" or "только" or "лишь" or "даже" or "исключительно" or "просто"
                        or "это" or "всё" or "все" => previous.End,
                    "как" or "раз" or "отчасти" or "вероятно" or "возможно" or "наверное" or "может"
                        or "а" or "и" or "но" or "да" or "или" or "либо" => -1,
                    _ => words[i - 2].End,
                };

            if (before is "надеюсь" or "надеешься" or "надеемся" or "уверен" or "уверена" or "уверены"
                or "оказалось" or "рад" or "рада" or "рады" ||
                i >= 2 && before is "том" && words[i - 2].IsPlain && words[i - 2].Read(lower) is "в" or "о")
                return previous.End;

            if (next.IsEmpty || next is "угодно" or "попало" or "придётся" or "придется" or "бы" or "ли" or "ни"
                or "к" or "за" or "да" or "почём" or "почем" or "то")
                continue;

            if (before is "думаю" or "думаешь" or "думает" or "думаем" or "думают" or "знаю" or "знаешь"
                or "знает" or "знаем" or "знают" or "считаю" or "считает" or "понимаю" or "понимаешь" or "понял"
                or "поняла" or "сказал" or "сказала" or "сказали" or "кажется" or "жаль")
                return previous.End;

            if (extended && before is "говорил" or "говорила" or "решил" or "решила" or "видел" or "видела"
                or "слышал" or "слышала" or "полагаю" or "предполагаю" or "заметил" or "заметила" or "проверь"
                or "посмотри" or "подскажи" or "скажи" or "покажи" or "объясни" or "узнай" or "вижу" or "значит")
                return previous.End;
        }
        return -1;
    }

    private static bool WantsClause(ReadOnlySpan<char> word) => word is
        "хочу" or "хочешь" or "хочет" or "хотим" or "хотите" or "хотят" or "хотел" or "хотела" or "хотели"
        or "хочется" or "хотелось" or "прошу" or "просим" or "попросил" or "попросила" or "попросили";

    private static string? MatchCase(ReadOnlySpan<char> original, string replacement)
    {
        var upper = 0;
        var lower = 0;
        foreach (var ch in original)
        {
            if (char.IsUpper(ch))
                upper++;
            else if (char.IsLower(ch))
                lower++;
        }
        if (upper == 0)
            return replacement;
        if (lower == 0)
            return replacement.ToUpperInvariant();
        return upper == 1 && char.IsUpper(original[0])
            ? string.Concat(char.ToUpperInvariant(replacement[0]).ToString(), replacement.AsSpan(1))
            : null;
    }
}
