using PravVyd.Infrastructure;

internal static class FluencyTests
{
    public static void Run(Action<bool, string> expect)
    {
        void Check(string source, string? expected, bool clipped = false)
        {
            var actual = RussianFluency.Correct(source, clipped);
            expect(actual == expected,
                $"Строй фразы [{source}]: ожидалось [{expected}], получено [{actual}]");
        }

        void PreservesPrefixes(string source, bool clipped = false)
        {
            foreach (var prefix in Prefixes(source))
                Check(prefix, null, clipped);
        }

        void RepairsFrom(string source, string before, string after, string witness, bool clipped = false)
        {
            var readyAt = source.IndexOf(witness, StringComparison.Ordinal) + witness.Length;
            foreach (var prefix in Prefixes(source))
                Check(prefix, prefix.Length < readyAt ? null : prefix.Replace(before, after, StringComparison.Ordinal), clipped);
            Check(source.Replace(before, after, StringComparison.Ordinal), null, clipped);
        }

        RepairsFrom("давай будем проверим настройки ещё раз.", " будем", "", "проверим");
        RepairsFrom("Давайте будем посмотрим, что получилось.", " будем", "", "посмотрим");
        RepairsFrom("нам нужно надо отправить письмо.", " надо", "", "отправить");
        RepairsFrom("мне надо нужно уточнить время.", " нужно", "", "уточнить");
        RepairsFrom("теперь давай будем проверим запрос", " будем", "", "проверим", clipped: true);
        Check("ДАВАЙ БУДЕМ ПОПРОБУЕМ", "ДАВАЙ ПОПРОБУЕМ");
        PreservesPrefixes("давай будем проверим", clipped: true);
        PreservesPrefixes("давай будем проверять всё вместе.");
        PreservesPrefixes("давай будем готовы к восьми.");
        PreservesPrefixes("давай будем, попробуем договориться.");
        PreservesPrefixes("мне нужно надо мной перестать смеяться.");
        PreservesPrefixes("не нужно надо проверить.");
        PreservesPrefixes("нам нужно будет проверить вход.");
        PreservesPrefixes("давай БуДЕМ посмотрим");

        RepairsFrom("для того для того чтобы он понял.", "того для того", "того", " он");
        RepairsFrom("после того после того, как вы закончите.", "того после того", "того", " вы");
        RepairsFrom("перед тем перед тем как мы выйдем.", "тем перед тем", "тем", " мы");
        RepairsFrom("из-за того из-за того что мы торопились.", "того из-за того", "того", " мы");
        PreservesPrefixes("для того чтобы понять, для того чтобы объяснить.");
        PreservesPrefixes("это не для того для того чтобы мы спорили.");
        PreservesPrefixes("он и так всё знает, он и так всё знает.");

        RepairsFrom("мы сомневаемся о том, что успеем.", "о том", "в том", "успеем");
        RepairsFrom("смысл заключается о том чтобы помочь.", "о том", "в том", "помочь");
        RepairsFrom("это связано о том, что возникла ошибка.", "о том", "с тем", "возникла");
        RepairsFrom("я рассчитываю о том что это сработает.", "о том", "на то", " это");
        RepairsFrom("объясни мне о том, как система работает.", " о том", "", "система");
        RepairsFrom("объясните о том почему это случилось.", " о том", "", " это");
        RepairsFrom("я уверен о том, что встреча состоится.", " о том", "", "встреча");
        RepairsFrom("я не уверен о том, что уеду.", " о том", "", "уеду");
        PreservesPrefixes("расскажи мне о том, как здесь всё устроено.");
        PreservesPrefixes("Объясни мне о том как будто ничего не случилось.");
        PreservesPrefixes("Объясни о том как следует.");
        PreservesPrefixes("Объясни о том когда тебе удобно.");
        PreservesPrefixes("мы не сомневаемся в том, что всё в порядке.");
        PreservesPrefixes("я не уверен в том, что справлюсь.");
        PreservesPrefixes("он опирался на то, что было известно.");
        PreservesPrefixes("они думали о том же, что и мы.");

        RepairsFrom("они шли на встречу друг другу.", "на встречу", "навстречу", "другу");
        RepairsFrom("мы шли на встречу ветру по дороге.", "на встречу", "навстречу", "ветру");
        PreservesPrefixes("мы шли на встречу с коллегами.");
        PreservesPrefixes("он отправился на встречу с другом.");
        PreservesPrefixes("он поспешил на встречу ему назначенную.");
        RepairsFrom("я опоздал по тому что поезд задержался.", "по тому", "потому", "поезд");
        RepairsFrom("мы задержались, по тому что пришёл ответ.", "по тому", "потому", "пришёл");
        PreservesPrefixes("судя по тому что мы видели, всё хорошо.");
        PreservesPrefixes("он догадался по тому, что случилось.");
        RepairsFrom("из за того, что он приехал позже, всё сдвинулось.", "из за", "из-за", " он");
        Check("Из за того что он забыл", "Из-за того что он забыл");
        PreservesPrefixes("из За того, что приехали");

        RepairsFrom("я хотел бы, что бы он позвонил позже.", "что бы", "чтобы", "позвонил");
        RepairsFrom("мы хотим, чтобы бы они приехали раньше.", "чтобы бы", "чтобы", "приехали");
        PreservesPrefixes("Я хотел бы, что бы он ни решил, оставить всё как есть.");
        PreservesPrefixes("Скажи, что бы он выбрал в другой ситуации.");
        PreservesPrefixes("Я хотел бы узнать, что бы он ответил.");
        PreservesPrefixes("я хотел бы чтобы она позвонила.");

        PreservesPrefixes("Он процитировал «давай будем проверим» дословно.");
        PreservesPrefixes("Он оставил текст (мне нужно надо уточнить) для примера.");
        PreservesPrefixes("В тесте строка `из за того что он`.");
        PreservesPrefixes("давай будем проверим»", clipped: true);
        Check("Он сказал «да». Давай будем проверим.", "Он сказал «да». Давай проверим.");
        PreservesPrefixes("проверим результат пусть он пока здесь полежит");
        PreservesPrefixes("вчера я поэтому вечером не пришёл");
        PreservesPrefixes("мне нужно надо мной поменять лампу");
        PreservesPrefixes("В конфиге `OPTS` задаётся в строке 12.");
        PreservesPrefixes("как получилось, так получилось.");

        Check("сомневаюсь о том, что успеем, давай будем проверим",
            "сомневаюсь о том, что успеем, давай проверим");
        const string shortEdit = "давай будем проверим ";
        var exactTail = new string('а', 55 - shortEdit.Length);
        Check(shortEdit + exactTail, "давай проверим " + exactTail);
        Check(shortEdit + exactTail + "а", null);
        Check(shortEdit + new string('а', 266 - shortEdit.Length), null);
        Check(string.Join(' ', Enumerable.Repeat("и", 33)) + " давай будем проверим", null);
    }

    private static IEnumerable<string> Prefixes(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (text[i] == ' ')
                yield return text[..i];
        yield return text;
    }
}
