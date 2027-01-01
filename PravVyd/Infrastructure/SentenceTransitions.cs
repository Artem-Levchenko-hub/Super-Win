namespace PravVyd.Infrastructure;

internal static partial class RussianSentences
{
    private static bool QuotedContent(ReadOnlySpan<string> left) =>
        left is ["набери" or "введи" or "вставь" or "напиши" or "напечатай" or "покажи" or "переведи"
            or "исправь" or "повтори" or "прочитай", "фразу" or "строку" or "текст" or "слова" or "слово"
            or "сообщение" or "команду" or "название", ..];

    // Продолжение «если будет время мы сможем» и новая просьба «время вышло
    // мы можем начинать» могут звучать похоже. До второй части условия
    // и внутри устойчивых оборотов границу не ставим.
    private static bool Linked(ReadOnlySpan<string> left, ReadOnlySpan<string> right)
    {
        string first = left[0], last = left[^1], next = right[0];
        bool description = first is "кнопка" or "файл" or "текст" or "надпись" or "строка" &&
            (left.Length >= 4 || Ready(last));
        if (Protected(first) && !description && first is not ("почему" or "зачем" or "кто" or "когда") ||
            first == "как" && left[1] is "только" or "будто" ||
            first == "чем" && next == "тем" || next is "который" or "которые" or "которого" or "которую"
                or "которых" or "котором" or "которая" or "чтобы" or "чтоб" or "же" or "бы" or "ли"
                or "чем" or "будто" or "словно" or "или" or "либо" or "хотя") return true;
        if (last is "в" or "во" or "на" or "к" or "со" or "с" or "при" or "над" or "под" or "по" or "для" or "из"
            or "про" or "после" or "без" or "через" or "не" or "ни" or "но" or "а" or "и" or "или" or "как"
            or "что" or "когда" or "если" or "чтобы" or "будто" or "потому" or "который" or "которая" or "которые"
            or "название" or "фразу" or "словами" or "называется" or "фраза" or "слово" or "надпись"
            or "знаю" or "скажи" or "скажет" or "сказал" or "спросил" or "спросила" or "говорит"
            or "считаю" or "думаю" or "кажется" or "понимаю" or "хочу" or "хотел" or "хотела") return true;
        // «Проверим, мы идём туда или нет». Содержание проверки может
        // оказаться вопросом гораздо позже, чем появится подлежащее.
        if (left is ["давай" or "давайте", "проверим"] && Subject(next) &&
            right is not ["я" or "мы", "уже", "здесь" or "рядом" or "дома", ..]) return true;
        if (left is ["давай" or "давайте", "договоримся" or "посмотрим"] or
            ["можно" or "могу", "спросить" or "уточнить"] || left is [.., "ты" or "вы", "думаешь" or "думаете"]
            && next is "стоит" or "можно" or "надо") return true;
        return right is ["как", "только" or "будто", ..] or ["потому", "что", ..] or ["а", "потом" or "затем", ..]
            or ["несмотря", "на", ..] or ["так", "как" or "что", ..] or ["прежде", "чем", ..]
            or ["даже", "если" or "когда", ..] or ["всё" or "все", "ещё" or "еще", ..]
            or ["с" or "до", "тех", "пор", ..] or ["для" or "после" or "вместо", "того", ..] ||
            left is [.., "для" or "из-за" or "вместо" or "после", "того"] ||
            left is [.., "перед" or "с" or "за", "тем"];
    }

    private static float StopScore(MarkScores v) => v.Period + v.Question + v.Exclamation;

    private static bool DirectQuestion(ReadOnlySpan<string> words)
    {
        if (words.Length < 2) return false;
        var first = words[0];
        if (first == "можно" && words.Length >= 3 && words[1] is "уже" or "ли" or "мне" or "нам" or "ещё" or "еще")
            return Infinitive(words[2]);
        if (first is "тебе" or "вам" && words[1] is "удобно" or "понятно" or "видно" or "слышно") return true;
        if (Infinitive(first))
            for (int i = 1; i < words.Length - 1; i++)
                if (words[i] == "или" && Infinitive(words[i + 1])) return true;
        return false;
    }

    private static bool Transition(ReadOnlySpan<string> left, ReadOnlySpan<string> right, MarkScores quick,
        MarkScores detail, int seen, float title, float secondTitle, bool clipped, bool paused)
    {
        if (Linked(left, right)) return false;
        string next = right[0], last = left[^1];
        if (!clipped && left is ["я" or "мы", "уже" or "сейчас", "дома" or "рядом" or "здесь" or "наверху" or "внизу"]
            && right is ["можешь" or "можете" or "можно", _, ..] && Infinitive(right[1])) return true;
        if (!clipped && left is ["не", "отправляй" or "удаляй" or "закрывай" or "запускай" or "открывай", _, ..]
            && Command(next) && right.Length >= 2 && last is "сразу" or "пока" or "сейчас") return true;
        if (!clipped && left is ["давай" or "давайте", "проверим" or "попробуем" or "начнём" or "начнем"] &&
            right is ["я" or "мы", "уже", "дома" or "здесь" or "рядом", ..] &&
            (last != "проверим" || paused || StopScore(quick) >= .25f || StopScore(detail) >= .25f)) return true;
        if (seen < 2 || clipped && (seen < 3 || left.Length < 12)) return false;
        bool continuation = next is "и" or "но" or "а" or "если" or "пока" or "поэтому" or "потому"
            or "когда" or "так" or "что" or "как" or "где" or "почему" or "зачем" or "ведь";
        bool request = Command(next) || next is "давай" or "давайте" or "можешь" or "сможешь"
            or "изучи" or "продумай" or "поясни" or "предложи" or "собери" or "разогрей"
            or "приготовь" or "забери" or "загляни"
            or "посчитай" or "рассмотри" or "проанализируй" or "смотри" or "подумай"
            or "попроси" or "скачай" or "разбери" or "перепроверь" or "составь" or "продолжай"
            or "верни" or "напомни" or "купи" or "возьми" or "оставь";
        bool sentence = request || next is "кстати" or "попробуем" or "надо" or "нужно" or "хочу"
            or "дальше" or "теперь" or "потом" or "спасибо" or "окей";
        bool personal = Subject(next) || next is "мне" or "нам" or "сейчас" or "это" or "сегодня" or "завтра"
            || right is ["у", "меня" or "нас" or "него" or "них" or "тебя" or "вас", ..];

        float chance = StopScore(quick), other = StopScore(detail);
        bool reply = Subject(next) &&
            (right[1] is "сейчас" or "уже" or "пока" or "буду" or "будем" or "снова" or "хочу" or "хотим"
                or "тоже" or "только" or "сегодня" or "завтра" || RussianGrammar.IsPredicate(next, right[1]))
            || next is "мне" or "нам" && right[1] is "нужно" or "надо" or "пора" or "кажется" or "важно";
        bool answer = reply || request || right is ["я" or "мы", "не" or "только" or "даже", _, ..];
        bool asking = DirectQuestion(left) || left[0] is "кто" or "зачем" or "почему" or "куда" or "можешь"
            or "можете" or "сколько" or "сможешь" or "сможете" || left is [_, "ли", ..]
            or ["ты" or "вы", "проверил" or "проверили" or "проверила" or "нашёл" or "нашел" or "нашли", ..];
        if (!clipped && answer && (Math.Max(quick.Question, detail.Question) >= .38f ||
            asking && (Math.Max(chance, other) >= .18f || Math.Max(title, secondTitle) >= .45f))) return true;
        if (!clipped && left is ["спасибо" or "благодарю", "что", ..] && left.Length >= 3 &&
            next is "я" or "мы" && right.Length >= 3 && (reply || Math.Max(chance, other) >= .26f)) return true;

        if (quick.Boundary > 0 || detail.Boundary > 0)
        {
            bool both = quick.Boundary > 0 && detail.Boundary > 0;
            float combined = both ? (quick.Boundary + detail.Boundary) / 2 : Math.Max(quick.Boundary, detail.Boundary);
            float stop = Math.Max(chance, other), capital = Math.Max(title, secondTitle);
            // Не превращаем обрывок нового слова или прогноз одной сети на
            // придаточном обороте в окончательное решение.
            if (Subject(last) || Command(last) || last is "это" or "вот" or "даже" or "надо" or "нужно"
                or "можно" or "именно" or "сам" or "так" or "то" or "о" or "до" or "от" or "за") return false;
            if (!clipped && request && right[1] is not ("что" or "чтобы" or "же") &&
                left.Length >= 3 && (Ready(last) || secondTitle >= .9f && detail.Dash > .55f) &&
                (detail.Boundary >= .57f || chance >= .5f && title >= .55f)) return true;

            if (!clipped && !continuation && both && seen >= 2 && Math.Min(chance, other) >= .4f &&
                Math.Min(title, secondTitle) >= .42f && combined >= .4f && left.Length >= 3) return true;
            if (!clipped && next is "они" or "она" or "он" && left.Length >= 3 && right.Length >= 3 &&
                (right[1].EndsWith("лась", StringComparison.Ordinal) || right[1].EndsWith("лись", StringComparison.Ordinal)
                 || right[1].EndsWith("ли", StringComparison.Ordinal) && next == "они" || RussianGrammar.IsPredicate(next, right[1])) &&
                combined >= .36f && stop >= .3f) return true;
            float min = both ? .535f : .765f;
            if (continuation) min += next == "поэтому" ? .06f : .17f;
            if (clipped) min += .16f;
            if (request) min -= .09f;
            else if (sentence || reply) min -= .035f;
            if (paused && !continuation) min -= .07f;
            if (seen > 4) min += .04f;
            if (stop < .39f || capital < .36f || Math.Max(quick.Comma, detail.Comma) >= .55f) min += .07f;
            return combined >= min && (stop >= .24f || capital >= .68f);
        }
        // Штатная модель без личного профиля. Нужны согласованные признаки с обеих сторон.
        if (clipped || continuation || Subject(last) || Command(last)) return false;
        if (chance < .5f && quick.Comma >= .18f) chance = 0;
        if (other < .5f && detail.Comma >= .18f) other = 0;
        float confidence = Math.Max(MathF.Sqrt(chance * title), MathF.Sqrt(other * secondTitle));
        if (confidence < .32f || Math.Max(chance, other) < .20f) return false;
        if (sentence && (left.Length >= 3 || Ready(last))) return confidence >= .39f;
        if (personal && seen >= 3 && left.Length >= 3 && confidence >= .51f) return true;
        return seen >= 3 && confidence >= .68f && !Infinitive(next) && !Infinitive(last);
    }

    private static char EndOfThought(string text, ReadOnlySpan<string> left, MarkScores quick, MarkScores detail, bool clipped)
    {
        var score = StopScore(detail) > StopScore(quick) ? detail : quick;
        if (clipped) return score.Question > .6f ? '?' : '.';
        if (DirectQuestion(left) || left is ["ты" or "вы", "проверил" or "проверили" or "проверила" or "нашёл" or "нашел" or "нашли", ..]
            && left.Length >= 3 && left[2] is "где" or "как" or "почему" or "что" || left[0] is "ты" or "вы" or "тебе" or "вам" &&
            Math.Max(quick.Question, detail.Question) >= .19f) return '?';
        return RussianPunctuation.ReviewEnd(text, score);
    }
}
