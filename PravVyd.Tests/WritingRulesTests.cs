using PravVyd.Infrastructure;

internal static class WritingRulesTests
{
    public static void Run(Action<bool, string> expect)
    {
        void Check(string source, string? expected, bool extended = false)
        {
            var actual = RussianWritingRules.Correct(source, extended);
            expect(actual == expected,
                $"Правописание ({(extended ? "расширенный" : "основной")}) [{source}]: ожидалось [{expected}], получено [{actual}]");
        }

        Check("Здраствуйте!", "Здравствуйте!");
        Check("весь вечер бешенное", "весь вечер бешеное");
        Check("БЕШЕННОЕ?!", "БЕШЕНОЕ?!");
        Check("бЕшенное", null);
        Check("Пожалуста,", "Пожалуйста,");
        Check("ВРЯДЛИ", "ВРЯД ЛИ");
        Check("Мне незнаю", "Мне не знаю");
        Check("бешенное слово", null);
        Check("это агенство", null);
        Check("это агенство", "это агентство", extended: true);
        Check("в кампании", null, extended: true);
        Check("привет мир com", null, extended: true);

        Check("я хочу учится", "я хочу учиться");
        Check("я хочу учится!", "я хочу учиться!");
        Check("Я ХОЧУ УЧИТСЯ!", "Я ХОЧУ УЧИТЬСЯ!");
        Check("Он может учится", "Он может учиться");
        Check("нужно старается", "нужно стараться");
        Check("будем встречаеться", "будем встречаться");
        Check("они должны вернутся", "они должны вернуться");
        Check("он учиться.", "он учится.");
        Check("они вернуться?", "они вернутся?");
        Check("Мне кажеться", "Мне кажется");
        Check("он учиться пришёл", null);
        Check("они вернутся", null);
        Check("они любят кататься", null);
        Check("он пытается", null);
        Check("Он может, учится", null);

        Check("я думаю что это", "я думаю, что это");
        Check("я знаю что завтра", "я знаю, что завтра");
        Check("знаю что делать", "знаю, что делать");
        Check("дело в том что", "дело в том, что");
        Check("я рад что", "я рад, что");
        Check("я думаю что интерестно", "я думаю, что интересно");
        Check("хочу чтобы", "хочу, чтобы");
        Check("Может мы", "Может, мы");
        Check("Может быть", null);
        Check("Может она прийти?", null);
        Check("он ушёл потому что", "он ушёл, потому что");
        Check("это произошло именно потому что", "это произошло именно потому, что");
        Check("он не пришёл не потому что", "он не пришёл не потому, что");
        Check("Потому что", null);
        Check("А потому что", null);
        Check("он ушёл, потому что", null);
        Check("Я приду но", "Я приду, но");
        Check("Я пойду а ты", "Я пойду, а ты");
        Check("Ну а ты", null);
        Check("Это витамин А", null);
        Check("Я думаю что угодно", null);
        Check("Он знает что к чему", null);
        Check("Он сказал что ли", null);
        Check("Я знаю, что делать", null);
        Check("Всё готово. Потому что", null);
        Check("Всё готово. Может мы", "Всё готово. Может, мы");

        Check("одно и тоже", null);
        Check("одно и тоже", "одно и то же", extended: true);
        Check("ОДНО И ТОЖЕ!", "ОДНО И ТО ЖЕ!", extended: true);
        Check("Это тоже самое.", "Это то же самое.", extended: true);
        Check("Она то же согласна", "Она тоже согласна", extended: true);
        Check("Я то же так думаю", "Я тоже так думаю", extended: true);
        Check("Он то же самое сказал", null, extended: true);
        Check("Он тоже самое важное запомнил", null, extended: true);
        Check("Я хочу что бы ты", null, extended: true);
        Check("Я хочу что бы ты пришёл", "Я хочу, чтобы ты пришёл", extended: true);
        Check("Я хочу, что бы ты пришёл", "Я хочу, чтобы ты пришёл", extended: true);
        Check("Я хотел, что бы ты", null, extended: true);
        Check("Я хотел, что бы ты ни", null, extended: true);
        Check("Я хотел, что бы ты об", null, extended: true);
        Check("Я хотел, что бы ты потом", null, extended: true);
        Check("Я хотел, что бы ты ни решил, сохранить дружбу", null, extended: true);
        Check("ЧТОБЫ ТЫ НИ ДЕЛАЛ", "ЧТО БЫ ТЫ НИ ДЕЛАЛ", extended: true);
        Check("Чтобы ни случилось", "Что бы ни случилось", extended: true);
        Check("Чтобы ты ни в чём", null, extended: true);
        Check("Скажи, что бы ты выбрал", null, extended: true);
        Check("Попросили, чтобы ни один", null, extended: true);
        Check("сделай чтобы", "сделай, чтобы", extended: true);
        Check("посмотри как работает", "посмотри, как работает", extended: true);
        Check("подскажи где искать", "подскажи, где искать", extended: true);
        Check("проверь что получилось", "проверь, что получилось", extended: true);
        Check("покажи как есть", null, extended: true);
        Check("скажи как можно быстрее", null, extended: true);
        Check("проверка которая поможет", "проверка, которая поможет", extended: true);
        Check("для которой нужен", null, extended: true);
        Check("приложение в котором ты", null, extended: true);
        Check("посмотри что то", null, extended: true);
        Check("Я его знаю как свои", null, extended: true);
        Check("Скажи как на", null, extended: true);
        Check("Концерт, во время которого мы", null, extended: true);
        Check("Поезд, благодаря которому мы", null, extended: true);
        Check("Скажи как настроить", "Скажи, как настроить", extended: true);
    }
}
