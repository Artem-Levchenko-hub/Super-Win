using PravVyd.Infrastructure;
using PravVyd.Settings;

internal static class SentenceTransitionTests
{
    internal static void Run(WordDictionary dictionary, Action<bool, string> expect)
    {
        int[] field = [3, 15];
        using var writer = new WritingAssistant(dictionary, WritingMode.Extended)
        {
            LiveSentences = true, CapitalizeAfterStop = true
        };
        writer.Remember("всё готово давай", true, field);
        var split = writer.Plan("проверим", true, null, field, places: false, checkSpace: true);
        expect(split is { Live: true, IsSafeLiveEdit: true, After: "всё готово. давай проверим" } e &&
            e.SentenceMark(e.Start), "в новом поле можно вставить знак, не заменяя букв");
        if (split is { } proposed)
        {
            var title = writer.TitleInEditor(proposed);
            expect(title.After == "всё готово. Давай проверим" && title.IsSafeLiveEdit &&
                title.SentenceStart(title.Start), "подтверждение редактора относится к одной заглавной");
            writer.CapitalizeAfterStop = false;
            expect(writer.TitleInEditor(proposed) == proposed, "не включать заглавную в обход настроек");
            writer.CapitalizeAfterStop = true;
        }

        writer.Remember("всё готово давай проверим", true, field, restart: true);
        expect(SpinWait.SpinUntil(() => writer.OnSpaceReleased(field, true) is
            { After: "всё готово. Давай проверим" }, 5000), "прогноз, готовый к отпусканию пробела");
        expect(writer.OnSpaceReleased([3, 16], true) == null, "отмена поздней правки в другом поле");
        writer.LiveSentences = false;
        expect(writer.OnSpaceReleased(field, true) == null, "отключение до отпускания пробела");
        writer.LiveSentences = true;
        writer.Mode = WritingMode.Economy;
        expect(writer.OnSpaceReleased(field, true) == null, "экономный режим пропускает повторный разбор");
        writer.Mode = WritingMode.Extended;
        writer.Clear();
        expect(writer.OnSpaceReleased(field, true) == null, "старый прогноз не переживает сброс контекста");

        // Одно и то же предложение с подтверждением разных участков соседними моделями.
        static string? Decide(string left, string right, int omit = 0, bool clipped = false)
        {
            var text = left + " " + right;
            int k = left.Split(' ').Length;
            var detail = new MarkScores[text.Split(' ').Length - omit];
            detail[k - 1] = new(.03f, 0, 0, 0, .78f, 0, .19f, Boundary: .94f);
            detail[k] = new(0, 0, 0, 0, 0, 0, 1, InitialCapital: .92f);
            return RussianSentences.Boundary(text, [], clipped, true, detail: detail);
        }

        expect(Decide("ветер стих", "выглянуло солнце") == "ветер стих. Выглянуло солнце",
            "модель распознаёт переход между фразами без заглавных");
        expect(Decide("ветер стих", "выглянуло солнце", 1) == null, "прогноз на одном слове ещё не подтверждён");
        expect(Decide("ветер стих", "выглянуло солнце", clipped: true) == null, "неполная короткая фраза");
        expect(Decide("ветер стих,", "выглянуло солнце") == null, "пользовательскую запятую сохраняем");
        expect(Decide("тебе удобно", "я перезвоню") == "тебе удобно? Я перезвоню",
            "короткий вопрос и новая реплика");
        foreach (var (before, after) in new[] {
            ("закрой окно", "прежде чем уходить"), ("напиши мне", "как только доедешь"),
            ("файл загрузки", "всё ещё пустой"), ("я задержался", "потому что опоздал"),
            ("если будет время", "посмотри настройки"), ("скажи мне", "который сейчас час"),
            ("отправь запрос", "даже если передумаешь"), ("не выходи", "до тех пор пока не сохраню"),
            ("давай проверим", "я сейчас подключён к сети или нет"),
            ("давай договоримся", "я сегодня работаю из дома"), ("давай посмотрим", "я сегодня смогу прийти или нет"),
            ("набери фразу я уже дома", "давай проверим"), ("можно спросить", "ты уже проверил"),
            ("мы ждали", "чтобы проверить ответ"), ("я не знаю", "когда всё закончится") })
        {
            expect(Decide(before, after) == null, $"связанная фраза [{before} {after}]");
        }

        const string direction = "давай проверим мы сейчас идём в нужном направлении или надо повернуть";
        var phrase = "";
        foreach (string word in direction.Split(' '))
        {
            phrase += (phrase.Length > 0 ? " " : "") + word;
            expect(RussianSentences.Boundary(phrase, [], false, true) is null,
                $"набор незавершённого вопроса [{phrase}]");
        }
        expect(Decide("давай проверим", "мы сейчас идём") == null, "предмет проверки не отделяется точкой");

        const string intro = "давай проверим";
        const string callback = "давай проверим Я сейчас жду твоего звонка";
        expect(RussianSentences.Boundary(callback, [], false, true, intro.Length) ==
            "давай проверим. Я сейчас жду твоего звонка", "явное начало ответа после паузы");
        expect(RussianSentences.Boundary(callback.ToLowerInvariant(), [], false, true, intro.Length) is null &&
            RussianSentences.Boundary(callback, [], false, true) is null &&
            RussianSentences.Boundary(direction, [], false, true, intro.Length) is null,
            "одной паузы или заглавной недостаточно для отделения предмета проверки");

        var fresh = new MarkScores[4];
        fresh[1] = new(.04f, 0, 0, 0, .3f, 0, .66f, Boundary: .18f);
        fresh[2] = fresh[2] with { InitialCapital = .8f };
        var early = new MarkScores[3];
        early[1] = new(.03f, 0, 0, 0, .78f, 0, .19f, Boundary: .9f);
        early[2] = early[2] with { InitialCapital = .92f };
        const string twoClauses = "ветер стих выглянуло солнце";
        expect(RussianSentences.Boundary(twoClauses, fresh, false, true, detail: early) is null &&
            RussianSentences.Boundary(twoClauses, early, false, true, detail: fresh) is null,
            "новое слово подтверждает только тот прогноз, который его видел");

        const string family = "OpenAI.Codex_2p2nqsd0c76g0";
        expect(!NativeMethods.HasPackageFamily(0, family) &&
            !NativeMethods.HasPackageFamily(Environment.ProcessId, "PravVyd.Tests.NotARealPackage"),
            "неизвестный владелец поля не подтверждает поддержку заглавных");

        CheckLateResults(expect);
        var folder = Directory.CreateTempSubdirectory("PravVydTests-");
        try
        {
            expect(SentenceProfile.Load(folder.FullName, false) is null, "нет профиля, работают общие правила");
            File.WriteAllBytes(Path.Combine(folder.FullName, SentenceProfile.FileName), [0, 1, 2, 3, 4]);
            expect(SentenceProfile.Load(folder.FullName, true) is null, "повреждённый профиль игнорируется");
            File.WriteAllBytes(Path.Combine(folder.FullName, SentenceProfile.WideName), "PVL1"u8.ToArray());
            using var failed = new PunctuationContext(folder.FullName, large: true);
            failed.Remember("проверяем новую модель");
            expect(SpinWait.SpinUntil(() => failed.Failed, 5000), "отказываемся от неподтверждённых весов");
            var fallback = new PunctuationModel(folder.FullName);
            expect(!fallback.Calibrated && fallback.Predict("привет как дела").Length == 3,
                "встроенная модель по-прежнему работает");
        }
        finally { folder.Delete(recursive: true); }
    }

    private static void CheckLateResults(Action<bool, string> expect)
    {
        using var running = new ManualResetEventSlim();
        using var advance = new ManualResetEventSlim();
        using var next = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        using var worker = new LatestAnalysis<string, string>("PravVyd.Tests.Sentences", input =>
        {
            if (input == "первый") { running.Set(); advance.Wait(5000); }
            else { next.Set(); finish.Wait(5000); }
            return input;
        });
        long a = worker.Submit("первый");
        expect(running.Wait(5000), "предыдущий разбор запущен");
        long b = worker.Submit("второй", acceptPrevious: a);
        advance.Set();
        expect(next.Wait(5000) && worker.TryRead(a) == "первый" && worker.TryRead(b) is null,
            "готовый разбор подтверждённой части доступен до окончания следующего");
        finish.Set();
        expect(SpinWait.SpinUntil(() => worker.TryRead(b) == "второй", 5000) && worker.TryRead(a) is null,
            "более длинная фраза вытесняет предыдущую");
        worker.Clear();
        expect(worker.TryRead(b) is null, "очистка убирает обе заявки");
    }

    internal static void CheckModel(string folder, Action<bool, string> expect)
    {
        var model = new PunctuationModel(folder, large: true);
        var hello = model.Predict("привет как дела я уже дома");
        expect(hello.Length == 6 && hello[2].Question is > .36f and < .76f,
            "вопрос совпадает с независимым расчётом с плавающей точкой");
        var reason = model.Predict("почему не работает переводчик я уже его установил");
        expect(reason.Length == 8 && reason[3].Question is > .36f and < .72f, "вопрос с переходом к сообщению");
        expect(model.Predict("я уже дома")[0].InitialCapital > .85f, "регистр односимвольного слова");
        expect(model.Predict(string.Join(' ', Enumerable.Repeat("обсуждение", 48))).Length == 48,
            "длинный ввод обрезается по числу токенов");
        expect(model.Predict("привет как дела я уже дома").SequenceEqual(hello),
            "короткий ввод не зависит от буферов предыдущей фразы");
        if (File.Exists(Path.Combine(folder, SentenceProfile.FileName)))
            expect(model.Calibrated && new PunctuationModel(folder).Calibrated && hello[2].Boundary is > 0 and < 1,
                "обе модели используют числовой профиль текущего пользователя");
    }
}
