namespace PravVyd.Infrastructure;

internal static partial class RussianSentences
{
    private static float Combine(float quick, float detail) =>
        quick == 0 ? detail : detail == 0 ? quick : .44f * quick + .56f * detail;

    // У конкурирующих вариантов разные последствия. Если модели видят
    // скорее запятую, даём человеку дописать оборот. При следующем слове
    // решение проверяется заново, без задержки или фоновой записи в поле.
    private static bool WaitForClause(MarkScores quick, MarkScores detail, int seen, int depth)
    {
        if (quick.ContextBreak == 0 || detail.ContextBreak == 0) return false;
        float stop = Combine(quick.ContextBreak, detail.ContextBreak);
        float comma = Combine(quick.ContextComma, detail.ContextComma);
        int known = Math.Min(seen, depth);
        if (comma >= .40f && comma >= stop * .94f && (known < 4 || comma > .66f ||
            stop < .48f && Math.Min(quick.ContextComma, detail.ContextComma) >= .25f)) return true;
        if (known <= 2 && Math.Min(quick.Comma, detail.Comma) >= .22f &&
            Math.Max(quick.Question, detail.Question) < .30f) return true;
        return known <= 3 && Math.Abs(quick.ContextBreak - detail.ContextBreak) > .44f &&
            stop < .45f && comma >= .14f;
    }

    // В «думаю, как только будешь дома, я позвоню» подлежащее
    // завершает условный оборот. У «позвони, как только будешь дома»
    // уже есть главная часть, и следующая фраза может быть самостоятельной.
    internal static bool IntroductoryCondition(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        // «Позвонишь мне завтра» ещё не содержит новой основы.
        string next = right[0];
        if (!Subject(next) && !StartsRequest(next) &&
            !(right.Length >= 2 && next == "тогда" && (Subject(right[1]) || StartsRequest(right[1]))) &&
            right is not ["мне" or "нам", "нужно" or "надо" or "придётся" or "придется" or "можно", ..]) return false;
        int start = left switch
        {
            ["думаю" or "полагаю" or "надеюсь" or "кажется" or "наверное" or "возможно", ..] => 1,
            ["мне" or "нам", "кажется", ..] or ["я", "думаю" or "надеюсь", ..] or ["мы", "думаем", ..] => 2,
            _ => 0
        };
        var body = left[start..];
        if (body is ["что", ..] && start > 0) body = body[1..];
        if (body is ["как", "только", _, ..]) body = body[2..];
        else if (body is ["если", _, ..] || start > 0 && body is ["когда", _, ..]) body = body[1..];
        else return false;
        if (body.Length > 7 || body.Contains("то") || body.Contains("тогда")) return false;
        for (int i = 1; i < body.Length; i++)
            if (Subject(body[i]) || StartsRequest(body[i])) return false;
        string last = body[^1];
        return Ready(last) || last is "поздно" or "время" or "удобно" or "свободен" or "свободна" or "холодно"
            or "приедете" or "вернётесь" or "вернетесь" or "сможете" or "закончите" or "освободитесь" ||
            last.Length >= 5 && (last.EndsWith("ешь", StringComparison.Ordinal) ||
                last.EndsWith("ишь", StringComparison.Ordinal) || last.EndsWith("шься", StringComparison.Ordinal) ||
                last.EndsWith("нется", StringComparison.Ordinal) || last.EndsWith("нётся", StringComparison.Ordinal) ||
                last.EndsWith("нет", StringComparison.Ordinal));
    }

    // Союз или местоимение может продолжать реплику. Если паузы
    // и ручной заглавной нет, одного слабого прогноза недостаточно.
    private static bool UncertainBreak(string next, MarkScores quick, MarkScores detail, int seen, int depth)
    {
        if (quick.ContextBreak == 0 && detail.ContextBreak == 0) return false;
        bool both = quick.ContextBreak > 0 && detail.ContextBreak > 0;
        int known = both ? Math.Min(seen, depth) : quick.ContextBreak > 0 ? seen : depth;
        float context = Combine(quick.ContextBreak, detail.ContextBreak);
        float baseline = Combine(quick.Boundary, detail.Boundary);
        float comma = Combine(quick.ContextComma, detail.ContextComma);
        float minimum = Subject(next) ? .55f : next is "в" or "во" or "на" or "за" or "из" or "с" or "по"
            or "для" or "о" or "к" or "через" or "от" or "со" ? .52f : StartsRequest(next) ? .385f : .445f;
        if (Math.Max(quick.Question, detail.Question) >= .4f &&
            Combine(quick.ContextQuestion, detail.ContextQuestion) >= .28f) minimum -= .10f;
        if (!both) minimum += .055f;
        if (known <= 2) minimum += .025f;
        if (known > 4) minimum += .035f;
        minimum += .23f * (comma - .20f);
        return .82f * context + .18f * baseline < minimum;
    }

    // Зависимое существительное после прилагательного — часть просьбы.
    // Собственное название файла после «открой» также может быть фразой.
    private static bool NounPhrase(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        if (left is ["открой" or "покажи" or "прочитай" or "найди" or "запусти" or "скачай",
            "файл" or "документ" or "книгу" or "проект" or "приложение" or "папку" or "фильм" or "страницу"]) return true;
        string last = left[^1], next = right[0];
        return last.Length >= 4 && (last.EndsWith("ую", StringComparison.Ordinal) ||
            last.EndsWith("юю", StringComparison.Ordinal)) && next.Length >= 3 && next[^1] is 'у' or 'ю' &&
            !Subject(next) && !Command(next) && next is not ("почему" or "поэтому" or "потому" or "сразу" or "хочу" or "буду");
    }

    private static bool AsksForContent(string word) => word is
        "подскажи" or "подскажите" or "уточни" or "уточните" or "скажи" or "скажите"
        or "сообщи" or "сообщите" or "узнай" or "узнайте" or "проверь" or "проверьте"
        or "посмотри" or "посмотрите" or "ответь" or "ответьте" or "объясни" or "объясните";

    private static bool PendingQuestion(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        if (!Subject(right[0]) && right[0] is not ("мне" or "нам" or "это")) return false;
        if (left[0] == "пожалуйста") left = left[1..];
        if (!AsksForContent(left[0])) return false;
        foreach (string word in left[1..])
            if (word is not ("мне" or "нам" or "пожалуйста" or "тогда" or "сейчас" or "только" or "ещё"
                or "еще" or "раз" or "честно" or "сразу")) return false;
        return true;
    }

    // Обращение к собеседнику сменяется собственным действием автора.
    // «Проверь, я успел или нет» само по себе такого перехода не гарантирует.
    private static bool Reply(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        if (right.Length < 2 || right[0] is not ("я" or "мы") || right.Contains("ли") || right.Contains("или"))
            return false;
        if (left.Length < 3 || AsksForContent(left[0]) || left[0] is "видишь" or "думаешь" ||
            left[^1] is "ли" or "как" or "зачем" or "почему" or "что" or "уже" or "сейчас" or "когда") return false;
        int verb = right.Length >= 3 && right[1] is "уже" or "пока" or "сейчас" or "потом" or "ещё" or "еще" or "тогда" ? 2 : 1;
        string action = right[verb];
        bool predicate = RussianGrammar.IsPredicate(right[0], action) || right[0] == "я" &&
            action is "хочу" or "буду" or "смогу" or "проверю" or "подожду" or "приеду" or "зайду"
                or "заберу" or "возьму" or "посмотрю" or "захвачу" or "подготовлю" or "попробую" or "пришлю";
        bool request = left.Length >= 4 && left[0] is "можешь" or "можете" or "сможешь" or "сможете" &&
            Infinitive(left[1]) && !Infinitive(left[^1]);
        return predicate && (left[0] is "я" or "мы" or "у" or "ты" or "вы" or "когда" or "почему" ||
            request || Command(left[0]) || Ready(left[^1]) || left[^1].EndsWith("шься", StringComparison.Ordinal));
    }

    private static bool StartsRequest(string word) => Command(word) ||
        word is "давай" or "давайте" or "подумай" or "посчитай" or "изучи" or "рассмотри" or "напомни"
            or "подготовь" or "установи" or "поставь" or "обнови" or "скинь" or "собери" or "составь"
            or "разберись" or "разогрей" or "купи" or "забери" or "попроси" or "предложи" or "попробуем";

    private static bool FinishedAction(string word) =>
        Ready(word) || word.Length >= 6 && (word.EndsWith("лась", StringComparison.Ordinal) ||
            word.EndsWith("лся", StringComparison.Ordinal) || word.EndsWith("лись", StringComparison.Ordinal) ||
            word.EndsWith("лось", StringComparison.Ordinal) || word.EndsWith("или", StringComparison.Ordinal) ||
            word.EndsWith("али", StringComparison.Ordinal));

    // Вторая самостоятельная просьба, смена действующего лица или времени.
    // Такие соседние фразы допустимо произнести и с паузой вместо точки.
    // Для автоправки нужен ещё сигнал от разбора контекста.
    private static bool SeparateClauses(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        if (right.Length < 2 || Linked(left, right) || left[^1] is "уже" or "ещё" or "еще" or "вот" or "то" or "это" ||
            left[0] is "пусть" or "раз" or "помнишь" or "представь" ||
            left is [.., "то", "что"] || left.Contains("ли") && !DirectQuestion(left)) return false;
        string next = right[0], last = left[^1];
        bool finished = FinishedAction(last);
        bool complete = finished || Complete(left, false) || left.Length >= 3 &&
            (StartsRequest(left[0]) || left[0] is "я" or "мы" && RussianGrammar.IsPredicate(left[0], left[1]) ||
             left is ["спасибо" or "благодарю", "что", ..] ||
             left is ["не", "могу" or "можем", _, ..] && Infinitive(left[2]));
        if (StartsRequest(next) && right[1] is not ("что" or "чтобы" or "же" or "ли"))
            return complete && !Infinitive(last) && !Command(last);
        if (next is "теперь" or "сегодня" or "завтра" or "утром" or "вечером" or "дальше" or "потом")
            return complete && right.Length >= 3 && (Subject(right[1]) || right[1] is "можно" or "нужно" or "надо");
        if (Reply(left, right)) return complete || left[0] is "у" or "можешь" or "можете" or "сможешь" or "сможете" ||
            last.EndsWith("шься", StringComparison.Ordinal);
        if (right.Length < 3 || !complete || !Subject(next) || right.Contains("ли") || right.Contains("или")) return false;
        string verb = right[1] is "тоже" or "сейчас" or "уже" or "пока" or "не" or "ещё" or "еще" ? right[2] : right[1];
        return RussianGrammar.IsPredicate(next, verb) || FinishedAction(verb) ||
            verb is "могу" or "хочу" or "можем" or "хотим" or "хочешь" or "буду" or "будем" or "можешь";
    }

    private static bool IndependentTransition(ReadOnlySpan<string> left, ReadOnlySpan<string> right,
        MarkScores quick, MarkScores detail, int seen, int depth)
    {
        if (quick.ContextBreak == 0 && detail.ContextBreak == 0) return false;
        bool both = quick.ContextBreak != 0 && detail.ContextBreak != 0;
        int known = both ? Math.Min(seen, depth) : quick.ContextBreak > 0 ? seen : depth;
        if (known < 2 || !SeparateClauses(left, right[..known])) return false;
        float stop = Combine(quick.ContextBreak, detail.ContextBreak);
        float baseStop = Combine(quick.Boundary, detail.Boundary);
        float strongest = Math.Max(StopScore(quick), StopScore(detail));
        float threshold = (known == 2 ? .36f : .28f) + (both ? 0 : .10f);
        if (StartsRequest(right[0]) && FinishedAction(left[^1])) threshold -= .07f;
        if (Math.Max(quick.ContextComma, detail.ContextComma) >= .83f) threshold += .10f;
        return .58f * stop + .42f * baseStop >= threshold && (strongest >= .18f || stop >= .46f);
    }

    // При окончании короткого слова второй разбор может ещё уточняться.
    // Оценка справа всегда ограничена реально увиденной частью.
    private static bool ContextualTransition(ReadOnlySpan<string> left, ReadOnlySpan<string> right,
        MarkScores quick, MarkScores detail, int seen, int depth, bool clipped, bool paused, bool revising)
    {
        if (quick.ContextBreak == 0 && detail.ContextBreak == 0 || Linked(left, right)) return false;
        // Нельзя дать оценке одного слова вес оценки двух только потому,
        // что соседняя модель успела прочесть более длинный фрагмент.
        bool both = quick.ContextBreak > 0 && detail.ContextBreak > 0;
        int known = both ? Math.Min(seen, depth) : quick.ContextBreak > 0 ? seen : depth;
        if (known < 1 || clipped && known < 3 || revising && known < 2) return false;
        string last = left[^1], next = right[0];
        if (Subject(last) || Command(last) || last is "вот" or "это" or "даже" or "надо" or "нужно" or "о"
            or "до" or "от" or "за" or "то" or "сам" or "ещё" or "еще" or "именно" or "тоже") return false;
        float change = Combine(quick.ContextBreak, detail.ContextBreak);
        float comma = Combine(quick.ContextComma, detail.ContextComma);
        float confidence = change * .82f + Combine(quick.Boundary, detail.Boundary) * .18f;
        bool connector = next is "и" or "а" or "но" or "что" or "так" or "когда" or "если" or "чтобы" or "как"
            or "потому" or "пока" or "ведь" or "поэтому" or "где";
        bool newAction = StartsRequest(next) || next is "теперь" or "кстати";
        float min = known switch { 1 => .63f, 2 => .50f, 3 => .425f, _ => .365f };
        if (!both) min += .10f;
        if (clipped) min += .12f;
        if (revising) min += .035f;
        if (connector) min += .14f;
        else if (newAction || Ready(last)) min -= .06f;
        else if (known >= 2 && Reply(left, right[..Math.Min(right.Length, known)])) min -= .105f;
        if (paused && !connector) min -= .07f;
        if (known > 4) min += .035f;
        if (known == 1 && !paused && !newAction && !Ready(last)) min += .05f;
        if (change < comma && comma > .30f) min += .05f;
        return confidence >= min;
    }

    private static char ContextualMark(ReadOnlySpan<string> left, MarkScores quick, MarkScores detail,
        char suggested)
    {
        float ask = Combine(quick.ContextQuestion, detail.ContextQuestion);
        if (ask == 0 || suggested == '!' || DirectQuestion(left) || left is [_, "ли", ..]) return suggested;
        // «Покажи, как…» и «Расскажи, почему…» — просьбы, а не вопросы.
        if (Command(left[0]) || left[0] is "давай" or "давайте" or "прошу") return '.';
        if (ask >= .45f || ask >= .26f && left[0] is "ты" or "вы" or "а" or "как" or "что" or "можно") return '?';
        if (suggested == '?' && ask < .075f && left[0] is "я" or "мы" or "сделай" or "это") return '.';
        return suggested;
    }
}
