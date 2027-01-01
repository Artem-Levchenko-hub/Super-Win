namespace PravVyd.Infrastructure;

/// <summary>Новый фрагмент фразы может объяснить, где окончилась предыдущая мысль.
/// На входе только контекст одного поля и готовые оценки фоновой модели.</summary>
internal static partial class RussianSentences
{
    private static bool Subject(string word) => word is "я" or "ты" or "он" or "она" or "мы" or "вы" or "они";

    private static bool Command(string word) => word is "проверь" or "проверьте" or "напиши" or "напишите"
        or "сделай" or "сделайте" or "посмотри" or "посмотрите" or "уточни" or "уточните" or "подскажи"
        or "покажи" or "объясни" or "скажи" or "найди" or "расскажи" or "отправь" or "отправьте" or "пришли"
        or "сохрани" or "выбери" or "открой" or "закрой" or "нажми" or "добавь" or "убери" or "запусти"
        or "попробуй" or "зайди" or "позвони" or "сравни" or "подожди" or "сбрось" or "пришлите"
        or "подскажите" or "помоги" or "помогите" or "объясните" or "скажите" or "покажите" or "расскажите";

    private static bool Ready(string word) => word is "готово" or "готов" or "готова" or "готовы" or "хорошо"
        or "отлично" or "нормально" or "понятно" or "ясно" or "получится" or "получилось" or "вышло" or "удалось"
        or "получается" or "работает" or "работают" or "заработало" or "открывается" or "запускается" or "отвечает"
        or "закончил" or "закончила" or "закончили" or "завершено" or "исправлено" or "добавлено" or "договорились"
        or "исправил" or "сделал" or "сделали" or "сделала" or "отправил" or "отправила" or "отправили"
        or "проверил" or "проверили" or "проверила" or "скачал" or "пришёл" or "пришел" or "приехал" or "приехала"
        or "дома" or "успели" or "успеем" or "понял" or "поняла" or "поняли" or "разобрался" or "разобралась"
        or "ставится" or "грузится" or "загружается" or "включается" or "установилось" or "улучшилось";

    private static bool Infinitive(string word) => word.Length > 4 && (word.EndsWith("ть", StringComparison.Ordinal)
        || word.EndsWith("ться", StringComparison.Ordinal) || word.EndsWith("сти", StringComparison.Ordinal));

    private static bool Action(string word) => word is "купить" or "заказать" or "забронировать" or "оплатить"
        or "записаться" or "заплатить" or "продать" or "получить" or "оформить" or "открыть" or "выбрать"
        or "посмотреть" or "проверить" or "загрузить" or "скачать" or "заполнить" or "отправить" or "добавить"
        or "изменить" or "удалить" or "создать" or "указать" or "опубликовать" or "сохранить" or "настроить"
        or "перевести" or "пополнить" or "найти" or "вызвать" or "построить" or "зарегистрироваться";

    private static bool Protected(string first) => first is "если" or "когда" or "поскольку" or "пока" or "чтобы"
        or "хотя" or "почему" or "зачем" or "кто" or "который" or "фраза" or "слово" or "надпись" or "строка"
        or "вопрос" or "название" or "команда" or "пример" or "кнопка" or "файл" or "текст" or "напечатай"
        or "переведи" or "произнеси" or "назови" or "исправь" or "цитата" or "повтори";

    // В этой позиции недостаточно суффикса «ть» — «как часть» является оборотом.
    private static bool KnownAction(string word) => Action(word) || word is "сделать" or "решить" or "попробовать"
        or "продолжить" or "обсудить" or "начать" or "закончить" or "улучшить" or "ускорить" or "упростить"
        or "исправить" or "написать" or "писать" or "помочь" or "пойти" or "сказать" or "поступить" or "быть";

    private static bool Intent(ReadOnlySpan<string> words) => words is
        ["я", "хочу", ..] or ["мы", "хотим", ..] or ["я", "буду", "ждать", ..] or ["мы", "будем", "ждать", ..];

    private static bool Question(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        // «Ты не знаешь, когда он приедет?» и «Не знаю, когда он приедет»
        // требуют разных знаков. Опираемся на начало всей реплики.
        // Справа нужна самостоятельная реплика, иначе «обсудить что
        // будем делать» может оказаться частью того же вопроса.
        if (Intent(right) || right is ["мне" or "нам", "кажется", ..])
        {
            if (left is ["ты", "не", "знаешь", "когда", _, _] or ["вы", "не", "знаете", "когда", _, _])
                return left is [.., "он" or "она", "приедет" or "придёт" or "придет" or "вернётся" or "вернется"]
                    or [.., "они", "приедут" or "придут" or "вернутся"];
            if (left is ["как", "ты", "думаешь", "стоит", "ли", ..] or
                ["как", "вы", "думаете", "стоит", "ли", ..])
                return KnownAction(left[^1]);
        }
        if (left is ["привет", "как", "дела"] or ["как", "дела"] or ["как", "ты"] or ["как", "вы"]
            or ["ты" or "вы", "где" or "как"] or ["где", "ты" or "вы"]) return true;
        if (left[0] == "как" && left[1] is "думаешь" or "думаете" or "считаешь" or "считаете")
            return left.Length >= 4 && Ready(left[^1]);
        if (left[0] is "привет" or "здравствуйте" or "здравствуй") left = left[1..];
        return left is ["как", "у", "тебя" or "вас", "дела"] or ["как", "дела", "у", "тебя" or "вас"]
            or ["как", "настроение" or "жизнь" or "дела"] or ["ты" or "вы", "на", "месте" or "работе" or "связи"]
            or ["ты" or "вы", "уже" or "сейчас" or "ещё" or "еще", "дома" or "здесь" or "там" or "готов" or "готова" or "готовы"]
            or ["ты" or "вы", "дома" or "здесь" or "там" or "готов" or "готова" or "готовы"];
    }

    private static bool Greeting(ReadOnlySpan<string> left) =>
        left is ["добрый", "день" or "вечер"] or ["доброе", "утро"];

    private static bool Reunion(ReadOnlySpan<string> part) => part is
        ["давно", "тебя" or "вас", "не", "видел" or "видела" or "видели" or "слышал" or "слышала" or "слышали"]
        or ["мы", "давно", "не", "виделись" or "общались" or "встречались" or "созванивались"]
        or ["давно", "не", "виделись" or "общались" or "встречались" or "созванивались"];

    // Не закрепляем запятую на полуслове. «Мы давно не виделись» —
    // ответ, а «мы давно хотели узнать» может продолжить исходную мысль.
    internal static bool AwaitingReply(ReadOnlySpan<string> left, ReadOnlySpan<string> right) =>
        (right is ["мы", "давно"] or ["мы", "давно", "не"]) && Question(left, right);

    // «Напиши мне, как только будешь дома». Ждём сказуемого, иначе
    // «как только ты умеешь» может указывать на способ действия.
    private static int ContactClause(ReadOnlySpan<string> words)
    {
        if (words.Length < 4 || words[0] is not ("напиши" or "напишите" or "позвони" or "позвоните"
            or "сообщи" or "сообщите" or "скажи" or "скажите")) return -1;
        int start = words[1] is "мне" or "нам" or "ему" or "ей" or "им" ? 2 : 1;
        if (words[start..] is not ["как", "только", ..]) return -1;
        words = words[(start + 2)..];
        if (words is ["ты" or "вы", ..]) words = words[1..];
        return words is ["сможешь" or "сможете" or "приедешь" or "приедете" or "придёшь" or "придешь" or "придёте" or "придете"
            or "закончишь" or "закончите" or "освободишься" or "освободитесь" or "вернёшься" or "вернешься"
            or "вернётесь" or "вернетесь" or "проснёшься" or "проснешься"]
            or ["будешь" or "будете", "дома" or "здесь" or "рядом" or "свободен" or "свободна" or "свободны"]
            or ["будешь" or "будете", "на", "месте" or "связи" or "работе"] ? start - 1 : -1;
    }

    private static bool Thanks(ReadOnlySpan<string> left) => left is ["спасибо", "большое" or "огромное"]
        or ["большое" or "огромное", "спасибо"] or ["спасибо", "за", "помощь" or "ответ" or "совет" or "работу"]
        or ["спасибо", "тебе" or "вам", "за", "помощь" or "ответ" or "совет" or "работу"];

    private static bool Complete(ReadOnlySpan<string> left, bool question)
    {
        if (question || Greeting(left) || Thanks(left)) return true;
        if (Reunion(left) || left is ["мне" or "нам", "кажется", "что", "так", "будет", "лучше"]
            or ["так", "будет", "лучше"]) return true;
        string a = left[0], last = left[^1], prev = left[^2];
        if (a == "пока" && left is ["пока", "всё" or "все", "хорошо" or "нормально" or "отлично"]) return true;
        if (Protected(a) || a == "как" && left[1] is "только" or "будто" || a == "раз" && left.Length > 2) return false;
        if (left is ["ошибок" or "вопросов" or "проблем", "нет"] or
            ["у", "меня" or "нас", "есть", "идея" or "вопрос" or "предложение"] or
            ["я" or "мы", .., "на", "месте" or "работе" or "связи"] or
            [.., "в", "чём" or "чем", "проблема" or "ошибка" or "причина"] or
            [.., "можно", "сделать", "проще" or "быстрее" or "лучше"] or
            [.., "но", "не", "всегда"]) return true;
        if ((prev, last) is ("так", "далее") or ("так", "знаете") or ("так", "знаешь") or ("всё", "знаете")) return true;
        if (last is "проект" or "работу" or "дело" or "файл" or "задачу" or "тесты" or "программу" or "кнопку"
            or "сообщение" or "заказ" or "изменения" or "письмо" or "отчёт" or "отчет" or "сайт" or "приложение")
            return Ready(prev) || Command(prev) || prev is "запустил" or "открыл" or "открыли" or "сохранил" or "создал";
        if (last is "придёшь" or "придешь" or "приедешь" or "вернёшься" or "вернешься")
            return a is "скажи" or "напиши" or "сообщи";
        if (!Ready(last)) return false;
        if (prev is "когда" or "если" or "где" or "как" or "что" && left.Length <= 3) return false;
        return Subject(a) || Command(a) || a is "сегодня" or "вчера" or "теперь" or "сейчас" or "сначала"
            or "всё" or "все" or "это" or "уже" or "у" or "смотри" or "наконец" or "вроде" or "тут" or "здесь" or "ну"
            || prev is "всё" or "все" or "это" or "уже";
    }

    private static bool NewThought(ReadOnlySpan<string> left, ReadOnlySpan<string> right, bool question, bool strong)
    {
        string first = right[0], next = right.Length > 1 ? right[1] : "";
        if (question && (Reunion(right) || right is
            ["я", "тебя" or "вас", "жду" or "ищу" or "вижу", ..] or
            ["мы", "тебя" or "вас", "ждём" or "ждем" or "ищем" or "видим", ..] or
            ["мне" or "нам", "кажется", ..])) return true;
        if (Greeting(left)) return Command(first) && next.Length > 0 || first == "я" && next is "хочу" or "хотел" or "хотела";
        if (first is "можешь" or "можете" or "сможешь" or "сможете")
            return Infinitive(next) && (left[^1] is "готово" or "получилось" or "работает" || Thanks(left));
        if (first is "всё" or "все" && next is "работает" or "готово" or "открывается" or "запускается")
            return left[^2] is "проверил" or "проверила" or "проверили" or "открыл" or "открыли" or "запустил";
        if (first == "как" && next == "будто" && left is [.., "но", "не", "всегда"])
            return right is [_, _, "можно" or "нужно" or "стоит", ..];
        if (first is "помоги" or "помогите" && next == "пожалуйста")
            return left[^1] is "проблема" or "ошибка" or "причина" || Ready(left[^1]);
        if (first is "давай" or "давайте")
        {
            if (right is [_, "сначала" or "лучше" or "сегодня" or "завтра", _, ..]) next = right[2];
            return next != "" && (Infinitive(next) || next.EndsWith("ем", StringComparison.Ordinal) ||
                next.EndsWith("им", StringComparison.Ordinal) || next is "я" or "мы" or "ещё" or "еще" or "попробуем" or "так"
                or "встретимся" or "созвонимся" or "увидимся" or "прогуляемся" or "договоримся");
        }
        if (first == "спасибо") return next is "большое" or "огромное" or "тебе" or "вам" or "за" || strong;
        if (first is "теперь" or "дальше" or "затем" or "потом")
            return left[^1] is not ("готов" or "готова" or "готовы") &&
                (next is "можно" or "нужно" or "надо" or "давай" or "давайте" or "твоя" or "ваша" or "осталось"
                    or "всё" or "все" or "хочу" or "попробуем" or "проверим" or "предлагаю" or "пора"
                    || Command(next) || strong && Subject(next));
        if (first is "кстати" or "посмотрим") return Subject(next) || next is "что" or "как" || strong;
        if (first == "по" && next == "идее") return left[^1] == "далее" || strong && right.Length >= 3 && Subject(right[2]);
        if (first == "так" && next == "вот") return left[^1] is "знаешь" or "знаете" or "далее" || strong;
        if (first == "ошибок" && next == "нет") return left[^1] is "проверил" or "проверили" or "проверила" or "запустил";
        if (first == "если" && next == "да") return question || Command(left[0]) || strong;
        if (first == "если" && next is "найдёшь" or "найдешь" or "увидишь" or "заметишь" or "найдёте" or "найдете")
            return Command(left[0]) && left[^1] is "работает" or "получается" or "запускается";
        if (first == "может" && next == "быть") return right.Length > 2 && Subject(right[2]) && (strong || left[^2] == "не");
        if (first is "что" or "как" or "где" or "почему" or "когда")
            return next is "будем" or "делаем" or "делаешь" or "делаете" or "думаешь" or "думаете" or "дальше"
                && (question || left[^1] is "дома" or "готово");
        if (Subject(first))
        {
            if (first is "ты" or "вы" && next is "можешь" or "можете" or "сможешь" or "сможете" or "где")
                return left[^1] is "вопрос" or "дома" or "месте" or "связи" || question;
            if (right is ["я" or "мы", "не", "знаю" or "знаем" or "понимаю" or "понимаем", ..])
                return left[^2] == "не" && Ready(left[^1]);
            if (next == "" || !question && !strong && left[^1] is not ("придёшь" or "придешь" or "приедешь" or "вернёшься" or "вернешься"))
                return false;
            return next is "уже" or "сейчас" or "скоро" or "тоже" or "думаю" or "думаем" or "хотел" or "хотела"
                or "буду" or "будем" or "сегодня" or "завтра" or "хочу" or "хотим" || RussianGrammar.IsPredicate(first, next);
        }
        return strong && Command(first) && next.Length > 0;
    }

    // На одном следующем слове нейросеть легко путает конец реплики с паузой.
    // Дождёмся как минимум двух слов справа, исключим открытые обороты и
    // присоединённые члены предложения. Это работает и с незнакомыми глаголами.
    private static bool Predicted(ReadOnlySpan<string> left, ReadOnlySpan<string> right,
        MarkScores score, float capital, int seen, bool upper, bool pause)
    {
        if (seen < 2 || left.Length < 2) return false;
        float chance = score.Period + score.Question + score.Exclamation;
        if (chance <= Math.Max(score.Plain, score.Comma) || chance <= Math.Max(score.Dash, score.Colon)) return false;
        string a = left[0], last = left[^1], start = right[0], next = right[1];
        if (Protected(a) && a is not ("почему" or "зачем" or "кто") ||
            a == "как" && left[1] is "только" or "будто" ||
            last is "и" or "а" or "но" or "или" or "либо" or "что" or "чтобы" or "не" or "в" or "с" or "на"
                or "о" or "от" or "до" or "для" or "к" or "без" or "из" or "за" or "по" or "из-за" or "при"
                or "это" or "вот" or "как" or "если" or "когда" or "мне" or "нас" or "меня" or "нужно"
                or "надо" or "хочу" or "хотел" or "можно" or "готов" or "готовы" or "готова"
                or "сказал" or "говорит" or "думаю" or "называется" or "названием" or "слово" or "фразу"
                or "текст" or "раздел" or "название" or "пример" or "книгу" or "фильм" or "команду" or "кнопку"
                or "вопрос" or "так" or "даже" or "именно" or "всё" or "все" ||
            Subject(last) || Command(last)) return false;
        if (start is "и" or "а" or "но" or "или" or "либо" or "чтобы" or "как" or "что" or "когда" or "если"
            or "поэтому" or "который" or "которая" or "которые" or "потому" or "хотя" or "так" or "же" or "то"
            or "в" or "на" or "к" or "о" or "по" or "с" or "из" or "для" or "за" or "от" or "до" or "при" or "без"
            or "со" or "из-за" or "не" or "бы" or "ли" or "чем" or "чтоб" or "где" or "кто" or "сколько" or "почему"
            or "зачем" or "куда" or "которых" or "которую" or "пока" or "причём" or "причем" ||
            next is "бы" or "же" or "либо" or "или") return false;
        bool action = Command(start) || start is "давай" or "давайте" or "кстати" or "смотри" or "надо" or "нужно"
            or "хочу" or "затем" or "попробуем" or "спасибо" or "можно" or "собери" or "поможешь" or "можешь"
            or "можете" or "хотел" or "изучи" or "попробуйте" or "пожалуйста" or "проанализируй" or "продумай"
            or "узнай" or "предложи" or "рассмотри" or "поищи" or "посчитай" or "поясни" or "добавьте";
        bool subject = Subject(start) || start is "мне" or "нам" or "это" or "теперь" or "сейчас" or "просто"
            or "здесь" or "там" or "вот" or "дальше" or "тогда" or "сегодня" or "завтра" or "попробую" ||
            start == "у" && next is "меня" or "нас" or "них" or "тебя" or "вас";
        if (upper && !subject && !action) return false;
        // В непрерывном наборе модель нередко предлагает точку вместо запятой.
        // Скромного перевеса достаточно только после паузы или введённой
        // заглавной. Одна пауза никогда не является поводом изменить текст.
        if (!upper && !pause && chance < .57f && !(chance >= .42f && score.Comma < .14f && capital >= .50f))
            return false;
        // Модель независимо оценивает конец слева и регистр слова справа.
        // Имя собственное без надёжного конца фразы не повод ставить точку.
        if (capital >= .39f && chance >= .26f && score.Comma < .32f && (action || subject)) return true;
        if (score.Comma > .24f) return false;
        if (action && chance >= .4f || subject && chance >= .45f) return true;
        return seen >= 3 && (chance >= .64f || chance >= .39f && capital >= .53f) && last.Length >= 3 && start.Length >= 3 &&
            !Infinitive(start) && !Infinitive(last);
    }

    internal static string? Boundary(string text, ReadOnlySpan<MarkScores> scores, bool clipped, bool capitalize,
        int pauseAt = -1, ReadOnlySpan<MarkScores> detail = default,
        LearnedWords? preferences = null, int automaticComma = -1)
    {
        if (text.Length is < 7 or > 266 || clipped && detail.IsEmpty && scores.IsEmpty) return null;
        var words = text.ToLowerInvariant().Split(' ');
        if (words.Length is < 3 or > 32) return null;
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = words[i].TrimEnd(',', ':', '.', '?', '!');
            if (words[i].Length == 0) return null;
        }
        int at = text.Length;
        for (int count = 1; count <= SentenceProfile.LookAhead && words.Length - count >= 2; count++)
        {
            at = text.LastIndexOf(' ', at - 1);
            if (at < 1 || text.Length - at > WritingEdit.MaxLiveSuffix) return null;
            // Любой введённый человеком знак остаётся на месте. Единственное
            // исключение — наша подтверждённая запятая, если уже есть продолжение.
            bool revising = at - 1 == automaticComma && text[at - 1] == ',' && count >= 2;
            if (!revising && !char.IsLetter(text[at - 1]) || !char.IsLetter(text[at + 1])) continue;
            int k = words.Length - count;
            var left = words.AsSpan(0, k);
            var right = words.AsSpan(k);
            if (AwaitingReply(left, right) || QuotedContent(left) || NounPhrase(left, right) ||
                PendingQuestion(left, right) || !clipped && IntroductoryCondition(left, right)) continue;
            bool upper = char.IsUpper(text[at + 1]);
            if (upper && left[^1] is "файл" or "папку" or "книгу" or "фильм" or "проект" or "кнопку"
                or "приложение" or "раздел" or "команду" or "статью" or "страницу" or "сайт") continue;
            char preferred = preferences?.PreferredMark(left[^2], left[^1], right[0]) ?? default;
            if (preferred == ' ' || preferred == ',' && revising) continue;
            if (preferred == ',')
            {
                if (right.Length == 1 && right[0] is "как" or "что" or "где" or "когда" or "кто" or "куда" ||
                    RussianPunctuation.IsIdiom(left[^2], left[^1], right[0], right.Length > 1 ? right[1] : "")) continue;
                return text.Insert(at, ",");
            }
            bool question = Question(left, right) || right is ["если", "да", ..] &&
                left is ["ты" or "вы", .., "закончил" or "закончила" or "закончили" or "проверил" or "проверили",
                    "работу" or "задачу" or "проект" or "файл" or "сайт" or "приложение"];
            // «Сказать спасибо» — цельное сочетание даже при уверенном прогнозе точки.
            if (right[0] == "спасибо" && !Ready(left[^1]) && !question) continue;
            int seen = words.Length - scores.Length is 0 or 1 ? scores.Length - k : 0;
            var score = seen > 0 ? scores[k - 1] : default;
            int depth = words.Length - detail.Length is 0 or 1 ? detail.Length - k : 0;
            var extra = depth > 0 ? detail[k - 1] : default;
            var probability = score.Period + score.Question + score.Exclamation;
            bool strong = probability >= .57f && score.Comma < .22f && probability > score.Plain;
            // После «скажи» и «сообщи» дальше может идти содержание
            // вопроса, поэтому здесь не завершаем просьбу автоматически.
            bool followUp = right[0] is "я" or "мы" && ContactClause(left) >= 0;
            if (followUp && (!Intent(right) || left[0] is "скажи" or "скажите" or "сообщи" or "сообщите")) continue;
            // После «давай проверим» местоимение часто вводит предмет проверки.
            // Явный ответ узнаём по паузе, ручной заглавной и согласованному глаголу.
            bool explicitReply = upper && at == pauseAt && left is ["давай" or "давайте", "проверим"] &&
                right is ["я" or "мы", "сейчас" or "уже", _, ..] && RussianGrammar.IsPredicate(right[0], right[2]) &&
                !right.Contains("или") && !right.Contains("ли");
            bool established = !clipped && (followUp || explicitReply ||
                Complete(left, question) && NewThought(left, right, question, strong));
            if (!established && !clipped && (score.Boundary == 0 || upper || at == pauseAt) && !Linked(left, right))
                established = Predicted(left, right, score, seen > 0 ? scores[k].InitialCapital : 0, seen, upper, at == pauseAt);
            // Если один из разборов отстаёт, он не получает подтверждение
            // за счёт более нового. При обрезке начала нужны три слова справа.
            bool personal = preferred is '.' or '?' or '!';
            bool independent = !clipped && IndependentTransition(left, right, score, extra, seen, depth);
            if (!personal && !established && !upper && at != pauseAt)
            {
                bool unambiguous = independent && (StartsRequest(right[0]) || DirectQuestion(left) || Reply(left, right));
                if (!independent && WaitForClause(score, extra, seen, depth) ||
                    !unambiguous && UncertainBreak(right[0], score, extra, seen, depth))
                {
                    // Слабая оценка модели не отменяет однозначную связку
                    // «я уже рядом» + «можешь выходить».
                    if (!Transition(left, right, default, default, 0, 0, 0, clipped, false)) continue;
                    established = true;
                }
            }
            bool contextual = independent ||
                ContextualTransition(left, right, score, extra, seen, depth, clipped, at == pauseAt, revising);
            if (revising && !personal && !contextual) continue;
            established |= personal || contextual;
            var latest = score;
            var detailed = extra;
            int needed = clipped ? 3 : 2;
            if (seen < needed) score = default;
            if (depth < needed) extra = default;
            if (!established && !Transition(left, right, score, extra, Math.Max(seen, depth),
                seen >= needed ? scores[k].InitialCapital : 0, depth >= needed ? detail[k].InitialCapital : 0,
                clipped, at == pauseAt)) continue;
            string previous = text[..(revising ? at - 1 : at)];
            char mark = !clipped && question ? '?' : !clipped && (Greeting(left) || Thanks(left)) ? '!' :
                EndOfThought(previous, left, score, extra, clipped);
            if (personal) mark = preferred;
            else if (!question && !clipped && !RussianPunctuation.Declarative(previous, left))
                mark = ContextualMark(left, latest, detailed, mark);
            char initial = text[at + 1];
            if (capitalize) initial = char.ToUpperInvariant(initial);
            return string.Concat(text.AsSpan(0, revising ? at - 1 : at), $"{mark} {initial}", text.AsSpan(at + 2));
        }
        return null;
    }

    // «Проверь, как работает сайт, и расскажи». Второй глагол должен
    // продолжать исходную просьбу, а не перечисление внутри неё.
    private static int ReturnToRequest(string[] w, string[] raw)
    {
        if (w.Length < 5) return -1;
        // «Проверил, как он работает и подсказал ли он...» — два вопроса.
        // После глагола прошедшего времени ждём подтверждения новой просьбы.
        bool past = w[^1] is "что" or "как" or "где" or "почему" or "мне" or "нам" &&
            w[^2] is "подсказал" or "подсказала" or "рассказал" or "рассказала" or "объяснил"
            or "объяснила" or "показал" or "показала" or "предложил" or "предложила";
        bool request = Command(w[^1]) && w[^1] != "пришли" ||
            w[^1] is "опиши" or "опишите" or "сформулируй" or "предложи" or "протестируй" or "протестируйте";
        if (!request && !past) return -1;
        int link = w.Length - (past ? 3 : 2);
        if (w[link] is "потом" or "снова" or "опять" or "затем" or "заодно") link--;
        else if (w[link] == "раз" && w[link - 1] is "ещё" or "еще") link -= 2;
        if (link < 3 || raw[link] != "и" || raw[link - 1].Length != w[link - 1].Length) return -1;
        int i = link - 1;
        while (i >= 0 && i >= link - 13 && raw[i].Length == w[i].Length) i--;
        if (i < 0 || !raw[i].EndsWith(',')) return -1;
        var clause = w.AsSpan(i + 1, link - i - 1);
        if (request && clause is ["чтобы", "он" or "она" or "они" or "всё" or "программа" or "это", _, ..]
            && (Command(w[0]) || w[0] is "давай" or "давайте" ||
                w[0] == "а" && (Command(w[1]) || w[1] is "давай" or "давайте")))
            return link - 1;
        if (request && w[i] is not ("проверь" or "проверьте" or "посмотри" or "посмотрите" or "выясни"
            or "выясните" or "узнай" or "узнайте" or "изучи" or "изучите")) return -1;
        if (past && (i < 2 || w[i - 2] != "чтобы" || w[i - 1] != "ты" || w[i].EndsWith('а') != w[^2].EndsWith('а') ||
            w[i] is not ("проверил" or "проверила" or "посмотрел" or "посмотрела" or "выяснил" or "выяснила")))
            return -1;
        return clause is
            ["как", "это" or "он" or "она" or "всё" or "сайт" or "программа" or "приложение",
                "работает" or "выглядит" or "устроено" or "справляется" or "запускается"] or
            ["как", "работает" or "выглядит" or "запускается", "сайт" or "программа" or "приложение" or "система"] or
            ["насколько", "хорошо" or "быстро" or "точно", "он" or "она" or "это" or "программа",
                "работает" or "справляется" or "отвечает"] ? link - 1 : -1;
    }

    // В «чтобы, если я ошибусь, ты помог» не ставим первую запятую
    // заранее. Вариант «если ... то ...» требует другого оформления.
    // Возвращаем по одной вставке за пробел в пределах доступного хвоста.
    private static (int Open, int Close, bool Adverb)? NestedClause(string[] w, string[] raw)
    {
        bool Unmarked(int from, int to)
        {
            for (int j = from; j < to; j++)
                if (raw[j].Length != w[j].Length) return false;
            return true;
        }
        for (int i = w.Length - 5; i >= 1 && i >= w.Length - 11; i--)
        {
            if (w[i] != "чтобы" || !raw[i - 1].EndsWith(',') || w[i + 1] is not ("когда" or "если") ||
                w[i + 2] != "я") continue;
            int end = i + 3;
            if (w[end] is "пишу" or "набираю" or "ввожу" or "напишу" or "открываю" or "открою")
            {
                end++;
                if (w[end] is "новое" or "длинное" or "следующее" or "первое") end++;
                if (end >= w.Length || w[end] is not ("текст" or "слово" or "сообщение" or "предложение"
                    or "файл" or "приложение" or "окно" or "сайт")) continue;
            }
            else if (w[end] is not ("ошибусь" or "закончу" or "вернусь" or "приду" or "печатаю"))
                continue;
            int resume = end + 1;
            if (resume >= w.Length) continue;
            bool adverb = w.AsSpan(resume) is ["сразу", "было" or "можно" or "появлялась" or "открывалось", ..];
            if (adverb)
            {
                // «Если я открою файл сразу» и «сразу появлялась подсказка»
                // допускают разные границы. Поставленный автором знак важнее.
                if (raw[resume].EndsWith(',')) end = resume;
                else if (raw[resume] != "сразу") continue;
            }
            else if (!Subject(w[resume]) && w[resume] is not ("программа" or "система" or "пользователь")) continue;
            // «Если я напишу, сообщение ты не отправляй»: запятая
            // автора уже закрыла условие, даже если дальше есть существительное.
            if (Unmarked(i + 1, end) && (raw[i].Length == w[i].Length || raw[i].EndsWith(',')) &&
                (raw[end].Length == w[end].Length || raw[end].EndsWith(','))) return (i, end, adverb);
        }
        return null;
    }

    internal static string? Connect(string text, bool clipped, int pauseAt = -1)
    {
        if (text.Length is < 6 or > 266) return null;
        var raw = text.Split(' ');
        if (raw.Length is < 2 or > 32) return null;
        var w = Array.ConvertAll(raw, s => s.TrimEnd(',', ':', '.', '?', '!').ToLowerInvariant());
        int n = w.Length;
        int At(int i)
        {
            int start = text.Length - raw[i].Length;
            for (int k = i + 1; k < n; k++) start -= raw[k].Length + 1;
            return start;
        }
        bool Plain(int i) => raw[i].Length == w[i].Length;
        int End(int i) => At(i) + raw[i].Length;
        string After(int i, string mark = ",") => text.Insert(End(i), mark);

        if (!clipped && ContactClause(w) is >= 0 and var contact && Plain(contact))
            return After(contact);
        if (!clipped && NestedClause(w, raw) is { } nested)
        {
            // «Открою сразу, было видно» и «открою, сразу было видно».
            // Без подсказки разрешена только общая для обоих чтений
            // запятая перед «когда». Паузу учитываем до первой правки.
            bool ambiguous = nested.Adverb && Plain(nested.Close);
            if (ambiguous && pauseAt == End(nested.Close)) return After(nested.Close);
            if (ambiguous && pauseAt == End(nested.Close + 1)) return After(nested.Close + 1);
            if (Plain(nested.Open) && text.Length - End(nested.Open) <= WritingEdit.MaxLiveSuffix &&
                (!ambiguous || w[nested.Open + 1] == "когда" &&
                    w.AsSpan(nested.Close + 1) is ["сразу", "было", "видно" or "понятно" or "ясно", ..]))
                return After(nested.Open);
            if (!ambiguous && Plain(nested.Close)) return After(nested.Close);
        }
        if (!clipped && ReturnToRequest(w, raw) is >= 0 and var request)
            return After(request);
        if (n >= 4 && Plain(n - 4) && w[^4] is "проверить" or "посмотреть" or "посмотри" or "проверь"
            or "узнать" or "выяснить" && w[^3] == "как" && w[^2] is "всё" or "это" &&
            w[^1] is "устроено" or "работает" or "выглядит" or "происходит")
            return After(n - 4);
        if (n >= 3 && Plain(n - 3) &&
            (w[^3] is "проверил" or "проверила" or "посмотрел" or "посмотрела" or "выяснил" or "выяснила" &&
                w[^2] == "насколько" && w[^1] is "хорошо" or "быстро" or "точно" ||
             w[^3] is "подсказал" or "подсказала" or "рассказал" or "рассказала" or "объяснил" or "объяснила" &&
                w[^2] == "что" && (Subject(w[^1]) || w[^1] is "можно" or "нужно" or "надо" or "будет")))
            return After(n - 3);
        if (n >= 5 && Plain(n - 4) && w[^3] == "даже" && w[^2] is "когда" or "если" &&
            (Ready(w[^4]) || w[^4] is "работал" or "работала" or "работало" or "работали" or "работать") &&
            (Subject(w[^1]) || w[^1] is "интернет" or "сеть" or "связь" or "программа" or "нет" or "всё"))
            return After(n - 4);
        if (n >= 4 && Plain(n - 4) && w[^3] == "чтобы" &&
            w[^4] is "печатаю" or "пишу" or "набираю" or "запускаю" or "закончу" or "закончишь" or "завершишь"
                or "ждать" or "проверить" or "исправить" or "текст" or "сообщение" or "файл" &&
            w.AsSpan(n - 2) is ["не", "приходилось" or "пришлось" or "нужно" or "ждать" or "тратить"] or
                ["я", "мог" or "могла" or "знал" or "знала" or "понимал" or "понимала"] or
                ["мне" or "нам", "не" or "было"])
            return After(n - 4);
        if (n >= 4 && Plain(n - 3) && w[^3] is "спросить" or "уточнить" or "узнать" &&
            w[^2] == "а" && w[^1] is "можно" or "можешь" or "можете" or "можем" or "что" or "как" or "когда" or "почему")
            return After(n - 3);
        if (n >= 3 && Plain(n - 3) && w[^3] is "подумаем" or "подумай" or "подумайте" or "обсудим" &&
            w[^2] == "как" && KnownAction(w[^1])) return After(n - 3);
        if (!clipped && w is ["я" or "мы", "сейчас" or "уже", "проверил" or "проверила" or "проверили", "всё", "работает" or "готово"]
            && Plain(2) && Plain(3))
            return After(n - 3, ":");
        if (!clipped && n >= 7 && w[^3] == "и" && w[^2] is "он" or "она" &&
            w[^1] is "говорит" or "сказал" or "сказала" or "рассказал" or "рассказала" or "пишет" &&
            RussianConversation.StudyStatement(w.AsSpan(0, n - 3)) && Enumerable.Range(0, n - 1).All(Plain))
        {
            string clause = After(n - 4);
            return w[^6] == "учиться" ? clause.Remove(At(n - 6) + w[^6].Length - 3, 1) : clause;
        }
        if (!clipped && n >= 3 && Plain(0) && w[0] is "привет" or "здравствуйте" or "здравствуй" &&
            w[1] is "я" or "мы" && w[2] is "хотел" or "хотела" or "хотим" or "хотели" or "хочу" or "уже" or "тут")
            return After(0);
        if (n >= 4 && w[^2] is "что" or "как" or "где" or "почему" or "когда" && Plain(n - 3) &&
            w[^3] is "понятно" or "непонятно" or "неясно" or "ясно" or "обсудим" or "посмотрим" &&
            (Subject(w[^1]) || w[^1] is "будем" or "будет" or "делать" or "надо" or "можно" or "нужно"))
            return After(n - 3);
        if (n >= 5 && w[^4] == "не" && w[^3] is "знаю" or "знаем" && Plain(n - 3) &&
            w[^2] == "есть" && w[^1] is "ощущение" or "подозрение" or "впечатление") return After(n - 3);
        if (n >= 5 && w[^3] is "пока" or "когда" && Subject(w[^2]) && Plain(n - 4) &&
            (w[^4] is "само" or "автоматически" or "ошибки" or "текст" or "знаки" or "запятые" or "предложения" &&
                (RussianGrammar.IsPredicate(w[^2], w[^1]) || w[^1] is "печатаю" or "пишу" or "печатаешь" or "пишешь")
             || w[^4] is "исправлялось" or "исправлялись" or "исправлял" or "сохранялся" or "сохранялось" &&
                w.AsSpan(n - 2) is ["я", "набираю" or "ввожу" or "пишу" or "печатаю"] or
                    ["ты", "набираешь" or "вводишь" or "пишешь" or "печатаешь"]))
            return After(n - 4);
        if (!clipped && n >= 4 && w[0] == "может" && w[1] == "быть" && Plain(1) &&
            Subject(w[2]) && w[3] is not ("и" or "или" or "либо" or "а"))
            return After(1);
        if (!clipped && w[0] == "если" && n >= 3 && w[1] == "да" && Plain(1) && (w[2] == "то" || Command(w[2])))
            return After(1);
        if (!clipped && w[0] == "если" && n >= 4 && w[1] is "найдёшь" or "найдешь" or "найдёте" or "найдете" or "заметишь" or "увидишь" &&
            w[2] is "ошибку" or "ошибки" or "проблему" or "проблемы" or "неточность" && Plain(2) && Command(w[3]))
            return After(2);
        if (!clipped && n >= 6 && w[0] == "если" && w[1] == "у" &&
            w[2] is "тебя" or "вас" or "него" or "неё" or "нее" or "них" &&
            w[3] is "будет" or "есть" && w[4] is "время" or "возможность" or "желание" && Plain(4) && Command(w[5]))
            return After(4);
        if (!clipped && n >= 3 && Plain(0) && (w[0] is "ребята" or "коллеги" or "друзья" && w[1] is "давай" or "давайте"
            || w[0] is "смотри" or "смотрите" && Subject(w[1]) && w[2] is "уже" or "сейчас" or "вчера" or "хочу" or "хотим"))
            return After(0);
        if (n >= 4 && w[^2] is "что" or "как" && Plain(n - 3) &&
            (w[^3] is "проверил" or "проверила" or "проверили" or "обсудим" or "посмотрим" or "посмотреть") &&
            w[^1] is "это" or "они" or "он" or "она" or "мы" or "нужно" or "надо" or "будет" or "можно" or "ещё" or "еще")
            return After(n - 3);
        if (n == 3 && !clipped && w[0] == "посмотрим" && w[1] == "что" && w[2] == "будет" && Plain(0)) return After(0);
        if (n >= 5 && w[^4] == "думаю" && Plain(n - 4) && w[^3] is "вы" or "ты" && w[^2] == "и" && w[^1] == "так")
            return After(n - 4);
        if (n >= 4 && w[^3] == "думаю" && Plain(n - 3) && w[^2] is "завтра" or "сегодня" &&
            w[^1] is "будет" or "будем" or "получится" or "смогу" or "сможем") return After(n - 3);
        if (n >= 4 && w[^2] == "поэтому" && Plain(n - 3) && (Subject(w[^1]) || w[^1] is "давай" or "давайте")
            && w[^3] is not ("и" or "именно" or "вот" or "не" or "только" or "а" or "но")
            && (Ready(w[^3]) || w[^4] is "будет" or "был" or "была" or "было"))
            return After(n - 3);
        if (n >= 3 && w[^1] == "пожалуйста" && w[^2] is "мне" or "нам" or "его" or "её" or "это" &&
            Plain(n - 2) && Command(w[^3]))
            return After(n - 2);
        if (n >= 4 && w[^2] is "как" or "когда" or "где" or "почему" or "зачем" &&
            w[^3] is "спросить" or "уточнить" or "выяснить" or "расскажите" or "уточните" && Plain(n - 3) &&
            (Subject(w[^1]) || w[^1] is "там" or "это" or "лучше" or "можно" or "работает"))
            return After(n - 3);

        // Восстанавливаем пропущенный союз только при глаголе речи, подлежащем и
        // подтверждении следующей части. «Спросил у них дорогу» сюда не относится.
        for (int i = n - 4; i >= 1 && i >= n - 10; i--)
        {
            if (w[i] is not ("сказал" or "сказала" or "сказали" or "говорит" or "рассказал" or "рассказала") ||
                !Subject(w[i - 1]) || !Plain(i - 1) || !Plain(i) || w[i + 1] != "у" ||
                w[i + 2] is not ("них" or "него" or "неё" or "нее" or "нас" or "меня" or "тебя" or "вас")) continue;
            int next = i + 3;
            if (w[next] is "уже" or "почти" or "теперь" or "сейчас") next++;
            if (next >= n) continue;
            if (w[next] is "всё" or "все" && next + 1 < n &&
                (Ready(w[next + 1]) || w[next + 1] is "через" or "делается" or "будет" or "было" or "можно"))
                return After(i, ", что");
        }

        // «Почти всё через сервис делается» — согласованное подлежащее и сказуемое
        // ставим рядом. Вариант «все через сервис работают» не затрагиваем.
        if (n >= 5 && w[^1] == "делается" && w[^3] == "через" && w[^4] is "все" or "всё" &&
            w[^5] is "почти" or "практически" && Plain(n - 4) && Plain(n - 3) && Plain(n - 2) &&
            raw[^2] == w[^2] && Channel(w[^2]) && raw[^4] == w[^4] && raw[^3] == w[^3] && raw[^1] == w[^1])
            return text[..At(n - 4)] + "всё делается через " + raw[^2];

        if (!Action(w[^1]) || !Plain(n - 2)) return null;
        if (n >= 5 && w[^4] == "делается" && w[^3] == "через" && Channel(w[^2]) && w[^5] is "всё" or "все" ||
            n >= 4 && w[^2] is "всё" or "многое" && w[^3] is "сделать" or "умеет" &&
            w[^4] is "можно" or "может")
            return After(n - 2, ":");
        // Два самостоятельных действия с дополнением. Не разделяем
        // составные сказуемые («решил попробовать купить»).
        for (int i = n - 3; i >= 1 && i >= n - 6; i--)
        {
            if (!Plain(i) || w[i] is "и" or "или" or "а" or "но" or "чтобы" or "для" or "не" or "без") break;
            if (!Action(w[i])) continue;
            bool list = w[i - 1] is "можно" or "нужно" or "надо" or "хочу" or "требуется" or "можем" or "должны"
                || raw[i - 1].EndsWith(':') || raw[i - 1].EndsWith(',');
            // Второй инфинитив может относиться к дополнению («получить право
            // зарегистрироваться», «вызвать мастера настроить роутер»).
            if (list && w[i] != w[^1] && ListItem(w.AsSpan(i, n - 1 - i))) return After(n - 2);
            break;
        }
        return null;
    }

    private static bool ListItem(ReadOnlySpan<string> item) => item is
        ["выбрать" or "указать", "дату" or "город" or "файл" or "время" or "проект" or "адрес" or "место" or "тариф"] or
        ["открыть" or "создать" or "сохранить" or "загрузить" or "скачать", "приложение" or "файл" or "сайт" or "проект" or "документ" or "папку"] or
        ["заказать" or "купить" or "оплатить", "еду" or "доставку" or "такси" or "заказ" or "билет" or "билеты" or "парковку" or "товар" or "продукты"] or
        ["купить" or "забронировать" or "заказать", "билет" or "билеты", "в" or "на", "кино" or "театр" or "концерт" or "поезд" or "самолёт" or "самолет"] or
        ["забронировать" or "заказать", "столик" or "номер" or "место"] or
        ["забронировать" or "заказать", "столик", "в", "кафе" or "ресторане"];

    private static bool Channel(string word) => word is "сервис" or "сайт" or "приложение" or "приложения"
        or "платформу" or "форму" or "интернет" or "миниаппы" or "мини-приложения" or "бота" or "телефон" or "портал";
}
