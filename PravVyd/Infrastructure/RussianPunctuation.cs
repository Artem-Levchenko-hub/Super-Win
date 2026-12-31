namespace PravVyd.Infrastructure;

/// <summary>Выбор знаков на границах слов. Явные знаки пользователя всегда приоритетнее прогноза.</summary>
internal static class RussianPunctuation
{
    public const int MaxSuffix = 64;

    // Смотрим на всю фразу, но исправляем только недавний, проверяемый редактором хвост.
    // Сначала вычисляем позиции в исходном тексте, затем вставляем справа налево.
    internal static string? Insert(string text, ReadOnlySpan<MarkScores> scores, bool extended,
        bool finish = false, bool clipped = false, int rule = -1, bool review = false)
    {
        if (text.Length is 0 or > 512) return null;
        var words = text.ToLowerInvariant().Split(' ');
        if (words.Length is < 2 or > 32) return null;
        Span<int> ends = stackalloc int[words.Length];
        int length = 0;
        for (int i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length == 0) return null;
            ends[i] = length + w.Length;
            length += w.Length + 1;
            if (w == "—") continue;
            var bare = w.TrimEnd(',', ':', ';', '.', '?', '!');
            if (!IsWord(bare)) return null;
            words[i] = bare;
        }
        if (scores.Length != words.Length && scores.Length != words.Length - 1) scores = [];
        bool final = finish || text[^1] is '.' or '?' or '!';
        string result = text;
        if (finish && char.IsLetter(text[^1]))
        {
            var last = scores.Length == words.Length ? scores[^1] : default;
            result += EndMark(text, words, last, clipped);
        }

        int inserted = 0;
        for (int i = words.Length - 2; i >= 0; i--)
        {
            int at = ends[i];
            if (!review && (text.Length - at + (finish ? 1 : 0) > MaxSuffix || inserted >= 3)) break;
            if (!char.IsLetter(text[at - 1]) || words[i + 1] == "—") continue;
            int seen = scores.Length - i - 1;
            var score = seen > 0 ? scores[i] : default;
            bool rightMarked = !char.IsLetter(text[ends[i + 1] - 1]);
            var mark = Choose(words, i, score, seen, at == rule, extended, final, clipped, rightMarked);
            if (mark == null) continue;
            result = result.Insert(at, mark);
            inserted++;
        }
        return result == text ? null : result;
    }

    internal static bool IsWord(string word)
    {
        if (word.Length is 0 or > 32) return false;
        int hyphen = -1;
        for (int i = 0; i < word.Length; i++)
        {
            if (word[i] is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё') continue;
            if (word[i] != '-' || hyphen >= 0 || i == 0 || i == word.Length - 1) return false;
            hyphen = i;
        }
        return true;
    }

    private static bool Pronoun(string word) => word is
        "я" or "ты" or "он" or "она" or "оно" or "мы" or "вы" or "они";

    private static bool Preposition(string word) => word is
        "в" or "во" or "вне" or "после" or "из" or "к" or "ко" or "для" or "под" or "за" or "на" or "при"
        or "у" or "от" or "о" or "об" or "по" or "с" or "со" or "изо" or "до" or "про" or "над" or "без"
        or "среди" or "между" or "около" or "перед" or "вокруг" or "через" or "благодаря" or "согласно"
        or "вопреки" or "ради" or "мимо" or "кроме" or "вдоль" or "включая" or "исключая" or "несмотря";

    private static bool Relative(string word) => word is
        "который" or "которая" or "которое" or "которые" or "которую" or "которых" or "которого" or "которой"
        or "которому" or "которым" or "которыми" or "котором";

    private static bool Request(string word) => word is
        "скажи" or "скажите" or "посмотри" or "посмотрите" or "покажи" or "покажите" or "помоги" or "помогите"
        or "уточни" or "подскажи" or "подскажите" or "проверь" or "проверьте" or "сделай" or "сделайте"
        or "напиши" or "напишите" or "расскажи" or "расскажите" or "объясни" or "объясните" or "отправь"
        or "пришли" or "открой" or "найди" or "поправь" or "добавь" or "убери" or "исправь" or "попробуй";

    private static bool Intro(string w) => w is "кстати" or "например" or "пожалуй" or "наверное" or "видимо"
        or "безусловно" or "разумеется" or "похоже" or "вероятно";

    private static bool IsIdiom(string previous, string left, string right, string next)
    {
        if (right is "что" && (left is "так" or "пока" or "только" or "разве" or "вот" or "кое" or "мало"
            or "ну" or "ни" or "за" or "на" or "про" or "если" or "хоть" or "чуть" ||
            next is "угодно" or "ли" or "ни" or "попало" or "к" or "за" or "то" or "бы"))
            return true;
        if (right is "как" && (left is "так" or "вот" or "тогда" or "ну" or "почти" or "прямо" or "совсем" or "точно"
            or "сразу" or "перед" or "тем" or "всё" or "все" or "то" or "равно" or "прям" or "просто" or "именно"
            || next is "бы" or "раз" or "свои" or "свою" or "свой" or "своих" or "можно" or "следует" or "есть"
                or "угодно" or "попало" or "обычно" or "надо" or "раньше" or "минимум" or "максимум" or "всегда"))
            return true;
        if (right is "которого" or "которой" or "которых" or "которым" or "которому" &&
            previous is "во" or "в" or "с" or "по" or "за" or "до" or "на" or "при" or "из" or "от" or "для")
            return true;
        return right switch
        {
            "чем" => left is "больше" or "менее" or "более" or "меньше" or "перед" or "прежде" or "раньше",
            "если" => left is "даже" or "только" or "особенно" or "а" or "и" or "но",
            "когда" => left is "даже" or "только" or "именно" or "особенно" || next is "угодно" or "нибудь",
            "где" or "кто" or "куда" => next is "угодно" or "попало" or "нибудь" or "то",
            "но" => left is "ну" or "хотя" or "или" or "а" or "и",
            "чтобы" => left is "для" or "не" or "а" or "и" or "лишь" || left == "того" && previous == "для"
                || left == "то" && previous == "не",
            "а" => left is "ну" or "группа" or "класс" or "пункт" or "раздел" or "тип" or "буква" or "витамин"
                or "вариант" or "часть" or "литера" or "план" or "точку" or "точки" or "точка",
            _ => false,
        };
    }

    private static string? Choose(string[] words, int i, MarkScores score, int seen,
        bool rule, bool extended, bool final, bool clipped, bool rightMarked)
    {
        string prev = i > 0 ? words[i - 1] : "";
        string left = words[i], right = words[i + 1];
        string next = i + 2 < words.Length ? words[i + 2] : "";
        bool beginning = !clipped && i == 0;
        // «Сделай так, как я прошу», но «сделай так как можно быстрее» и «так как уже поздно».
        if (left == "так" && right == "как" && (Pronoun(next) || next is "мне" or "вам" or "нам") &&
            prev is "сделай" or "сделать" or "сделайте" or "сделаем" or "делай" or "делать" or "именно"
                or "так" or "же" or "точно" or "работает" or "работало" or "будет") return ",";
        if (left == "что" && prev == "если" && i == 1 && !clipped && (Pronoun(right) || Request(right)))
            return ",";
        if (IsIdiom(prev, left, right, next)) return null;
        if (rule) return ",";
        if (Preposition(left) || left is "и" or "или" or "но" or "а" or "же" or "не" or "ни" or "либо" or "что"
            or "если" or "когда" or "как" or "чтобы" or "почему" or "где" or "чем" or "это" or "потому") return null;

        // Для частых однозначных конструкций ответ не зависит от скорости вычислений.
        if (right == "пожалуйста" && Request(left)) return ",";
        if (left == "пожалуйста" && (beginning && Request(right) || Request(prev))) return ",";
        if (beginning && (left is "привет" or "здравствуйте" or "здравствуй" &&
            (Request(right) || right is "как" or "что" or "ты" or "вы" or "можешь" or "можно"))) return ",";
        if (beginning && left is "кстати" or "разумеется" or "пожалуй" or "наверное" && right is not "же") return ",";
        if (beginning && left is "да" or "нет" && (Pronoun(right) || right is "конечно" or "давай" or "спасибо")) return ",";
        if (i == 1 && !clipped && (prev, left) == ("если", "честно"))
            return Pronoun(right) || right is "нет" or "да" or "хочу" ||
                right is "мне" or "нам" && next is "кажется" or "нравится" or "надо" or "трудно" or "нужно" ||
                right is "всё" or "все" or "это" && next is "хорошо" or "плохо" or "сложно" or "странно" ||
                right == "не" && next is "знаю" or "понял" or "уверен" ? "," : null;
        if (i == 1 && !clipped && (prev, left) is
            ("к", "сожалению") or ("к", "счастью") or ("честно", "говоря")) return ",";
        if (!clipped && i >= 2 && words[0] == "чем" && right == "тем" && next.Length > 0) return ",";
        if (!clipped && i >= 2 && words[0] == "кто" && right is "тот" or "тому" or "того" && next.Length > 0)
            return ",";
        if (left is "думаешь" or "думаете" or "считаешь" or "считаете" &&
            (prev == "как" || i >= 2 && prev is "ты" or "вы" && words[i - 2] == "как") &&
            right is not ("ли" or "же" or "и" or "об" or "о" or "про" or "над" or "сам" or "сама")) return ",";
        if (left is "считаю" or "считаем" or "считает" or "считают" && right is "всё" or "все" or "это")
        {
            // Ждём сказуемое. «Считаем это важным», «считаем, это было важно».
            if (rightMarked) return null; // «Считаем это, может быть, единственным выходом».
            return next is "будет" or "будут" or "было" or "были" or "получится" or "получилось"
                or "работает" or "работают" or "прошло" or "идёт" or "идет" or "зависит" or "стало"
                or "готово" or "готовы" or "может" or "могут" ? "," : null;
        }
        if (left is "думаю" or "считаю" or "кажется" or "надеюсь" or "уверен" or "уверена" &&
            (Pronoun(right) || right is "это" or "всё" or "все") && next.Length > 0 && next is not "и") return ",";
        if (left is "сожалению" or "счастью" && prev == "к" && i > 1 &&
            words[i - 2] is "но" or "а" or "и") return ",";
        if (right == "к" && next == "сожалению" && !Preposition(left) && (Pronoun(left) || score.Comma >= .58f))
            return ",";
        if (right == "чтобы" && (Request(left) || left is "нужно" or "важно" or "надо" or "хочу" or "главное"))
            return ",";
        if (right == "зато" && left is not ("но" or "да")) return ",";
        if (right == "а" && next is "потом" or "затем" or "также" or "теперь" or "еще" or "ещё" or "позже")
            return ",";
        if (right == "то" && i >= 2 && words[0] == "если" && next.Length > 0 && left is not "что" && !clipped)
            return ",";
        if (right == "потому" && next == "что" && left is not ("именно" or "только" or "просто" or "лишь"
            or "всё" or "все" or "это" or "даже" or "раз" or "наверное" or "возможно" or "исключительно")) return ",";
        if (right == "так" && next == "как" && i > 0 && left is not ("сделай" or "делай" or "делать"
            or "так" or "делает" or "делал" or "делаю" or "сделать" or "сделал" or "сделали" or "именно"
            or "работает" or "работало" or "сделаем" or "сделайте" or "будет" or "точно" or "только"
            or "писать" or "хочу" or "настроить" or "пиши" or "идет" or "идёт") && score.Comma >= .40f)
            return ",";

        // Не считать неполное «что», «когда» или «как» доказательством придаточного.
        if (next.Length == 0 && !final) return null;
        if (extended && ClauseEnd(words, i, score.Comma, clipped)) return ",";
        if (right == "что" && left is "думаю" or "знаю" or "считаю" or "понимаю" or "казалось" or "вижу"
            or "понял" or "поняла" or "говорит" or "говорят" or "сказал" or "кажется" or "уверен" or "уверена"
            or "слышал" or "написал" or "хорошо" or "плохо" or "видно" or "доказал" or "означает" or "важно")
            return ",";
        if (right == "что" && left == "то" && (Pronoun(next) || next is "мне" or "нам" or "нужно" or "надо"))
            return ",";
        if (right is "почему" or "где" or "когда" or "насколько" or "сколько" or "куда" or "зачем" &&
            (Request(left) || left is "знаю" or "понимаю" or "понять" or "знаешь" or "видно" or "понял"
                or "поняла" or "узнать" or "интересно" or "знать" or "проверить" or "разобраться" or "посмотреть")) return ",";
        if (right == "если" && left is "получится" or "будет" or "лучше" or "удобнее" or "хорошо"
            or "скажи" or "напиши" or "давай" or "нужно" or "сделаем" or "произойдет" or "произойдёт") return ",";
        if (right == "как" && (Request(left) || left is "знаю" or "понять" or "понимаю" or "знать" or "узнать"
            or "проверить" or "посмотреть" or "понял" or "поняла" or "интересно" or "видно" or "разобраться" or "покажи") &&
            (Pronoun(next) || next is "работает" or "работают" or "устроено" or "исправить" or "сделать"
                or "включить" or "настроить" or "установить" or "выглядит" or "это" or "лучше"
                or "мне" or "нам" or "решить" or "будет" or "было" or "происходит" or "запустить")) return ",";
        if (right is "которая" or "которые" or "которое" or "которую" &&
            left.Length > 2 && left is not ("уже" or "вот" or "или" or "только" or "именно" or "спустя"))
            return ",";

        // Знаки внутри фразы, которым одной служебной части речи недостаточно.
        if (right == "это" && next.Length > 0 &&
            (left is "цель" or "задача" or "проблема" or "идея" or "главное" or "первое" or "второе" or "третье" ||
             beginning && left.Length > 3 && score.Dash >= .36f)) return " —";
        if (prev is "моя" or "наша" or "твоя" or "главная" or "основная" &&
            left is "задача" or "цель" or "идея" && Infinitive(right)) return " —";
        if (left is "варианта" or "вариантов" or "пункта" or "вещи" or "причины" or "шага" or "шагов" &&
            prev is "два" or "две" or "три" or "четыре" or "пять" && !Preposition(right) &&
            (score.Colon >= .48f || score.Colon >= .18f && i+4 < words.Length && words[i+3] == "и")) return ":";
        if (prev is "сделаем" or "поступим" or "предлагаю" or "решили" or "сделай" &&
            left == "так" && (Request(right) || right is "сначала" or "сперва" or "добавим" or "проверим"
                or "уберем" or "уберём" or "попробуем" or "оставим" or "возьмем" or "возьмём")) return ":";
        if (left == "следующее" && (Request(prev) || prev is "сделать" or "предлагаю" or "нужно" or "важно")
            && (Request(right) || Infinitive(right))) return ":";
        if (!extended || seen < (final ? 1 : 2)) return null;
        if (score.Colon >= .86f && left.Length >= 3 && !Pronoun(left)) return ":";
        if (score.Dash >= .89f && left.Length >= 3 && !Pronoun(left) && !Preposition(right)) return " —";
        return ConfidentComma(words, i, score.Comma, seen, final) ? "," : null;
    }

    // Ищем новую основу после придаточного, в том числе после «как только» и «так как».
    private static bool ClauseEnd(string[] words, int i, float chance, bool clipped)
    {
        if (clipped || i < 1) return false;
        string a = words[0], b = words[1];
        bool leading = a is "если" or "когда" or "пока" or "хотя" or "чтобы" or "раз" or "поскольку" ||
            (a, b) is ("как", "только") or ("так", "как") or ("даже", "если");
        if (!leading || i == 1 && (Pronoun(b) || b is "только" or "как" or "если")) return false;
        string left = words[i], right = words[i + 1];
        if (Pronoun(left) || Preposition(left) || left is "ещё" or "еще" or "уже" or "будет" or "был" or "была" or "было")
            return false;
        if (Pronoun(right) || Request(right) || right is "давай" or "давайте" or "тогда")
            return chance >= .39f || left is "хочешь" or "хотите" or "сможешь" or "сможете" or "получится"
                or "успею" or "успеешь" or "приду" or "вернусь" or "понадобится" or "закончу" or "закончишь"
                or "готово" or "нужно" or "нужна" or "нужен" or "понял" or "поняла" or "сделаешь" or "разберешься"
                or "поздно" or "рано" or "темно" or "холодно" or "занят" or "занята" or "вернулся" or "вернулась";
        if (i < 2 || i + 2 >= words.Length) return false;
        string next = words[i + 2];
        return right is "уже" or "сразу" or "вдруг" or "снова" or "ещё" or "еще" &&
            (chance >= .42f || next is "начался" or "началась" or "началось" or "стемнело" or "светало"
                or "пошёл" or "пошел" or "пошла" or "было" or "был" or "была" or "будет");
    }

    private static bool Infinitive(string word) => word.Length > 4 &&
        (word.EndsWith("ть", StringComparison.Ordinal) || word.EndsWith("ться", StringComparison.Ordinal) ||
         word.EndsWith("сти", StringComparison.Ordinal) || word.EndsWith("зти", StringComparison.Ordinal));

    private static bool ConfidentComma(string[] words, int i, float chance, int seen, bool final)
    {
        if (chance < .40f) return false;
        string left = words[i], right = words[i + 1];
        string next = i + 2 < words.Length ? words[i + 2] : "";
        if (Relative(right)) return chance >= .62f;
        if (right is "и" or "или" or "либо") return chance >= .72f && Pronoun(next) && (seen >= 3 || final);
        if (right == "а") return chance >= .45f && next.Length > 0;
        if (right is "но" or "потому" or "чтобы" or "хотя" or "поэтому") return chance >= .58f;
        if (right == "что" && left is not ("того" or "тем" or "тоже" or "ради")) return chance >= .69f;
        if (right is "где" or "когда" or "если" or "откуда" or "куда" or "зачем" or "пока" or "почему" or "сколько")
            return chance >= .57f;
        if (right == "как") return chance >= (Pronoun(next) || next is "это" or "мне" or "нам" ? .57f : .82f);
        if (right == "то" && words[0] == "если") return true;
        if (right == "так" && next == "что") return chance >= .58f;
        if (Preposition(right) && Relative(next)) return chance >= .48f;
        if (Intro(left) || Intro(right) || left == "пожалуйста" || right == "пожалуйста")
            return chance >= .62f;
        if (left == "конечно" && right != "же" || left == "же" && i > 0 && words[i - 1] == "конечно")
            return chance >= .55f;
        if (i > 0 && words[0] is "если" or "хотя" or "когда" or "пока" or "чтобы" && Pronoun(right))
            return chance >= .48f;
        if (Pronoun(left) || Relative(left) || left.Length < 2) return false;
        if (Preposition(right)) return chance >= .86f && (seen >= 3 || final);
        if (Pronoun(right)) return chance >= (seen >= 3 || final ? .65f : .78f);
        if (next is "и" or "или" && right.Length >= 3 && left.Length >= 3)
            return chance >= .76f && (seen >= 3 || final);
        // В открытой фразе не закрепляем слабое предсказание без правого контекста.
        return chance >= (final ? .65f : seen >= 3 ? .72f : .90f);
    }

    // Заглавная буква сама по себе может быть именем. Даже перед типичным началом
    // нового предложения нужно подтверждение от модели или законченный оборот.
    internal static char? BeforeNewSentence(string text, string next, ReadOnlySpan<MarkScores> scores, bool clipped)
    {
        if (clipped || text.Length == 0 || !char.IsLetter(text[^1]) ||
            next.Length == 0 || !char.IsUpper(next[0]) || !text.Any(char.IsLower)) return null;
        bool request = next is "Спасибо" or "Благодарю" or "Давай" or "Давайте" or "Проверь" or "Уточни" or "Найди"
            or "Посмотри" or "Напиши" or "Подскажи" or "Скажи" or "Сделай" or "Помоги" or "Привет" or "Здравствуйте";
        bool subject = next is "Я" or "Мы" or "Он" or "Она" or "Они" or "Ты" or "Это" or "Мне" or "Нам";
        if (!request && !subject && next is not ("Потом" or "Теперь" or "Затем" or "Далее" or "Сначала" or "Дальше"
            or "Сейчас" or "Почему" or "Зачем" or "Как" or "Что" or "Можешь" or "Сможешь" or "Можно"
            or "Нужно" or "Надо" or "Хочу" or "Кстати" or "Хорошо" or "Понял" or "Смотри" or "Есть")) return null;
        var words = text.ToLowerInvariant().Split(' ');
        if (words.Length is < 2 or > 31) return null;
        for (int i = 0; i < words.Length; i++) words[i] = words[i].TrimEnd(',', ':');
        string last = words[^1];
        if (Preposition(last) || Pronoun(last) || Request(last) || last is "и" or "а" or "но" or "или" or "если"
            or "что" or "чтобы" or "как" or "когда" or "не" or "так" or "ли" or "же" or "из" or "это" or "название"
            or "фраза" or "слово" or "слова" or "проект" or "книгу" or "текст" or "почти" or "вопрос" or "знаю"
            or "думаю" or "понимаю" or "сказал" or "например" or "мне" or "нам" or "тебе" or "вам") return null;
        bool idiom = words is ["привет", "как", "дела"] or ["как", "дела"] or ["всё" or "все", "готово"]
            or ["спасибо", "большое"] or ["большое", "спасибо"] or ["доброе", "утро"] or ["добрый", "день" or "вечер"];
        bool joint = scores.Length == words.Length + 1;
        var score = joint ? scores[^2] : default;
        float boundary = score.Period + score.Question + score.Exclamation;
        if (!idiom && (!joint || next is "Как" or "Что" || score.Comma >= .32f ||
            boundary <= Math.Max(score.Plain, Math.Max(score.Dash, score.Colon)) ||
            boundary < (request ? .22f : subject ? .38f : .59f)))
            return null;
        return EndMark(text, words, score, clipped: false);
    }

    internal static char ReviewEnd(string text, MarkScores score)
    {
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return '.';
        for (int i = 0; i < words.Length; i++) words[i] = words[i].TrimEnd(',', ':');
        return EndMark(text, words, score, clipped: false);
    }

    private static char EndMark(string text, string[] words, MarkScores score, bool clipped)
    {
        string a = words[0], b = words[1];
        int comma = text.LastIndexOf(',');
        if (comma >= 0 && comma + 2 < text.Length)
        {
            var tail = text[(comma + 2)..].ToLowerInvariant();
            if (tail is "неизвестно" or "неясно" or "непонятно" or "не знаю" or "я не знаю" or "я не понимаю"
                or "сложно сказать" or "я уже забыл" || tail.EndsWith(" неизвестно", StringComparison.Ordinal) ||
                tail.EndsWith(" непонятно", StringComparison.Ordinal) || tail.EndsWith(" неясно", StringComparison.Ordinal) ||
                tail.StartsWith("никто ", StringComparison.Ordinal) && tail.EndsWith(" не знает", StringComparison.Ordinal))
                return '.';
        }
        if (!clipped)
        {
            if (a == "чем" && Array.IndexOf(words, "тем", 2) >= 2 ||
                a == "кто" && Array.FindIndex(words, 2, t => t is "тот" or "тому" or "того") >= 2 ||
                a == "когда" && words.Contains("тогда") ||
                a is "сколько" or "кто" or "где" or "куда" or "как" && b == "бы" && words.Contains("ни")) return '.';
            if (a is "спасибо" or "благодарю" && b is "большое" or "огромное" or "тебя" ||
                a is "большое" or "огромное" && b == "спасибо") return '!';
            if (Request(a) || a is "предлагаю" or "давай" or "давайте" or "надо" or "хочу" or "интересно" ||
                a == "я" && b is "думаю" or "знаю" or "вижу" or "понимаю" or "хочу" ||
                a == "пожалуйста" && Request(b)) return '.';
            if (a is "кто" or "почему" or "где" or "куда" or "зачем" or "сколько" or "откуда" or "какой"
                or "какая" or "какие" or "какое" or "чем" or "насколько" or "разве" or "неужели") return '?';
            if (a == "как" && b is not ("только" or "обычно" or "всегда" or "будто" or "раз" or "минимум"
                or "правило" or "же" or "говорится" or "известно" or "видно" or "хорошо" or "прекрасно")
                && !(b == "я" && words.Length > 2 && words[2] is "понимаю" or "понял" or "поняла" or "сказал" or "говорил")) return '?';
            if (a == "что" && b is not ("касается" or "ж" or "бы" or "за" or "то" or "ни")) return '?';
            if (a == "что" && b == "за" && words.Length >= 3 &&
                (words[2] is "файл" or "папка" or "программа" or "ошибка" or "сайт" or "документ" or "версия" or "проект"
                    || words.Length > 3 && Pronoun(words[3]))) return '?';
            if (b == "ли" || a is "можешь" or "можете" or "сможешь" or "сможете" or "хочешь" or "хотите"
                || a == "можно" && b is "мне" or "нам" || a == "когда" && !Pronoun(b) && words.Length <= 5)
                return '?';
            if (a is "а" or "ну" && b is "почему" or "сколько" or "как" or "где" or "можно" or "когда" or "что") return '?';
            if (a is "привет" or "здравствуйте" or "здравствуй" && b is "как" or "что" or "почему" ||
                a is "могу" or "могла" or "мог" && b == "я" || a == "можем" && b == "мы" ||
                a is "ты" or "вы" && b is "можешь" or "можете" or "сможешь" or "сможете" or "хочешь" or "хотите" ||
                a == "не" && b is "могли" or "мог" or "могла" or "подскажешь" or "подскажете" ||
                a is "есть" or "будет" && b == "ли") return '?';
            if (a is "когда" or "пока" && Pronoun(b) && words.Length >= 5 && score.Question < .66f) return '.';
        }
        if (score.Question >= (a is "ты" or "вы" or "а" or "ну" ? .33f : .55f)) return '?';
        return score.Exclamation >= .83f ? '!' : '.';
    }
}
