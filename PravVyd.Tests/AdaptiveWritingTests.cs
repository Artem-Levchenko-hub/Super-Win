using PravVyd.Infrastructure;
using PravVyd.Settings;

internal static class AdaptiveWritingTests
{
    internal static void Run(WordDictionary standard, Action<bool, string> expect)
    {
        int[] field = [19, 30];
        var rhythm = new TypingRhythm();
        long t = 10;
        expect(rhythm.PauseMilliseconds == 300, "исходный порог паузы");
        for (int i = 0; i <= 10; i++) rhythm.Letter(t += 42, i == 0);
        expect(rhythm.IsPause(t, t + 240) && !rhythm.IsPause(t, t + 105), "быстрый набор");
        expect(!rhythm.IsPause(t, t + 3100) && !rhythm.IsPause(0, 900), "простой не сигнализирует конец");
        rhythm.Reset();
        for (int i = 0; i <= 10; i++) rhythm.Letter(t += 230, i == 0);
        expect(!rhythm.IsPause(t, t + 420) && rhythm.IsPause(t, t + 810), "медленный набор");
        int boundary = rhythm.PauseMilliseconds;
        rhythm.Letter(t += 900, true);
        expect(rhythm.PauseMilliseconds == boundary, "межсловный промежуток не меняет темп букв");
        rhythm.Reset();
        expect(rhythm.PauseMilliseconds == 300, "при сбросе темп забывается");

        var feedback = new PunctuationFeedback();
        MarkSample? Forward(string middle, int[]? lastField = null, int session = 4, int revision = 33)
        {
            feedback.Clear();
            feedback.Typed("Доклад", field, 4, 10);
            feedback.Typed(middle, field, 4, 19);
            feedback.Typed("Завтра", lastField ?? field, session, 33);
            return feedback.Take(revision);
        }
        foreach (var sign in ".?!,")
            expect(Forward("принят" + sign) is { } example && example.Text == $"Доклад принят{sign} Завтра" &&
                example.Mark == sign && feedback.Take(33) == null, $"ручной знак {sign} учитывается один раз");
        foreach (string wrong in new[] { "принят", "ул.", "ID.", "слоВо,", "часть...", "мой_код.", "ответ?!", "файл1?" })
            expect(Forward(wrong) == null, $"пропуск примера {wrong}");
        expect(Forward("принят!", [19, 31]) == null && Forward("принят!", session: 8) == null &&
            Forward("принят!", revision: 34) == null, "смена поля, сессии и новый ввод отменяют пример");
        feedback.Typed("доклад", field, 4, 39);
        feedback.Typed("принят.", field, 4, 40);
        feedback.Clear();
        feedback.Typed("завтра", field, 4, 41);
        expect(feedback.Take(41) is null, "нет цепочки через автоисправление");

        const string phrase = "доклад принят завтра отмечаем";
        const string revised = "доклад принят. Завтра отмечаем";
        const string comma = "доклад принят, завтра отмечаем";
        int at = comma.IndexOf(',');
        var edit = new WritingEdit(phrase, revised) { Live = true };
        expect(MarkSample.Undo(edit, field, 5, 8) is { Text: phrase, Mark: ' ', Next: "завтра" },
            "анализ отмены требует возврата всей фразы");
        expect(MarkSample.Undo(new WritingEdit(phrase, revised.ToLowerInvariant()), field, 5, 8) is
            { Text: phrase, Mark: ' ', IsUndo: true }, "учитываем отмену обычной вставки знака");
        expect(MarkSample.Undo(edit with { After = revised + "!" }, field, 5, 8) == null &&
            MarkSample.Undo(new WritingEdit("он пишет", "он пишет.") { Live = true }, field, 5, 8) == null,
            "игнорируем неоднозначную отмену");
        var placed = new WritingEdit(phrase, comma) { Live = true };
        expect(placed.InsertsComma(at) && InputSimulator.WpfSentenceKeys(placed, false).Length == 0 &&
            InputSimulator.WpfSentenceKeys(placed, true).Length == 0,
            "в WPF не сдвигаем буквы ради выученной запятой при неизвестной маске");
        var ordinary = placed with { Live = false };
        var several = new WritingEdit("думаю как только будешь дома я позвоню", "думаю, как только будешь дома, я позвоню");
        var intoWord = new WritingEdit("может быть", "может и быть");
        expect(InputSimulator.InsertionKeys(ordinary, ordinary.Start, true, true).Length != 0 &&
            InputSimulator.InsertionKeys(several, several.Start, true, true).Length == 0 &&
            InputSimulator.InsertionKeys(several, several.Start, false, true).Length == 0 &&
            InputSimulator.InsertionKeys(intoWord, intoWord.Start, true, true).Length == 0 &&
            InputSimulator.InsertionKeys(several, several.Start, true, false).Length != 0,
            "WPF не сдвигает второй знак на букву в режиме замены");
        var revision = new WritingEdit(comma, revised) { Live = true };
        expect(MarkSample.Undo(revision, field, 5, 8) is { Text: comma, Mark: ',', Next: "завтра", IsUndo: true },
            "учитываем отмену замены своей запятой на точку");
        expect(revision.RevisesComma(at) && !revision.RevisesComma(at + 1) &&
            !(revision with { After = revised[..^1] + "ю" }).RevisesComma(at), "строго знак и заглавная");
        var keys = InputSimulator.SubstitutionKeys(revision, at, true);
        expect(keys.Length > 0 && !keys.Any(e => e.u.ki.wVk is NativeMethods.VK_BACK or NativeMethods.VK_SPACE),
            "уточнение запятой не стирает хвост и не дублирует пробел");
        expect(InputSimulator.SubstitutionKeys(edit, at, true).Length == 0, "неизвестная правка отклоняется");
        var strong = new MarkScores[4];
        strong[1] = new MarkScores(.04f, 0, 0, .04f, .83f, 0, .09f, Boundary: .89f,
            ContextBreak: .84f, ContextQuestion: .06f, ContextComma: .07f);
        string? Split(string text, int origin, bool title = true) =>
            RussianSentences.Boundary(text, strong, false, title, detail: strong, automaticComma: origin);
        expect(Split(comma, at) == revised && Split(comma, at, false) == revised.ToLowerInvariant(),
            "продолжение меняет собственную запятую, регистр подчиняется настройке");
        expect(Split(comma, -1) == null && Split(comma, at + 1) == null && Split(comma.Replace(',', ':'), at) == null,
            "ручные запятая и двоеточие неизменны даже при уверенном прогнозе");
        expect(Split(phrase, -1) == revised, "согласованный разбор границы");
        var early = new MarkScores[3];
        var later = new MarkScores[4];
        early[1] = default(MarkScores) with { ContextBreak = .75f, Boundary = .75f };
        later[1] = default(MarkScores) with { ContextBreak = .30f, Boundary = .30f };
        expect(RussianSentences.Boundary("я попросил проверить файл", later, false, true, detail: early) == null,
            "короткий прогноз не наследует снижение порога более длинного");
        var uncertain = new MarkScores[4];
        uncertain[1] = strong[1] with { Comma = .30f, ContextComma = .4f, ContextBreak = .52f, Boundary = .60f };
        expect(RussianSentences.Boundary(phrase, uncertain, false, true, detail: uncertain) == null,
            "конкурирующая запятая требует продолжения");
        foreach (string line in new[] { "скинь свежую версию в чат", "открой файл давай начнём", "покажи последнюю сборку целиком" })
        {
            var scores = new MarkScores[line.Split(' ').Length];
            scores[1] = strong[1];
            expect(RussianSentences.Boundary(line, scores, false, true, detail: scores) == null,
                "не разрываем название или дополнение " + line);
        }
        foreach (var line in new[] { "обновление завершилось проверь настройки", "заметки синхронизировались открой программу" })
        {
            var signal = new MarkScores[4];
            signal[1] = strong[1] with { ContextBreak = .38f, Boundary = .4f, Comma = .35f, ContextComma = .48f };
            var words = line.Split(' ');
            expect(RussianSentences.Boundary(line, signal, false, true, detail: signal) ==
                $"{words[0]} {words[1]}. {char.ToUpperInvariant(words[2][0])}{words[2][1..]} {words[3]}",
                "отдельная просьба после завершённого действия " + line);
        }
        foreach (var request in new[] { "подскажи", "уточните", "скажите", "сообщи", "объясни" })
        {
            string[] target = $"{request} мне пожалуйста я смогу уйти пораньше или нужно остаться".Split(' ');
            for (int length = 4; length <= target.Length; length++)
            {
                var text = string.Join(" ", target, 0, length);
                var signal = new MarkScores[length];
                signal[2] = strong[1] with { ContextBreak = .38f, Boundary = .40f, Period = .2f, ContextComma = .52f };
                var got = RussianSentences.Boundary(text, signal, false, true, detail: signal);
                expect(got == null || !got.Contains(" Я ", StringComparison.Ordinal) && !got.EndsWith(" Я", StringComparison.Ordinal),
                    "вопрос ещё не завершён " + text);
            }
        }
        foreach (string beginning in new[] { "думаю как только будешь дома", "мне кажется если всё получится",
            "если приложение опять зависнет", "наверное когда ты вернёшься", "я надеюсь что если ты успеешь" })
        {
            string line = beginning + " я хочу это обсудить";
            int split = beginning.Split(' ').Length - 1;
            var signal = new MarkScores[split + 5];
            signal[split] = strong[1];
            expect(RussianSentences.Boundary(line, signal, false, true, detail: signal) == null &&
                RussianPunctuation.Insert(line, signal, true)?.Contains(", я хочу", StringComparison.Ordinal) == true,
                "после условия идёт главная часть " + line);
        }
        foreach (string line in new[] { "если ты позвонишь мне завтра договоримся о встрече",
            "как только пришлёшь мне файл я отвечу", "если напишешь нам вечером мы успеем" })
        {
            var words = line.Split(' ');
            for (int n = 3; n <= words.Length; n++)
            {
                var prefix = string.Join(" ", words, 0, n);
                string result = RussianPunctuation.Insert(prefix, [], true) ?? prefix;
                expect(!result.Contains(", мне", StringComparison.Ordinal) && !result.Contains(", нам", StringComparison.Ordinal),
                    "дополнение после глагола " + prefix);
            }
        }
        expect(RussianPunctuation.Insert("если всё получится мне нужно уехать", [], true) == "если всё получится, мне нужно уехать",
            "дательный со своим сказуемым после условия");
        expect(RussianPunctuation.Insert("если ты позвонишь тогда же вечером я отвечу", [], true)?.Contains(
            "позвонишь, тогда", StringComparison.Ordinal) != true, "тогда же относится к первой части");
        var listSignal = new MarkScores[5];
        listSignal[2] = strong[1] with { ContextBreak = .56f, Boundary = .56f, ContextComma = .15f };
        expect(RussianSentences.Boundary("я позвал маму и папу", listSignal, false, true, detail: listSignal) == null,
            "без второй основы союз связывает дополнения");
        var indirect = new MarkScores[11];
        indirect[6] = strong[1] with { ContextBreak = .48f, Boundary = .48f, ContextComma = .15f };
        expect(RussianSentences.Boundary("она сказала, что он учится в школе и он пишет письмо",
            indirect, false, true, detail: indirect) == null, "две части косвенной речи под общим союзом");
        var competing = new MarkScores[6];
        competing[2] = strong[1] with { ContextBreak = .42f, Boundary = .46f, ContextComma = .31f };
        expect(RussianSentences.Boundary("вопрос пока открыт мы ещё думаем", competing, false, true,
            detail: competing) == null, "при слабом сигнале перед местоимением ждём продолжения");
        var plain = new MarkScores[4];
        plain[1] = strong[1] with { Comma = .12f, Boundary = .17f, ContextBreak = .10f, ContextComma = .76f };
        var detailed = (MarkScores[])plain.Clone();
        detailed[1] = detailed[1] with { Comma = .72f };
        var refined = PunctuationContext.Commas(plain, detailed, phrase);
        expect(refined[1].Comma >= .78f && plain[1].Comma == .12f && detailed[1].Comma == .72f,
            "согласованный прогноз запятой не меняет исходные оценки");
        expect(ReferenceEquals(plain, PunctuationContext.Commas(plain, detailed[..3], phrase)) &&
            ReferenceEquals(plain, PunctuationContext.Commas(plain, strong, phrase)),
            "короткого или конфликтующего разбора для усиления недостаточно");
        foreach (var line in new[] { "новая версия пока не работает", "это приложение пока не открывается",
            "обновление системы пока не", "наш заказ пока не готов", "новая версия пока ещё работает",
            "этот вариант пока работает", "мелкие детали пока не готовы" })
        {
            var raw = new MarkScores[line.Split(' ').Length];
            raw[1] = default(MarkScores) with { Comma = .30f, ContextComma = .60f, ContextBreak = .20f, Boundary = .20f };
            var boosted = PunctuationContext.Commas(raw, raw, line);
            expect(boosted[1].Comma == .30f && RussianPunctuation.Insert(line, raw, true) == null &&
                RussianPunctuation.Insert(line, boosted, true) == null, "пока — наречие " + line);
        }
        foreach (var line in new[] { "дети играли пока не пошёл дождь", "пиши отчёт пока не началось совещание",
            "охрана дежурит пока ворота открыты" })
        {
            var raw = new MarkScores[line.Split(' ').Length];
            raw[1] = default(MarkScores) with { Comma = .85f };
            expect(RussianPunctuation.Insert(line, raw, true) == line.Replace(" пока", ", пока"),
                "временная связь двух сказуемых " + line);
        }
        expect(RussianPunctuation.Insert("подождём пока не заработает", [], true) == "подождём, пока не заработает",
            "придаточное времени после просьбы подождать");
        strong[1] = strong[1] with { ContextQuestion = .91f };
        expect(Split(phrase, -1) == revised.Replace('.', '?'), "распознавание вопроса по контексту");
        foreach (var prefix in new[] { "кто первый пришёл, тот зашёл внутрь", "чем дольше ждали, тем холоднее становилось" })
        {
            var text = prefix + " проверь вход";
            var signal = new MarkScores[text.Split(' ').Length];
            signal[^3] = strong[1];
            expect(RussianPunctuation.Declarative(prefix, prefix.Split(' ')) &&
                RussianSentences.Boundary(text, signal, false, true, detail: signal) != prefix + "? Проверь вход",
                "повествовательный оборот не превращается в вопрос " + prefix);
        }
        using var writer = new WritingAssistant(standard, WritingMode.Extended)
            { LiveSentences = true, CapitalizeAfterStop = true };
        expect(writer.TitleInEditor(revision with { After = revised.ToLowerInvariant() }) == revision,
            "заглавная после изменения знака в подтверждённом поле");

        var dir = Directory.CreateTempSubdirectory("PravVyd.Learning-");
        string file = Path.Combine(dir.FullName, "profile.dat");
        try
        {
            using (var memory = new LearnedWords(file, true))
            {
                int active = memory.Session!.Value;
                void Mark(char sign) => memory.ObserveMark("Доклад", "принят", "Завтра", sign, active);
                char Preference() => memory.PreferredMark("доклад", "принят", "завтра");
                Mark('?');
                expect(Preference() == default && memory.PunctuationCount == 0, "одной правки мало");
                Mark('?');
                expect(Preference() == '?' && memory.PunctuationCount == 1, "два подтверждения без учёта регистра");
                expect(memory.PreferredMark("отчёт", "принят", "завтра") == default, "соседнее слово отличается");
                expect(RussianSentences.Boundary(phrase, [], false, true, preferences: memory) == revised.Replace('.', '?'),
                    "индивидуальный знак срабатывает без ожидания модели");
                Mark(',');
                expect(Preference() == default, "противоречие ослабляет правило");
                Mark('?');
                memory.Enabled = false;
                expect(Preference() == default && memory.Session == null, "пауза обучения отключает прогноз знаков");
                memory.Enabled = true;
                Mark(',');
                expect(Preference() == '?', "запоздалое наблюдение из предыдущей сессии отброшено");
            }
            using (var memory = new LearnedWords(file, true))
            {
                expect(memory.PunctuationCount == 1 && memory.Status.HasData &&
                    memory.PreferredMark("доклад", "принят", "завтра") == '?', "личные знаки после перезапуска");
                int old = memory.Session!.Value;
                memory.Forget();
                memory.ObserveMark("доклад", "принят", "завтра", '!', old);
                expect(!memory.Status.HasData && memory.PunctuationCount == 0, "удаление знаков и блок устаревших данных");
                int session = memory.Session!.Value;
                for (int i = 0; i < 2; i++) memory.ObserveMark("доклад", "принят", "завтра", ' ', session);
                expect(RussianSentences.Boundary(phrase, strong, false, true, detail: strong, preferences: memory) == null,
                    "после повторной отмены не возвращаем прежнее разделение");
                memory.Forget();
                session = memory.Session!.Value;
                for (int i = 0; i < 2; i++) memory.ObserveMark("доклад", "принят", "завтра", ',', session);
                expect(RussianSentences.Boundary(phrase, strong, false, true, detail: strong, preferences: memory) == comma,
                    "личная запятая приоритетнее догадки о границе");
                for (int i = 0; i < 2; i++) memory.ObserveMark("делал", "всё", "как", ',', session);
                expect(RussianSentences.Boundary("он делал всё как", [], false, true, preferences: memory) == null &&
                    RussianSentences.Boundary("он делал всё как следует", [], false, true, preferences: memory) == null,
                    "личная запятая не разрывает устойчивое сочетание");
                var dict = new WordDictionary(null, memory);
                using var w = new WritingAssistant(dict, WritingMode.Extended)
                    { LiveSentences = true, CapitalizeAfterStop = true };
                w.Remember("всё готово", true, field);
                expect(w.Plan("Давай", true, null, field)?.After.Contains("готово. Давай") == true,
                    "проверяем исходную границу перед ручной заглавной");
                for (int i = 0; i < 2; i++) memory.ObserveMark("всё", "готово", "давай", ' ', session);
                expect(w.Plan("Давай", true, null, field)?.After.Contains("готово. Давай") != true,
                    "запрет действует и в дополнительном правиле ручной заглавной");
                w.Clear();
                w.Remember("доклад принят", true, field);
                expect(w.Plan("завтра", true, null, field)?.After == "доклад принят, завтра",
                    "предпочтения применяются в обычном плане ввода");
                memory.Forget();
                session = memory.Session!.Value;
                for (int i = 0; i < 2; i++) memory.ObserveMark("доклад", "принят", "завтра", '.', session);
                w.Applied("доклад принят, завтра", true, field, before: "доклад принят завтра");
                expect(w.Plan("отмечаем", true, null, field)?.After == revised, "возврат к собственной запятой по следующему слову");
                w.Clear();
                w.Remember("доклад принят, завтра", true, field);
                expect(w.Plan("отмечаем", true, null, field)?.After != revised, "после очистки запятая ручная");
                memory.Forget();
            }
            File.WriteAllBytes(Path.Combine(dir.FullName, ContextualReadout.FileName), [1, 2, 3, 4]);
            expect(SentenceProfile.Load(dir.FullName, false) == null && SentenceProfile.Load(dir.FullName, true) == null,
                "повреждённые веса отключаются без ошибки");
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".tmp");
            File.Delete(Path.Combine(dir.FullName, ContextualReadout.FileName));
            dir.Delete();
        }
    }
}
