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

        CheckWpfEdits(expect);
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

    // Воспроизводим только события приложения. Проверяем и промежуточное
    // состояние, если виджет ещё не обработал всю очередь к следующему вводу.
    private static void CheckWpfEdits(Action<bool, string> expect)
    {
        const string left = "всё готово";
        foreach (string tail in new[] { "я", "я уже дома", "давай проверим", "ещё одно сообщение", "ещё одно замечание", string.Concat(Enumerable.Repeat("да", 24)) + "я" })
        foreach (bool caps in new[] { false, true })
        foreach (bool first in new[] { false, true })
        foreach (bool rejectCapital in new[] { false, true })
        {
            string right = caps ? char.ToUpperInvariant(tail[0]) + tail[1..] : tail;
            var edit = new WritingEdit(left + " " + tail, left + ". " + right) { Live = true };
            var events = InputSimulator.WpfSentenceKeys(edit, first);
            if (tail == "ещё одно сообщение")
            {
                expect(events.Length == 0, "слово с двойной гласной в сдвигаемом фрагменте сохраняется");
                continue;
            }
            if (first && edit.Before.Length > WritingEdit.MaxLiveSuffix)
            {
                expect(events.Length == 0, "не расширяем до начала длинного поля");
                continue;
            }
            string expected = rejectCapital ? left + ". " + tail + " " :
                (first ? "В" : "в") + edit.After[1..] + " ";
            string text = edit.Before + " ";
            int cursor = text.Length;
            bool shift = false, selected = false, safe = true;
            string Letters(string s) => new string(s.Where(char.IsLetter).ToArray()).ToLowerInvariant();
            string original = Letters(text);
            foreach (var ev in events)
            {
                var key = ev.u.ki;
                bool down = (key.dwFlags & NativeMethods.KEYEVENTF_KEYUP) == 0;
                if (ev.type != NativeMethods.INPUT_KEYBOARD || key.dwExtraInfo != InputSimulator.ReplacementTag)
                    safe = false;
                if (key.wVk == NativeMethods.VK_SHIFT) { shift = down; continue; }
                if (!down) continue;
                if (key.wVk == NativeMethods.VK_LEFT && selected && !shift) selected = false;
                else if (key.wVk == NativeMethods.VK_LEFT && cursor > 0 && !selected)
                {
                    cursor--;
                    selected = shift;
                }
                else if (key.wVk == NativeMethods.VK_RIGHT && !shift && !selected && cursor < text.Length) cursor++;
                else if (key.wVk == 0 && key.dwFlags == NativeMethods.KEYEVENTF_UNICODE && selected && !shift)
                {
                    if (rejectCapital && char.IsUpper((char)key.wScan)) continue;
                    if (key.wScan == ' ' && cursor > 0 && text[cursor - 1] == ' ') { safe = false; break; }
                    text = text[..cursor] + (char)key.wScan + text[(cursor + 1)..];
                    selected = false;
                    cursor++;
                }
                else if (key.wVk == NativeMethods.VK_SPACE && !shift && !selected && cursor == text.Length)
                {
                    text += " ";
                    cursor++;
                }
                else { safe = false; break; }
                int i = 0;
                foreach (char c in Letters(text))
                    if (i < original.Length && c == original[i]) i++;
                if (i != original.Length) { safe = false; break; }
            }
            expect(safe && !shift && !selected && text == expected && cursor == text.Length,
                $"WPF сохраняет буквы до завершения правки ({tail.Length}, {caps}, {first}, {rejectCapital})");
        }
        var dash = new WritingEdit("моя цель — узнать давай начнём", "моя цель — узнать. Давай начнём") { Live = true };
        expect(InputSimulator.WpfSentenceKeys(dash, true).Length > 0, "тире в проверенном начале строки");
        var doubled = new WritingEdit("всё готово давай сравним класс", "всё готово. Давай сравним класс") { Live = true };
        expect(InputSimulator.WpfSentenceKeys(doubled, false).Length == 0 &&
            InputSimulator.WpfSentenceKeys(doubled, true).Length == 0, "не рискуем потерять букву в удвоении");
        var across = new WritingEdit("всё готово макет текста", "всё готово. Макет текста") { Live = true };
        expect(InputSimulator.WpfSentenceKeys(across, false).Length == 0,
            "не создаём временный повтор на границе слов");
        var unchanged = new WritingEdit("класс уже тут давай проверим", "класс уже тут. Давай проверим") { Live = true };
        expect(InputSimulator.WpfSentenceKeys(unchanged, true).Length > 0, "повтор в несдвигаемом начале допустим");
        var unrelated = new WritingEdit("спорт", "спорт.") { Live = true };
        expect(InputSimulator.WpfSentenceKeys(unrelated, false).Length == 0, "пропускаем постороннюю правку");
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
        if (File.Exists(Path.Combine(folder, ContextualReadout.FileName)))
        {
            var small = new PunctuationModel(folder);
            var quick = small.Predict("привет как дела я уже дома");
            expect(model.Contextual && small.Contextual, "загрузка контекстного профиля обеих моделей");
            expect(hello[2].ContextBreak is > 0 and < 1 && hello[2].ContextQuestion is > 0 and < 1 &&
                quick[2].ContextBreak is > 0 and < 1 && quick[2].ContextComma is > 0 and < 1,
                "контекст фразы учитывает смену мысли, вопрос и запятую");
        }
        if (File.Exists(Path.Combine(folder, SentenceProfile.FileName)))
            expect(model.Calibrated && new PunctuationModel(folder).Calibrated && hello[2].Boundary is > 0 and < 1,
                "обе модели используют числовой профиль текущего пользователя");
    }
}
