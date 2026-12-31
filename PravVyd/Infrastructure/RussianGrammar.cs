namespace PravVyd.Infrastructure;

internal static class RussianGrammar
{
    private const int MaxWords = 32;
    private const int MaxLength = 768;

    private enum Gender { Unknown, Masculine, Feminine, Neuter, Plural }
    private enum Person { None, I, You, Third, We, YouPlural, They }

    private readonly record struct Word(int Start, int End)
    {
        public ReadOnlySpan<char> Read(ReadOnlySpan<char> text) => text[Start..End];
    }

    private readonly record struct Edit(int Start, int End, string? Replacement)
    {
        public string Apply(string text) => string.Concat(text.AsSpan(0, Start), Replacement, text.AsSpan(End));
    }

    public static string? Correct(string text, bool extended)
    {
        if (text.Length is < 3 or > MaxLength)
            return null;

        Span<char> lower = stackalloc char[text.Length];
        text.AsSpan().ToLowerInvariant(lower);
        Span<Word> buffer = stackalloc Word[MaxWords];
        var count = ReadWords(text, buffer);
        var words = buffer[..count];

        // При наборе сначала рассматриваем правую часть, где только что появился контекст для правки.
        for (var i = words.Length - 1; i > 0; i--)
        {
            if (!Adjacent(text, words[i - 1], words[i]))
                continue;
            var edit = FindEdit(text, lower, words, i, extended);
            if (edit.Replacement is not null)
                return edit.Apply(text);
        }
        return null;
    }

    private static int ReadWords(string text, Span<Word> words)
    {
        // С разделителями не склеиваем части слов, а дефисы и цифры остаются частью токена.
        var count = 0;
        var start = text.Length;
        while (start > 0 && count < words.Length)
        {
            while (start > 0 && IsSeparator(text[start - 1]))
                start--;
            var end = start;
            while (start > 0 && !IsSeparator(text[start - 1]))
                start--;
            if (start != end)
                words[count++] = new Word(start, end);
        }
        words[..count].Reverse();
        return count;
    }

    private static bool IsSeparator(char ch) => char.IsWhiteSpace(ch) ||
        ch is ',' or '.' or '!' or '?' or ':' or ';' or '…' or '—' or '–' or '(' or ')' or '«' or '»' or '"';

    private static bool Adjacent(string text, Word left, Word right) =>
        right.Start == left.End + 1 && text[left.End] == ' ';

    private static Edit FindEdit(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool extended)
    {
        var current = words[i];
        var previous = words[i - 1];
        var word = current.Read(lower);
        var prior = previous.Read(lower);
        var hasLeft = i >= 2 && Adjacent(text, words[i - 2], previous);
        var left = hasLeft ? words[i - 2].Read(lower) : default;

        if (prior is "более" && word is "лучше" or "хуже" or "крупнее" or "дешевле" or "дороже" or "быстрее"
            or "точнее" or "удобнее" or "сильнее" or "слабее" or "важнее" or "раньше" or "позже")
            return previous.Start == 0 && char.IsUpper(text[0]) && char.IsLower(text[current.Start])
                ? new Edit(0, current.Start + 1, char.ToUpperInvariant(text[current.Start]).ToString())
                : new Edit(previous.Start, current.Start, "");

        var subject = i - 1;
        while (subject > 0 && i - subject <= 2 && Adjacent(text, words[subject - 1], words[subject]) &&
            words[subject].Read(lower) is "не" or "уже" or "ещё" or "еще" or "вчера" or "тогда" or "сегодня" or "сейчас"
                or "обычно" or "всегда" or "снова")
            subject--;
        var pronoun = words[subject].Read(lower);
        var person = GetPerson(pronoun);
        // «Ты и я говорим»: последнее местоимение само по себе не определяет число.
        bool joined = subject > 0 && GetPerson(words[subject - 1].Read(lower)) != Person.None &&
            text.AsSpan(words[subject - 1].End, words[subject].Start - words[subject - 1].End).SequenceEqual(", ");
        if (person != Person.None && !joined && (subject == 0 || !Adjacent(text, words[subject - 1], words[subject]) ||
            words[subject - 1].Read(lower) is not ("и" or "или" or "либо" or "да" or "как")))
        {
            var verb = ChangePresent(word, person) ?? ChangePast(word, SubjectGender(pronoun));
            var agreement = Replace(text, lower, current, verb);
            if (agreement.Replacement is not null)
                return agreement;
        }

        if (prior is "течении" or "продолжении" && left is "в" && IsDuration(word))
            return Replace(text, lower, previous, prior is "течении" ? "течение" : "продолжение");
        if (extended && left is "течении" or "продолжении" && IsDuration(word) && IsAmount(prior) && i >= 3 &&
            Adjacent(text, words[i - 3], words[i - 2]) && words[i - 3].Read(lower) is "в")
            return Replace(text, lower, words[i - 2], left is "течении" ? "течение" : "продолжение");

        if (IsDativeGovernor(prior) || extended && IsDativeGovernor(left))
        {
            var government = FixGovernment(text, lower, words, i, IsDativeGovernor(prior));
            if (government.Replacement is not null)
                return government;
        }

        if (!extended)
            return default;

        // Название после определения может быть именем или заголовком. Формы в верхнем регистре допустимы для всей фразы.
        if (!char.IsUpper(text[current.Start]) || char.IsUpper(text[previous.End - 1]))
        {
            var gender = NounGender(word);
            var nominal = (HasNominalEvidence(text, lower, words, i, gender, left) ? ChangeModifier(prior, gender) : null)
                ?? ChangeNumber(prior, word);
            var agreement = Replace(text, lower, previous, nominal);
            if (agreement.Replacement is not null)
                return agreement;
        }

        if (prior is "по" && IsTimeContext(text, lower, words, i))
            return Replace(text, lower, current, word switch
            {
                "приезду" => "приезде",
                "прилёту" => "прилёте",
                "прилету" => "прилете",
                "прибытия" or "прибытию" => "прибытии",
                "возвращению" => "возвращении",
                "окончанию" => "окончании",
                "завершению" => "завершении",
                "истечению" => "истечении",
                _ => null,
            });

        if (prior is "за" && IsPayVerb(left) && IsPaidService(word) &&
            (i == 2 || !Adjacent(text, words[i - 3], words[i - 2]) || IsPaymentLead(words[i - 3].Read(lower))))
            return new Edit(previous.Start, current.Start, "");

        if (word is "ввиду" && prior is "иметь" or "имею" or "имеешь" or "имеет" or "имеем" or "имеете"
            or "имей" or "имейте" or "имел" or "имела" or "имели" && HasInMindContext(text, lower, words, i))
            return Replace(text, lower, current, "в виду");

        if (hasLeft && word is "значение" && prior is "важное" or "большое" or "существенное" or "решающее" or "ключевое")
            return Replace(text, lower, words[i - 2], left switch
            {
                "играет" => "имеет",
                "играют" => "имеют",
                "играло" => "имело",
                "играли" => "имели",
                _ => null,
            });
        return default;
    }

    private static Person GetPerson(ReadOnlySpan<char> word) => word switch
    {
        "я" => Person.I,
        "ты" => Person.You,
        "он" or "она" or "оно" => Person.Third,
        "мы" => Person.We,
        "вы" => Person.YouPlural,
        "они" => Person.They,
        _ => Person.None,
    };

    private static Gender SubjectGender(ReadOnlySpan<char> word) => word switch
    {
        "он" => Gender.Masculine,
        "она" => Gender.Feminine,
        "оно" => Gender.Neuter,
        "мы" or "вы" or "они" => Gender.Plural,
        _ => Gender.Unknown,
    };

    internal static bool IsPredicate(string subject, string verb)
    {
        var person = GetPerson(subject);
        if (person == Person.None) return false;
        if (ChangePresent(verb, person) == verb) return true;
        if (person is Person.I or Person.You)
            return ChangePast(verb, Gender.Masculine, includeCurrent: true) == verb ||
                ChangePast(verb, Gender.Feminine, includeCurrent: true) == verb;
        return ChangePast(verb, SubjectGender(subject), includeCurrent: true) == verb;
    }

    private static string? ChangePresent(ReadOnlySpan<char> word, Person person)
    {
        // Эти формы могут вводить реплику или быть вводными даже при пропущенных запятых.
        if (word is "может" or "знаешь" or "знаете" or "думаю" or "думаешь" or "говорят" or "говорит" or "говорю" or "говоришь")
            return null;

        (string? First, string? Second, string? Third, string? We, string? You, string? They) forms = word switch
        {
            "хочу" or "хочешь" or "хочет" or "хотим" or "хотите" or "хотят" or "хочут" or "хочем" or "хотишь"
                => ("хочу", "хочешь", "хочет", "хотим", "хотите", "хотят"),
            "могу" or "можешь" or "может" or "можем" or "можете" or "могут"
                => ("могу", "можешь", "может", "можем", "можете", "могут"),
            "буду" or "будешь" or "будет" or "будем" or "будете" or "будут"
                => ("буду", "будешь", "будет", "будем", "будете", "будут"),
            "иду" or "идёшь" or "идёт" or "идём" or "идёте" or "идут"
                => ("иду", "идёшь", "идёт", "идём", "идёте", "идут"),
            "идешь" or "идет" or "идем" or "идете" => ("иду", "идешь", "идет", "идем", "идете", "идут"),
            "жду" or "ждёшь" or "ждёт" or "ждём" or "ждёте" or "ждут"
                => ("жду", "ждёшь", "ждёт", "ждём", "ждёте", "ждут"),
            "ждешь" or "ждет" or "ждем" or "ждете" => ("жду", "ждешь", "ждет", "ждем", "ждете", "ждут"),
            "знаю" or "знаешь" or "знает" or "знаем" or "знаете" or "знают"
                => ("знаю", "знаешь", "знает", "знаем", "знаете", "знают"),
            "думаю" or "думаешь" or "думает" or "думаем" or "думаете" or "думают"
                => ("думаю", "думаешь", "думает", "думаем", "думаете", "думают"),
            "пишу" or "пишешь" or "пишет" or "пишем" or "пишете" or "пишут"
                => ("пишу", "пишешь", "пишет", "пишем", "пишете", "пишут"),
            "говорю" or "говоришь" or "говорит" or "говорим" or "говорите" or "говорят"
                => ("говорю", "говоришь", "говорит", "говорим", "говорите", "говорят"),
            "делаю" or "делаешь" or "делает" or "делаем" or "делаете" or "делают"
                => ("делаю", "делаешь", "делает", "делаем", "делаете", "делают"),
            "вижу" or "видишь" or "видит" or "видим" or "видите" or "видят"
                => ("вижу", "видишь", "видит", "видим", "видите", "видят"),
            "смогу" or "сможешь" or "сможет" or "сможем" or "сможете" or "смогут"
                => ("смогу", "сможешь", "сможет", "сможем", "сможете", "смогут"),
            "сделаю" or "сделаешь" or "сделает" or "сделаем" or "сделаете" or "сделают"
                => ("сделаю", "сделаешь", "сделает", "сделаем", "сделаете", "сделают"),
            "работаю" or "работаешь" or "работает" or "работаем" or "работаете" or "работают"
                => ("работаю", "работаешь", "работает", "работаем", "работаете", "работают"),
            "читаю" or "читаешь" or "читает" or "читаем" or "читаете" or "читают"
                => ("читаю", "читаешь", "читает", "читаем", "читаете", "читают"),
            "смотрю" or "смотришь" or "смотрит" or "смотрим" or "смотрят"
                => ("смотрю", "смотришь", "смотрит", "смотрим", "смотрите", "смотрят"),
            "понимаю" or "понимает" or "понимаем" or "понимают"
                => ("понимаю", "понимаешь", "понимает", "понимаем", "понимаете", "понимают"),
            "получу" or "получишь" or "получит" or "получим" or "получите" or "получат"
                => ("получу", "получишь", "получит", "получим", "получите", "получат"),
            "помогу" or "поможешь" or "поможет" or "поможем" or "поможете" or "помогут"
                => ("помогу", "поможешь", "поможет", "поможем", "поможете", "помогут"),
            "проверю" or "проверишь" or "проверит" or "проверим" or "проверите" or "проверят"
                => ("проверю", "проверишь", "проверит", "проверим", "проверите", "проверят"),
            "напишу" or "напишешь" or "напишет" or "напишем" or "напишете" or "напишут"
                => ("напишу", "напишешь", "напишет", "напишем", "напишете", "напишут"),
            "считаю" or "считает" or "считаем" or "считаете" or "считают"
                => ("считаю", "считаешь", "считает", "считаем", "считаете", "считают"),
            "использую" or "используешь" or "использует" or "используем" or "используете" or "используют"
                => ("использую", "используешь", "использует", "используем", "используете", "используют"),
            "пытаюсь" or "пытаешься" or "пытается" or "пытаемся" or "пытаетесь" or "пытаются"
                => ("пытаюсь", "пытаешься", "пытается", "пытаемся", "пытаетесь", "пытаются"),
            "занимаюсь" or "занимаешься" or "занимается" or "занимаемся" or "занимаетесь" or "занимаются"
                => ("занимаюсь", "занимаешься", "занимается", "занимаемся", "занимаетесь", "занимаются"),
            "получаю" or "получаешь" or "получает" or "получаем" or "получаете" or "получают"
                => ("получаю", "получаешь", "получает", "получаем", "получаете", "получают"),
            "помню" or "помнит" or "помним" or "помнят"
                => ("помню", "помнишь", "помнит", "помним", "помните", "помнят"),
            _ => default,
        };
        return person switch
        {
            Person.I => forms.First,
            Person.You => forms.Second,
            Person.Third => forms.Third,
            Person.We => forms.We,
            Person.YouPlural => forms.You,
            Person.They => forms.They,
            _ => null,
        };
    }

    private static string? ChangePast(ReadOnlySpan<char> word, Gender gender, bool includeCurrent = false)
    {
        if (gender == Gender.Unknown || word.IsEmpty || word is "было")
            return null;

        var irregular = word switch
        {
            "пришёл" or "пришел" or "пришла" or "пришло" or "пришли" => ("пришёл", "пришла", "пришло", "пришли"),
            "ушёл" or "ушел" or "ушла" or "ушло" or "ушли" => ("ушёл", "ушла", "ушло", "ушли"),
            "пошёл" or "пошел" or "пошла" or "пошло" or "пошли" => ("пошёл", "пошла", "пошло", "пошли"),
            "нашёл" or "нашел" or "нашла" or "нашло" or "нашли" => ("нашёл", "нашла", "нашло", "нашли"),
            "мог" or "могла" or "могло" or "могли" => ("мог", "могла", "могло", "могли"),
            "смог" or "смогла" or "смогло" or "смогли" => ("смог", "смогла", "смогло", "смогли"),
            "согласен" or "согласна" or "согласны" => ("согласен", "согласна", "согласно", "согласны"),
            "готов" or "готова" or "готово" or "готовы" => ("готов", "готова", "готово", "готовы"),
            "должен" or "должна" or "должны" => ("должен", "должна", "должно", "должны"),
            _ => default,
        };
        if (irregular.Item1 is not null)
        {
            // Написание «е» вместо «ё» в правильной форме сохраняем.
            if (gender == Gender.Masculine && word is "пришел" or "ушел" or "пошел" or "нашел")
                return includeCurrent ? word.ToString() : null;
            return ByGender(irregular, gender);
        }

        var tail = word[^1];
        var stem = tail is 'а' or 'о' or 'и' ? word[..^1] : word;
        if (stem is not ("был" or "стал" or "сказал" or "ответил" or "попросил" or "решил" or "подумал" or "хотел"
            or "сделал" or "проверил" or "помогал" or "увидел" or "услышал" or "понял" or "узнал" or "открыл"
            or "закрыл" or "закончил" or "забыл" or "вернул" or "написал" or "прочитал" or "купил" or "ждал" or "писал"
            or "работал" or "смотрел" or "посмотрел" or "заметил" or "настроил" or "сохранил" or "добавил"
            or "делал" or "говорил" or "начал" or "продолжил" or "отправил" or "предложил"
            or "изменил" or "убрал" or "обновил" or "получил" or "установил" or "запустил" or "исправил"))
            return null;
        var ending = gender switch
        {
            Gender.Feminine => "а",
            Gender.Neuter => "о",
            Gender.Plural => "и",
            _ => "",
        };
        return !includeCurrent && word[stem.Length..].SequenceEqual(ending) ? null : string.Concat(stem, ending);
    }

    private static Gender NounGender(ReadOnlySpan<char> word) => word switch
    {
        "проект" or "файл" or "договор" or "ответ" or "вопрос" or "план" or "заказ" or "текст" or "компьютер"
            or "документ" or "результат" or "пример" or "отчёт" or "отчет" or "вариант" or "отзыв" or "сервис"
            => Gender.Masculine,
        "задача" or "книга" or "ошибка" or "работа" or "проверка" or "встреча" or "форма" or "версия" or "страница"
            or "инструкция" or "система" or "папка" or "кнопка" or "программа" or "команда" or "причина" or "картина"
            => Gender.Feminine,
        "письмо" or "решение" or "сообщение" or "задание" or "правило" or "предложение" or "приложение" or "упражнение"
            or "событие" or "окно" or "поле" or "действие" or "обновление" or "исправление" or "место" or "устройство"
            or "мнение" or "число" => Gender.Neuter,
        _ => Gender.Unknown,
    };

    private static bool HasNominalEvidence(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words,
        int i, Gender gender, ReadOnlySpan<char> left)
    {
        if (gender == Gender.Unknown)
            return false;
        if (gender == Gender.Feminine || left is "в" or "на" or "про" or "через" or "отправил" or "отправила"
            or "получил" or "получила" or "сохранил" or "сохранила" or "подготовил" or "подготовила"
            or "открыл" or "открыла" or "прочитал" or "прочитала" or "проверил" or "проверила")
            return true;

        // «Моя письмо отправила»: «моя» может обозначать человека, а «письмо» быть дополнением.
        var noun = words[i];
        if (noun.End < text.Length && text[noun.End] is '.' or '!' or '?')
            return true;
        if (i + 1 >= words.Length || !Adjacent(text, noun, words[i + 1]))
            return false;
        var next = words[i + 1].Read(lower);
        return gender == Gender.Neuter
            ? next is "пришло" or "появилось" or "пропало" or "открылось" or "сохранилось" or "загрузилось" or "запущено" or "готово"
            : next is "пришёл" or "пришел" or "появился" or "пропал" or "сохранился" or "загрузился" or "запущен" or "готов";
    }

    private static string? ChangeModifier(ReadOnlySpan<char> word, Gender gender)
    {
        if (gender == Gender.Unknown)
            return null;

        // «Это письмо», «это задача» и «это вопрос» могут быть самостоятельными высказываниями.
        var forms = word switch
        {
            "моя" or "моё" or "мое" => ("мой", "моя", "моё", ""),
            "твой" or "твоя" or "твоё" or "твое" => ("твой", "твоя", "твоё", ""),
            "свой" or "своя" or "своё" or "свое" => ("свой", "своя", "своё", ""),
            "наш" or "наша" or "наше" => ("наш", "наша", "наше", ""),
            "ваш" or "ваша" or "ваше" => ("ваш", "ваша", "ваше", ""),
            "этот" or "эта" => ("этот", "эта", "это", ""),
            "такой" or "такая" or "такое" => ("такой", "такая", "такое", ""),
            "какой" or "какая" or "какое" => ("какой", "какая", "какое", ""),
            "новый" or "новая" or "новое" => ("новый", "новая", "новое", ""),
            "старый" or "старая" or "старое" => ("старый", "старая", "старое", ""),
            "важный" or "важная" or "важное" => ("важный", "важная", "важное", ""),
            "хороший" or "хорошая" or "хорошее" => ("хороший", "хорошая", "хорошее", ""),
            "нужный" or "нужная" or "нужное" => ("нужный", "нужная", "нужное", ""),
            "готовый" or "готовая" or "готовое" => ("готовый", "готовая", "готовое", ""),
            "сложный" or "сложная" or "сложное" => ("сложный", "сложная", "сложное", ""),
            "простой" or "простая" or "простое" => ("простой", "простая", "простое", ""),
            "полезный" or "полезная" or "полезное" => ("полезный", "полезная", "полезное", ""),
            "краткий" or "краткая" or "краткое" => ("краткий", "краткая", "краткое", ""),
            "интересный" or "интересная" or "интересное" => ("интересный", "интересная", "интересное", ""),
            "первый" or "первая" or "первое" => ("первый", "первая", "первое", ""),
            _ => default,
        };
        if (gender == Gender.Neuter && word is "мое" or "твое" or "свое")
            return null;
        return ByGender(forms, gender);
    }

    private static string? ByGender((string? Masc, string? Fem, string? Neut, string? Plural) forms, Gender gender) =>
        gender switch
        {
            Gender.Masculine => forms.Masc,
            Gender.Feminine => forms.Fem,
            Gender.Neuter => forms.Neut,
            Gender.Plural => forms.Plural,
            _ => null,
        };

    private static string? ChangeNumber(ReadOnlySpan<char> number, ReadOnlySpan<char> noun)
    {
        var feminine = noun is "недели" or "минуты" or "секунды" or "страницы" or "задачи" or "книги" or "работы"
            or "встречи" or "ошибки" or "версии" or "девушки" or "девочки" or "подруги" or "сестры" or "сёстры";
        var other = noun is "года" or "дня" or "месяца" or "часа" or "человека" or "брата" or "друга" or "стола"
            or "плана" or "окна" or "письма" or "задания" or "решения" or "сообщения" or "места" or "работника" or "сотрудника";
        return number switch
        {
            "два" when feminine => "две",
            "две" when other => "два",
            "оба" when feminine => "обе",
            "обе" when other => "оба",
            "полтора" when feminine => "полторы",
            "полторы" when other => "полтора",
            "обоих" when noun is "сторон" or "девушек" or "подруг" or "сестёр" or "сестер" or "женщин" => "обеих",
            "обеих" when noun is "братьев" or "друзей" or "мужчин" or "окон" or "мест" => "обоих",
            "обоим" when noun is "сторонам" or "девушкам" or "подругам" or "сёстрам" or "сестрам" or "женщинам" => "обеим",
            "обеим" when noun is "братьям" or "друзьям" or "мужчинам" or "окнам" or "местам" => "обоим",
            "обоими" when noun is "сторонами" or "девушками" or "подругами" or "сёстрами" or "сестрами" => "обеими",
            "обеими" when noun is "братьями" or "друзьями" or "мужчинами" or "окнами" or "местами" => "обоими",
            _ => null,
        };
    }

    private static bool IsDativeGovernor(ReadOnlySpan<char> word) => word is "согласно" or "вопреки" or "благодаря";

    private static Edit FixGovernment(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i, bool direct)
    {
        var noun = words[i];
        var modifier = words[i - 1];
        var before = modifier.Read(lower);
        var explicitPlural = !direct && before is "эти" or "этих" or "этими" or "данные" or "данных" or "данными"
            or "указанные" or "указанных" or "указанными" or "действующие" or "действующих" or "действующими";
        var explicitSingular = !direct && before is "этого" or "этому" or "этот" or "данного" or "данному" or "данный"
            or "указанного" or "указанному" or "указанный" or "действующего" or "действующему" or "действующий";
        var (needed, gender) = Dative(noun.Read(lower), explicitPlural, explicitSingular);
        if (needed is null || explicitPlural && gender != Gender.Plural || explicitSingular && gender == Gender.Plural)
            return default;
        if (char.IsUpper(text[noun.Start]) && !char.IsUpper(text[modifier.End - 1]))
            return default;
        if (direct)
            return Replace(text, lower, noun, needed);

        var form = before switch
        {
            "этот" or "эта" or "это" or "этого" or "этому" or "этим" or "этом" or "этой" or "эту" or "этих" or "этими" or "эти"
                => ByGender(("этому", "этой", "этому", "этим"), gender),
            "данный" or "данная" or "данное" or "данного" or "данному" or "данным" or "данном" or "данной" or "данную"
                or "данные" or "данных" or "данными" => ByGender(("данному", "данной", "данному", "данным"), gender),
            "указанный" or "указанная" or "указанное" or "указанного" or "указанному" or "указанным" or "указанном"
                or "указанной" or "указанную" or "указанные" or "указанных" or "указанными"
                => ByGender(("указанному", "указанной", "указанному", "указанным"), gender),
            "действующий" or "действующая" or "действующее" or "действующего" or "действующему" or "действующим" or "действующем"
                or "действующей" or "действующую" or "действующие" or "действующих" or "действующими"
                => ByGender(("действующему", "действующей", "действующему", "действующим"), gender),
            _ => null,
        };
        if (form is null || form.AsSpan().SequenceEqual(before))
            return form is null ? default : Replace(text, lower, noun, needed);
        if (noun.Read(lower).SequenceEqual(needed))
            return Replace(text, lower, modifier, form);

        var leftCase = MatchCase(modifier.Read(text), form);
        var rightCase = MatchCase(noun.Read(text), needed);
        return new Edit(modifier.Start, noun.End, leftCase is not null && rightCase is not null ? leftCase + " " + rightCase : null);
    }

    private static (string? Form, Gender Gender) Dative(ReadOnlySpan<char> word, bool plural, bool singular) => word switch
    {
        "договора" when plural => ("договорам", Gender.Plural),
        "решения" when plural => ("решениям", Gender.Plural),
        "правила" when plural => ("правилам", Gender.Plural),
        "договора" or "договор" or "договором" or "договоре" or "договору" => ("договору", Gender.Masculine),
        "приказ" or "приказа" or "приказом" or "приказе" or "приказу" => ("приказу", Gender.Masculine),
        "план" or "плана" or "планом" or "плане" or "плану" => ("плану", Gender.Masculine),
        "прогноз" or "прогноза" or "прогнозом" or "прогнозе" or "прогнозу" => ("прогнозу", Gender.Masculine),
        "расписание" or "расписанием" or "расписании" or "расписанию" => ("расписанию", Gender.Neuter),
        "решение" or "решением" or "решении" or "решению" => ("решению", Gender.Neuter),
        "решения" when singular => ("решению", Gender.Neuter),
        "правило" or "правилом" or "правиле" or "правилу" => ("правилу", Gender.Neuter),
        "правила" when singular => ("правилу", Gender.Neuter),
        "инструкцию" or "инструкция" or "инструкцией" or "инструкции" => ("инструкции", Gender.Feminine),
        "просьбу" or "просьба" or "просьбой" or "просьбе" => ("просьбе", Gender.Feminine),
        "поддержку" or "поддержка" or "поддержкой" or "поддержке" => ("поддержке", Gender.Feminine),
        "помощь" or "помощью" or "помощи" => ("помощи", Gender.Feminine),
        "договоры" or "договоров" or "договорами" or "договорах" or "договорам" => ("договорам", Gender.Plural),
        "правил" or "правилами" or "правилах" or "правилам" => ("правилам", Gender.Plural),
        "решений" or "решениями" or "решениях" or "решениям" => ("решениям", Gender.Plural),
        "ожиданий" or "ожиданиями" or "ожиданиях" or "ожиданиям" => ("ожиданиям", Gender.Plural),
        _ => default,
    };

    private static bool IsDuration(ReadOnlySpan<char> word) => word is "минуты" or "часа" or "дня" or "недели" or "месяца"
        or "года" or "суток" or "минут" or "часов" or "дней" or "недель" or "месяцев" or "лет" or "секунды" or "секунд";

    private static bool IsAmount(ReadOnlySpan<char> word) => word is "одной" or "одного" or "двух" or "трёх" or "трех"
        or "четырёх" or "четырех" or "пяти" or "нескольких" or "пары" or "полутора";

    private static bool IsTimeContext(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        if (i > 1 && Adjacent(text, words[i - 2], words[i - 1]) || i + 1 >= words.Length)
            return false;
        var noun = words[i].Read(lower);
        if (!Adjacent(text, words[i], words[i + 1]) && text[words[i].End] != ',')
            return false;
        var next = words[i + 1].Read(lower);
        if (noun is "приезду" or "прилёту" or "прилету" or "прибытию" or "возвращению" && next is "домой" or "обратно" or "сюда" or "туда")
            return true;
        if (IsAfterwardVerb(next))
            return true;
        // «Меры по завершению проекта» описывает назначение мер. Нужна опора на следующее действие.
        return i + 2 < words.Length && next is "встречи" or "урока" or "занятий" or "работы" or "собрания" or "курса"
            or "обучения" or "заседания" or "конференции" or "проверки" or "срока" &&
            (Adjacent(text, words[i + 1], words[i + 2]) || text[words[i + 1].End] == ',') && IsAfterwardVerb(words[i + 2].Read(lower));
    }

    private static bool IsAfterwardVerb(ReadOnlySpan<char> word) => word is "позвони" or "позвоните" or "позвоню" or "позвоним"
        or "сообщу" or "сообщи" or "сообщите" or "напиши" or "напишите" or "напишу" or "пришли" or "пришлите" or "встретимся";

    private static bool HasInMindContext(string text, ReadOnlySpan<char> lower, ReadOnlySpan<Word> words, int i)
    {
        var word = words[i];
        if (word.End < text.Length && text[word.End] is '.' or '!' or '?')
            return true;
        if (i + 1 == words.Length)
            return false;

        var next = words[i + 1];
        var value = next.Read(lower);
        if (Adjacent(text, word, next))
            return value is "что" or "это" or "следующее" or "другое" || value is "его" or "её" or "ее" or "их" &&
                next.End < text.Length && text[next.End] is '.' or '!' or '?';
        return value is "что" && text.AsSpan(word.End, next.Start - word.End).SequenceEqual(", ");
    }

    private static bool IsPayVerb(ReadOnlySpan<char> word) => word is "оплатить" or "оплатил" or "оплатила" or "оплатили"
        or "оплати" or "оплатите" or "оплачу" or "оплатим" or "оплатят" or "оплачивать";

    private static bool IsPaymentLead(ReadOnlySpan<char> word) => GetPerson(word) != Person.None || word is
        "уже" or "не" or "сразу" or "вчера" or "завтра" or "хочу" or "хочет" or "бы" or "можно" or "надо" or "нужно";

    private static bool IsPaidService(ReadOnlySpan<char> word) => word is "проезд" or "доставку" or "товар" or "покупку"
        or "услугу" or "услуги" or "штраф" or "подписку" or "билет" or "билеты" or "ремонт" or "поездку" or "обучение" or "парковку";

    private static Edit Replace(string text, ReadOnlySpan<char> lower, Word word, string? replacement)
    {
        if (replacement is null || word.Read(lower).SequenceEqual(replacement))
            return default;
        return new Edit(word.Start, word.End, MatchCase(word.Read(text), replacement));
    }

    private static string? MatchCase(ReadOnlySpan<char> original, string replacement)
    {
        var upper = 0;
        foreach (var ch in original)
            upper += char.IsUpper(ch) ? 1 : 0;
        if (upper == 0)
            return replacement;
        if (upper == original.Length)
            return replacement.ToUpperInvariant();
        return upper == 1 && char.IsUpper(original[0])
            ? string.Concat(char.ToUpperInvariant(replacement[0]).ToString(), replacement.AsSpan(1))
            : null;
    }
}
