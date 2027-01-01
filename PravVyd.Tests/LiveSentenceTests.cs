using PravVyd.Infrastructure;
using PravVyd.Settings;
using System.Text.Json;

internal static class LiveSentenceTests
{
    internal static void Run(WordDictionary dictionary, Action<bool, string> expect)
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{"Writing":2}""")!;
        expect(old.Writing == WritingMode.Extended && old.LiveSentences, "прежние настройки включают помощь на лету");
        old.LiveSentences = false;
        expect(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old)) is
            { Writing: WritingMode.Extended, LiveSentences: false }, "выбор сохраняется после перезапуска");
        int[] field = [6, 1];
        using var writer = new WritingAssistant(dictionary, WritingMode.Extended)
            { CapitalizeAfterStop = true, LiveSentences = true };

        // Тот же порядок вызовов, что в службе при обычном пробеле. Никакого вызова окна проверки.
        string Type(string source, bool caps = true)
        {
            writer.Clear();
            string text = "";
            foreach (var word in source.Split(' '))
            {
                text += word;
                if (writer.Plan(word, true, null, field, places: caps) is { } change)
                {
                    expect(text.EndsWith(change.Before, StringComparison.Ordinal), "only replace confirmed suffix");
                    if (change.Live)
                        expect(change.IsSafeLiveEdit, $"unsupported live edit [{change.Before}] -> [{change.After}]");
                    text = text[..^change.Before.Length] + change.After;
                    writer.Applied(change.After, true, field, writer.Clipped);
                }
                else writer.Remember(word, true, field);
                text += " ";
            }
            return text.TrimEnd();
        }

        void Compose(string source, string expected)
        {
            var actual = Type(source);
            expect(actual == expected, $"связный набор [{source}] -> [{actual}] ожидалось [{expected}]");
        }
        Compose("Привет как дела я уже дома", "Привет, как дела? Я уже дома");
        Compose("Всё готово давай проверим", "Всё готово. Давай проверим");
        Compose("Я всё проверил ошибок нет давай отправим отчёт", "Я всё проверил. Ошибок нет. Давай отправим отчёт");
        Compose("Сначала открой файл потом нажми кнопку затем сохрани изменения",
            "Сначала открой файл. Потом нажми кнопку. Затем сохрани изменения");
        Compose("Я думаю что всё получится давай попробуем", "Я думаю, что всё получится. Давай попробуем");
        Compose("Ты где я уже приехал", "Ты где? Я уже приехал");
        Compose("Как думаешь у нас получится я думаю что да", "Как думаешь, у нас получится? Я думаю, что да");
        Compose("Я уже дома что будем делать дальше", "Я уже дома. Что будем делать дальше");
        Compose("Я не знаю почему он не отвечает может быть он занят", "Я не знаю, почему он не отвечает. Может быть, он занят");
        Compose("Мы закончили работу теперь можно отдыхать", "Мы закончили работу. Теперь можно отдыхать");
        Compose("Спасибо большое теперь всё работает", "Спасибо большое! Теперь всё работает");
        Compose("У меня есть идея давай обсудим", "У меня есть идея. Давай обсудим");
        Compose("Проверь пожалуйста всё ли работает если да то пришли результат",
            "Проверь, пожалуйста, всё ли работает. Если да, то пришли результат");
        Compose("Когда закончишь напиши мне пожалуйста", "Когда закончишь, напиши мне, пожалуйста");
        Compose("Он сказал у них уже всё работает", "Он сказал, что у них уже всё работает");
        Compose("Здесь почти все через приложение делается", "Здесь почти всё делается через приложение");
        Compose("Можно выбрать город указать дату и оплатить заказ", "Можно выбрать город, указать дату и оплатить заказ");
        Compose("Всё работает спасибо большое", "Всё работает. Спасибо большое");
        Compose("Спасибо за ответ теперь можно продолжить", "Спасибо за ответ! Теперь можно продолжить");
        Compose("Добрый вечер подскажите пожалуйста когда будет готов заказ",
            "Добрый вечер! Подскажите, пожалуйста, когда будет готов заказ");
        Compose("У меня есть вопрос ты можешь помочь", "У меня есть вопрос. Ты можешь помочь");
        Compose("Ты уже закончил работу если да напиши мне", "Ты уже закончил работу? Если да, напиши мне");
        Compose("Теперь и мне понятно что будем делать завтра", "Теперь и мне понятно, что будем делать завтра");
        Compose("Привет как у тебя дела я уже на месте", "Привет, как у тебя дела? Я уже на месте");
        Compose("Мы хотим что бы это работало пока я печатаю", "Мы хотим, чтобы это работало, пока я печатаю");
        Compose("Я уже на месте ты где", "Я уже на месте. Ты где");
        Compose("Я хочу сказать спасибо большое за помощь", "Я хочу сказать спасибо большое за помощь");
        Compose("Мы уже закончили давайте обсудим что делать дальше",
            "Мы уже закончили. Давайте обсудим, что делать дальше");
        Compose("Всё получилось можешь посмотреть что ещё можно улучшить",
            "Всё получилось. Можешь посмотреть, что ещё можно улучшить");
        Compose("Цитата: \"ну давай будем проверим потом\" давай будем проверим",
            "Цитата: \"ну давай будем проверим потом\" давай проверим");
        Compose("Тут «фраза (мне нужно надо проверить сейчас) всё готово давай проверим завтра»",
            "Тут «фраза (мне нужно надо проверить сейчас) всё готово давай проверим завтра»");
        Compose("Нужно получить разрешение опубликовать запись", "Нужно получить разрешение опубликовать запись");
        Compose("Требуется получить право зарегистрироваться в системе", "Требуется получить право зарегистрироваться в системе");
        Compose("Я хочу вызвать мастера настроить роутер", "Я хочу вызвать мастера настроить роутер");
        Compose("Нужно отправить сотрудника оформить документы", "Нужно отправить сотрудника оформить документы");
        Compose("Жаль((( давай будем проверим", "Жаль((( давай проверим");
        Compose("Жаль ((( давай будем проверим", "Жаль ((( давай проверим");
        writer.Remember("\"слова", true, field);
        writer.Clear(keepLiteral: true);
        expect(writer.InLiteral && !writer.NeedsPreview, "пауза внутри цитаты не включает анализ");
        writer.Remember("пока", true, null);
        expect(writer.InLiteral, "короткое слово с запоздавшей проверкой не обрывает цитату");
        writer.Remember("внутри\"", true, field);
        expect(!writer.InLiteral && !writer.HasContext, "выход из цитаты не оставляет её текст в контексте");
        writer.Remember("\"слова", true, field);
        writer.Clear();
        expect(!writer.InLiteral, "смена поля завершает цитату");
        void Erase(int characters)
        {
            for (int i = 0; i < characters; i++)
            {
                writer.LiteralBackspace();
                writer.Clear(keepLiteral: true);
            }
        }
        writer.Remember("\"цитата\"", true, field);
        Erase(2);
        expect(writer.InLiteral, "Backspace вернул открытое состояние цитаты");
        writer.LiteralSpace();
        writer.Remember("(вставка", true, field);
        Erase("(вставка ".Length);
        writer.Remember("слова\"", true, field);
        expect(!writer.InLiteral, "удалённая скобка не блокирует закрытие кавычки");
        writer.Remember("\"", true, field);
        Erase(2);
        expect(!writer.InLiteral, "Backspace стёр последнюю открывающую кавычку");
        writer.Remember("\"", true, field);
        var overflow = new AutoLayoutWord(dictionary);
        for (int i = 0; i < 41; i++) overflow.Append('F', false, false);
        expect(overflow.Original(true) is null, "слишком длинное слово не разбирается");
        writer.LiteralSpace(overflow.Length);
        Erase(2);
        expect(writer.InLiteral, "Backspace после длинного слова не удалил кавычку");
        Erase(42);
        expect(!writer.InLiteral, "полное удаление длинного слова и кавычки");
        writer.Remember("Он сказал у меня уже всё", true, field, restart: true);
        expect(writer.Plan("работает", true, null, field, checkSpace: true) is not { Live: true },
            "не меняем лицо в косвенной речи ради сокращения");
        var personalFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(personalFile, "давай");
            using var withWords = new WritingAssistant(new WordDictionary(personalFile), WritingMode.Extended)
                { CapitalizeAfterStop = true, LiveSentences = true };
            withWords.Remember("Всё готово давай", true, field, restart: true);
            expect(withWords.Plan("проверим", true, null, field) is not { Live: true },
                "защищённое слово нельзя переписывать заглавной");
        }
        finally { File.Delete(personalFile); }
        var scores = new MarkScores[5];
        scores[2] = new(.06f, 0, 0, 0, .36f, 0, .58f);
        expect(RussianSentences.Boundary("Это правило всегда можно проверить", scores, false, true) is null,
            "отсутствие знака вероятнее точки");
        scores[2] = new(.03f, 0, 0, 0, .76f, 0, .21f);
        expect(RussianSentences.Boundary("Мы обсудили поездку давай созвонимся", scores, false, true)
            == "Мы обсудили поездку. Давай созвонимся", "распознаём новые фразы по прогнозу");
        expect(RussianSentences.Boundary("Мы обсудили поездку давай созвонимся", scores[..4], false, true) is null,
            "прогноз не видел двух слов справа");
        expect(RussianSentences.Boundary("Мы обсудили поездку давай созвонимся", scores, true, true) is null,
            "не знаем, с чего началась фраза");
        scores[2] = new(.21f, .08f, .06f, 0, .36f, 0, .29f);
        expect(RussianSentences.Boundary("Мы обсудили поездку давай созвонимся", scores, false, true) is null,
            "слабого прогноза знака недостаточно");
        scores[3] = scores[3] with { InitialCapital = .74f };
        const string left = "Мы обсудили поездку";
        expect(RussianSentences.Boundary(left + " давай созвонимся", scores, false, true) is null,
            "не навязываем точку вместо возможной запятой при непрерывном вводе");
        expect(RussianSentences.Boundary(left + " давай созвонимся", scores, false, true, left.Length)
            == "Мы обсудили поездку. Давай созвонимся", "пауза, знак и регистр подтверждают друг друга");
        expect(RussianSentences.Boundary(left + " давай созвонимся", [], false, true, left.Length) is null,
            "пауза не заменяет прогноз");
        scores[2] = new(.01f, 0, 0, 0, .91f, 0, .08f);
        expect(RussianSentences.Boundary("Я хочу сказать спасибо большое", scores, false, true) is null,
            "цельное выражение сильнее прогноза");
        writer.Remember("Ты", true, field, restart: true);
        expect(writer.Plan("хочет", true, null, field) is null, "do not extend a word in an unknown-capacity field");
        expect(writer.Plan("хочет", true, null, field, canCheckLimit: true) is
            { After: "Ты хочешь", ExpandWord: true, IsSafeLiveEdit: true } extended &&
            extended.Replacement(extended.Start, false) == (1, "шь", 0, (char?)null), "bounded longer verb with known capacity");
        expect(!Type("Всё готово давай попробуем", false).Contains("Давай"), "do not assume a field accepts capitals");
        writer.Remember("Всё готово", true, field, restart: true);
        expect(writer.Plan("давай", true, "direct", field) is null, "layout has priority");
        expect(writer.Plan("давай", true, null, [2, 3]) is not { Live: true }, "same field required");
        writer.LiveSentences = false;
        expect(!Type("Всё готово давай проверим").Contains(". Давай"), "style toggle disables live split");
        writer.LiveSentences = true;
        writer.Mode = WritingMode.Economy;
        expect(!Type("Всё готово давай проверим").Contains(". Давай"), "economy keeps previous behavior");
        writer.Mode = WritingMode.Extended;
        writer.CapitalizeAfterStop = false;
        expect(!Type("Всё готово давай проверим").Contains("Давай"), "respect disabled auto capitals");
        writer.CapitalizeAfterStop = true;
        foreach (var source in new[] {
            "Я знаю как дела у друзей", "Расскажи как дела у него", "Скажи где я могу купить телефон",
            "Когда всё готово давай начинать", "Если всё получится давай созвонимся",
            "Пока я работаю ты отдыхаешь", "Я не знаю что делать дальше", "Я спросил у них есть ли билеты",
            "Я хочу сказать спасибо большое", "Передай ему спасибо большое за помощь", "Надпись спасибо большое",
            "Скажи мне что мы делаем дальше", "Я уже дома и теперь могу работать",
            "Сначала купи билет в кино а потом забронируй столик", "Я хочу купить билет чтобы поехать домой",
            "Мне надо пойти купить хлеб", "Она решила попробовать заказать ужин", "Она спросила у них дорогу",
            "Мы с ним уже дома были", "Я дома теперь работаю", "Я знаю где я был вчера",
            "Сегодня всё хорошо если ты рядом", "Кто сказал что всё готово давай разберёмся",
            "Ты уже дома или в дороге", "Пришли мне файл когда закончишь",
            "Слово давай звучит слишком часто", "Открой файл Давай начнём", "Я хочу узнать как дела",
            "Команда сначала открой файл потом нажми кнопку", "Мы написали что завтра придём",
            "Меня интересует как дела у вас", "Я думаю о том что будем делать дальше",
            "Теперь и мне понятно что будем делать завтра", "Вы готовы теперь всё объяснить",
            "Мне понятно как дела обстоят на самом деле", "Открой файл Давай проверим", "Покажи проект Спасибо большое" })
        {
            string current = "";
            foreach (var word in source.Split(' '))
            {
                current += (current.Length == 0 ? "" : " ") + word;
                expect(RussianSentences.Boundary(current, [], false, true) is null, $"ложная граница [{current}]");
            }
        }
    }
}
