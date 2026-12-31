using PravVyd.Infrastructure;

internal static class TextReviewTests
{
    public static void Run(WordDictionary dictionary, Action<bool, string> expect)
    {
        var review = new RussianTextReview(dictionary, true);
        var basic = new RussianTextReview(dictionary, false);

        void Check(string before, string after, bool complete = true, bool light = false)
        {
            var output = (light ? basic : review).Check(before, complete);
            expect(output == after, $"preview [{before}] -> [{output}], expected [{after}]");
            var ranges = ReviewHighlights.Ranges(before, output).ToArray();
            expect(string.Concat(ranges.Select(r => output.Substring(r.Start, r.Length))) == output &&
                ranges.Any(r => r.Changed) == (output != before), "literal preview and highlighting");
        }
        Check("", "");
        Check("   \t\r\n", "   \t\r\n");
        Check("ты хочет узнать почему приложение не работает", "Ты хочешь узнать, почему приложение не работает?");
        Check("ты хочет узнать почему приложение не работает", "ты хочешь узнать, почему приложение не работает", false);
        Check("я думаю что он прав. мы должен это проверить", "Я думаю, что он прав. Мы должны это проверить.");
        Check("я хочу учится\r\nпривет как дела", "Я хочу учиться.\r\nПривет, как дела?");
        Check("он учиться", "Он учится.");
        Check("он учиться пришёл", "Он учиться пришёл.");
        Check("я знаю  что ты придёшь", "Я знаю,  что ты придёшь.");
        Check("я знаю\tчто\tты придёшь", "Я знаю,\tчто\tты придёшь.");
        Check("я знаю\u00a0что ты придёшь", "Я знаю,\u00a0что ты придёшь.");
        Check("я хочу учится какой  нибудь профессии", "Я хочу учиться какой-нибудь профессии.");
        Check("В 2024 г. мы получили ответ.", "В 2024 г. мы получили ответ.");
        Check("В 2024 г. мы получили ответ", "В 2024 г. мы получили ответ.");
        Check("Отчёт за 2024 год готов", "Отчёт за 2024 год готов.");
        Check("Почему за 3 дня ничего не поменялось", "Почему за 3 дня ничего не поменялось?");
        Check("При температуре −5 градусов снег не тает", "При температуре −5 градусов снег не тает.");
        Check("Температура 2,5 градуса держится весь день", "Температура 2,5 градуса держится весь день.");
        Check("мы переехали в 2024  \r\n", "Мы переехали в 2024.  \r\n");
        Check("Почему осталось только 2,5", "Почему осталось только 2,5?", light: true);
        Check("Почему осталось только 2,5", "Почему осталось только 2,5", false);
        Check("Ставка выросла на 12.5%", "Ставка выросла на 12.5%.");
        Check("Срок от -3 до +5", "Срок от -3 до +5.");
        Check("Ставка выросла на 2,5.", "Ставка выросла на 2,5.");
        Check("Проверь номер версии 2.5.1", "Проверь номер версии 2.5.1");
        Check("Нужен доступ к https://example.org/42", "Нужен доступ к https://example.org/42");
        Check("Значение поля 2,", "Значение поля 2,");
        Check("12.5%\n-4\r\n2 + 2", "12.5%\n-4\r\n2 + 2");
        Check("Я считаю всё вручную.", "Я считаю всё вручную.");
        Check("Мы считаем это важным.", "Мы считаем это важным.");
        Check("Улица им. первого космонавта.", "Улица им. первого космонавта.");
        Check("  я знаю что придёшь  \n\tспасибо большое\t", "  Я знаю, что придёшь.  \n\tСпасибо большое!\t");
        Check("Привет как дела Я думаю что это работает", "Привет, как дела? Я думаю, что это работает.");
        Check("Как дела? Спасибо большое!", "Как дела? Спасибо большое!");
        Check("Код <b>тест</b> https://example.org/file", "Код <b>тест</b> https://example.org/file");
        Check("admin@example.org\r\na_b/тест\t12345\nC:\\temp\\test.cs", "admin@example.org\r\na_b/тест\t12345\nC:\\temp\\test.cs");
        Check("Hello, world!\n🙂 + OK", "Hello, world!\n🙂 + OK");
        Check("один", "один");
        Check("как дела? отлично. спасибо", "Как дела? Отлично. Спасибо");
        Check("они используют wechat но мы пока нет.", "Они используют WeChat, но мы пока нет.");
        Check("она пишет в wechat.", "Она пишет в WeChat.");
        Check("проверь файл wechat.exe", "Проверь файл wechat.exe");
        Check("В терминале открой wechat --help", "В терминале открой wechat --help");
        Check("Подруга сейчас учиться в Китае не хочет.", "Подруга сейчас учиться в Китае не хочет.");
        Check("Подруга учиться в Китае, по её словам, пока не хочет.", "Подруга учиться в Китае, по её словам, пока не хочет.");
        Check("Документы нужны 15 янв. следующего года.", "Документы нужны 15 янв. следующего года.");
        Check("До 20 февр. текущего года.", "До 20 февр. текущего года.");
        Check("подруга сейчас учиться в китае не хочет", "Подруга сейчас учиться в Китае не хочет.");
        Check("вызов wechat тест", "вызов wechat тест", false);
        Check("подруга сейчас учиться в китае. потом поедет в москву",
            "Подруга сейчас учится в Китае. Потом поедет в Москву.");
        Check("По идее мы можем посмотреть, как всё устроено и улучшить приложение.",
            "По идее, мы можем посмотреть, как всё устроено, и улучшить приложение.", false, light: true);
        expect(LocalStyleEditor.Acceptable("давай в 18:30 если удобно", "Давай в 18:30, если удобно."), "style preserves time");
        expect(LocalStyleEditor.Acceptable("не меняй ссылку https://example.org/11", "Не меняй ссылку https://example.org/11."), "style preserves url");
        expect(!LocalStyleEditor.Acceptable("Напиши в 19:30", "Напиши в 19:00."), "style rejects changed number");
        expect(!LocalStyleEditor.Acceptable("Сейчас −2", "Сейчас 2."), "style rejects changed sign");
        expect(!LocalStyleEditor.Acceptable("Скидка 20%", "Скидка 20."), "style rejects lost percent");
        expect(!LocalStyleEditor.Acceptable("см. https://example.org/a", "См. https://example.org/b."), "style rejects changed link");
        expect(!LocalStyleEditor.Acceptable("см. https://example.org/X_(Y)", "См. https://example.org/X_(Y"), "url preserves parenthesis");
        expect(!LocalStyleEditor.Acceptable("см. https://example.org/X!", "См. https://example.org/X"), "url preserves punctuation");
        expect(!LocalStyleEditor.Acceptable("см. <https://example.org/d.>", "См. <https://example.org/d>"), "quoted url preserves full stop");
        expect(!LocalStyleEditor.Acceptable("встречи в 15:00 и в 18:00", "Встречи в 18:00 и в 15:00."), "times retain order");
        expect(!LocalStyleEditor.Acceptable("ничего не меняй", "Поменяй всё."), "style preserves negatives");
        expect(!LocalStyleEditor.Acceptable("пока не публикуй", "Пока публикуй."), "style rejects lost negation");
        expect(!LocalStyleEditor.Acceptable("готово", "Не готово."), "style rejects added negation");
        expect(!LocalStyleEditor.Acceptable("привет", "<think>привет"), "style rejects unfinished output");
        Check("есть ощущение что программа не раотает", "Есть ощущение, что программа не работает.");
        Check("Пока не ставиться, проверю позже", "Пока не ставится, проверю позже.");
        Check("где то запятые есть но не везде", "Где-то запятые есть, но не везде.");
        Check("где то письмо которое жду", "Где то письмо, которое жду?");
        Check("сколько это стоит", "Сколько это стоит?", light: true);
        Check("мы хотим знать что произошло", "Мы хотим знать, что произошло.");
        Check("сделай так как я хочу", "Сделай так, как я хочу.", light: true);
        Check("мы должны написать какой нибудь текст", "Мы должны написать какой-нибудь текст.");
        Check("Всё готово Спасибо большое", "Всё готово. Спасибо большое!");
        var longPhrase = string.Concat(Enumerable.Repeat("обычный текст ", 53));
        Check(longPhrase + "я хочу учится", "О" + longPhrase[1..] + "я хочу учиться.", light: true);
        Check("почему " + longPhrase + "оказался тут", "Почему " + longPhrase + "оказался тут?", light: true);
        Check("я знаю что " + longPhrase + "в конце я думаю что ты прав",
            "Я знаю, что " + longPhrase + "в конце я думаю, что ты прав.", light: true);
        var signs = ReviewHighlights.Ranges("Да🙂 хорошо", "Да🙂, хорошо").ToArray();
        expect(signs.Any(s => s.Changed && s.Start == 4 && s.Length == 1), "highlight inserted comma after emoji");
        expect(!review.ModelFailed, "model loaded during review");
        try
        {
            review.Check(new string('а', RussianTextReview.MaxLength + 1), false);
            expect(false, "oversize input must not be truncated");
        }
        catch (ArgumentOutOfRangeException) { expect(true, "oversize input retained in editor"); }
        try
        {
            review.Check("проверка отменена", true, new CancellationToken(canceled: true));
            expect(false, "stale review must stop");
        }
        catch (OperationCanceledException) { expect(true, "canceled review"); }
    }
}
