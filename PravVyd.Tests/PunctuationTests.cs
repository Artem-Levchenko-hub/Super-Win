using PravVyd.Infrastructure;
using PravVyd.Settings;

internal static class PunctuationTests
{
    public static void Run(WordDictionary dictionary, Action<bool, string> expect)
    {
        var model = new PunctuationModel();
        // Вероятности эталонного float32 checkpoint. В продакшене веса квантованы до int8.
        var sample = model.Predict("если я правильно понял ты хочешь чтобы я всё исправил");
        expect(sample.Length == 10 && Math.Abs(sample[3].Comma - .676f) < .085f &&
            Math.Abs(sample[5].Comma - .976f) < .04f && Math.Abs(sample[9].Period - .882f) < .085f,
            "punctuation token alignment and quantization");
        expect(Math.Abs(model.Predict("что случится если я нажму на эту кнопку")[^1].Question - .609f) < .09f,
            "question at the end");
        expect(Math.Abs(model.Predict("моя цель сделать все быстро")[1].Dash - .547f) < .09f, "dash");
        var list = model.Predict("в нашем списке три вещи хлеб вода и соль");
        expect(Math.Abs(list[4].Colon - .645f) < .10f && Math.Abs(list[5].Comma - .868f) < .09f, "list");
        expect(model.Predict("Я думаю, что он прав.").SequenceEqual(model.Predict("я думаю что он прав")),
            "same words independent of supplied punctuation");
        expect(model.Predict("я думаю — что")[2] == default, "dash occupies a boundary and has no token");
        var joined = model.Predict("почему кто-то молчит");
        var separate = model.Predict("почему кто то молчит");
        expect(joined.Length == 3 && joined[1] == (separate[2] with { InitialCapital = separate[1].InitialCapital })
            && joined[2] == separate[3], "hyphenated word takes case from its first part and punctuation from its last");
        expect(sample[0].InitialCapital > sample[1].InitialCapital && sample.All(s => s.InitialCapital is >= 0 and <= 1),
            "RUPunct distinguishes likely initial capitals");
        expect(model.Predict("").Length == 0 && model.Predict(new string('я', 33)).Length == 0, "input length limits");
        var longWords = string.Join(' ', Enumerable.Repeat("перепроверить", 32));
        var clipped = model.Predict(longWords, 12);
        expect(clipped.Length == 32 && clipped[0] == default && clipped[^1].Period > 0, "truncated wordpieces");

        void Type(string source, string after, bool finish = false, bool rich = true, bool predict = true)
        {
            string text = "";
            foreach (var word in source.Split(' '))
            {
                var before = text.Length == 0 ? word : text + " " + word;
                var scores = rich && predict ? model.Predict(before) : [];
                text = RussianWritingRules.Correct(before, rich, scores) ?? before;
            }
            if (finish)
                text = RussianPunctuation.Insert(text, rich && predict ? model.Predict(text) : [], rich, finish: true) ?? text;
            expect(text == after, $"последовательный ввод [{source}], ожидалось [{after}], получено [{text}]");
        }

        Type("я думаю что он придёт", "я думаю, что он придёт.", true);
        Type("как ты думаешь у нас получится", "как ты думаешь, у нас получится?", true);
        Type("если я правильно понял ты хочешь чтобы я всё исправил",
            "если я правильно понял, ты хочешь, чтобы я всё исправил.", true);
        Type("скажи пожалуйста как сделать так чтобы заработало",
            "скажи, пожалуйста, как сделать так, чтобы заработало.", true);
        Type("что будет если пойдет дождь", "что будет, если пойдет дождь?", true);
        Type("Что за файл ты открыл", "Что за файл ты открыл?", true, rich: false);
        Type("привет как дела", "привет, как дела?", true);
        Type("подскажи пожалуйста как это работает", "подскажи, пожалуйста, как это работает.", true);
        Type("привет как дела", "привет, как дела?", true, rich: false);
        Type("если честно я не знаю что делать", "если честно, я не знаю, что делать");
        Type("если честно ответишь, я помогу", "если честно ответишь, я помогу.", true);
        Type("Если честно всё объяснить, он согласится", "Если честно всё объяснить, он согласится.", true);
        Type("Если честно даже немного постараться, всё получится", "Если честно даже немного постараться, всё получится.", true);
        Type("Если честно всё сложно", "Если честно, всё сложно.", true);
        Type("Я считаю всё было сделано правильно", "Я считаю, всё было сделано правильно.", true);
        Type("Мы считаем это было важно", "Мы считаем, это было важно.", true, predict: false);
        Type("Я считаю всё вручную", "Я считаю всё вручную.", true);
        Type("Мы считаем это важным", "Мы считаем это важным.", true);
        Type("Я считаю все расходы за неделю", "Я считаю все расходы за неделю.", true);
        Type("Мы считаем это, может быть, единственным выходом.", "Мы считаем это, может быть, единственным выходом.", predict: false);
        Type("Я считаю это может помочь", "Я считаю, это может помочь.", true);
        Type("чем выше скорость тем больше расход", "чем выше скорость, тем больше расход.", true);
        Type("кто рано встаёт тому бог подаёт", "кто рано встаёт, тому бог подаёт.", true);
        Type("Почему так получилось, неизвестно", "Почему так получилось, неизвестно.", true);
        Type("Куда он ушёл, до сих пор неизвестно", "Куда он ушёл, до сих пор неизвестно.", true);
        Type("Почему так получилось, никто пока не знает", "Почему так получилось, никто пока не знает.", true);
        Type("Что произошло, никто не знает", "Что произошло, никто не знает.", true);
        Type("как бы ты ни старался, всё уже готово", "как бы ты ни старался, всё уже готово.", true);
        Type("к сожалению мы не успели", "к сожалению, мы не успели");
        Type("сделай так как я хочу", "сделай так, как я хочу.", true);
        Type("так как уже поздно я пойду домой", "так как уже поздно, я пойду домой.", true);
        Type("когда я вернулся домой уже стемнело", "когда я вернулся домой, уже стемнело.", true);
        Type("как только я приду я позвоню", "как только я приду, я позвоню.", true);
        Type("если хочешь я помогу", "если хочешь, я помогу.", true, predict: false);
        Type("поездка которую мы ждали", "поездка, которую мы ждали");
        Type("я уверен что это то что мне нужно", "я уверен, что это то, что мне нужно");
        Type("если получится то я приду", "если получится, то я приду.", true);
        Type("большое спасибо", "большое спасибо!", true);
        Type("можешь мне помочь", "можешь мне помочь?", true);
        Type("могу я узнать как это работает", "могу я узнать, как это работает?", true);
        Type("моя цель сделать все быстро", "моя цель — сделать все быстро.", true);
        Type("в нашем списке три вещи хлеб вода и соль", "в нашем списке три вещи: хлеб, вода и соль.", true);
        Type("давай сделаем так добавим проверку", "давай сделаем так: добавим проверку.", true);
        Type("я взял молоко хлеб и сыр", "я взял молоко, хлеб и сыр.", true);
        Type("это то что мне нужно", "это то, что мне нужно");
        Type("я думаю что он прав", "я думаю, что он прав", predict: false);
        Type("я думаю что он прав", "я думаю, что он прав", rich: false);
        Type("кстати я хочу узнать почему это не работает", "кстати, я хочу узнать, почему это не работает");
        Type("пришли какой нибудь пример", "пришли какой-нибудь пример");
        Type("почему кто-то молчит", "почему кто-то молчит?", true);
        expect(LayoutConverter.ReadKey(0xBD, false, false) == ('-', '-') &&
            LayoutConverter.ReadKey(0xBD, true, false) == default, "hyphen is visible, identifier underscore is not");
        Type("мы опоздали из за дождя", "мы опоздали из-за дождя");
        Type("как думаешь у нас получиться автоматизировать печать",
            "как думаешь, у нас получится автоматизировать печать?", true);
        Type("нужно разобраться почему он не работает", "нужно разобраться, почему он не работает");
        Type("Более лучше стало сегодня", "Лучше стало сегодня");
        Type("Какое нибудь интересное занятие", "Какое-нибудь интересное занятие");
        Type("Мы должен это проверить", "Мы должны это проверить");
        Type("Я пытается понять", "Я пытаюсь понять");
        Type("Я занимаются спортом", "Я занимаюсь спортом");
        Type("Ты использует браузер", "Ты используешь браузер");
        Type("Они получаю письма", "Они получают письма");
        Type("Мы смотрит вместе", "Мы смотрим вместе");
        Type("Они помнит ответ", "Они помнят ответ");
        Type("Я считаем правильно", "Я считаю правильно", predict: false);
        Type("Мы проверит ответ", "Мы проверим ответ");
        Type("Ты работаю сегодня", "Ты работаешь сегодня");
        Type("Я сделаем сам", "Я сделаю сам");
        Type("Мы смогу помочь", "Мы сможем помочь");
        Type("Он занимаеться спортом", "Он занимается спортом");
        Type("Мне нравиться проект", "Мне нравится проект");
        Type("У нас не получиться", "У нас не получится");
        Type("Он как то странно работает", "Он как-то странно работает");
        Type("пока не ставиться", "пока не ставится");
        Type("ну пока не ставиться, проверю позже", "ну пока не ставится, проверю позже");
        Type("запятая не ставиться", "запятая не ставится");
        Type("у меня не ставиться", "у меня не ставится");
        Type("эта программа может не ставиться", "эта программа может не ставиться");
        Type("знак может пока не ставиться", "знак может пока не ставиться");
        Type("знаки не должны ставиться здесь", "знаки не должны ставиться здесь");
        Type("должен ставится вопрос", "должен ставиться вопрос");
        Type("запятая будет ставиться автоматически", "запятая будет ставиться автоматически");
        Type("ничего не раотает", "ничего не работает");
        Type("есть ощущение что не раотает", "есть ощущение, что не работает", predict: false);
        Type("мне кажется что всё работает", "мне кажется, что всё работает");
        Type("Кайф где то получилось но не всегда", "Кайф, где-то получилось, но не всегда");
        Type("где то запятые уже стоят", "где-то запятые уже стоят.", true);
        Type("где то самое письмо", "где то самое письмо?", true);
        Type("Где то окно которое я открыл", "Где то окно, которое я открыл?", true);
        Type("почему то программа зависает", "почему-то программа зависает.", true);
        Type("не знаю есть ли ответ", "не знаю, есть ли ответ.", true);
        Type("круто работает", "круто работает");
        Type("Класс уже написал контрольную", "Класс уже написал контрольную.", true);
        Type("Кайф уже прошёл", "Кайф уже прошёл.", true);
        Type("Спасибо ещё раз", "Спасибо ещё раз.", true);
        Type("Так будет пока не найдём причину", "Так будет, пока не найдём причину.", true);
        Type("Так будет пока не решим проблему", "Так будет, пока не решим проблему.", true);
        Type("Я буду дома и ты сможешь зайти?", "Я буду дома и ты сможешь зайти?");
        Type("Почему то сработало, а это нет", "Почему то сработало, а это нет?", true);
        Type("Почему то работает, а это нет", "Почему то работает, а это нет?", true);
        Type("где-то запятые есть но не везде", "где-то запятые есть, но не везде.", true);
        Type("Это не значит что надо всё исправить", "Это не значит, что надо всё исправить.", true);
        Type("есть ощущение что программа не работает", "есть ощущение, что программа не работает.", true, predict: false);
        Type("почему у меня не ставиться запятая", "почему у меня не ставится запятая?", true);
        Type("должно ли ставиться тире", "должно ли ставиться тире?", true);
        Type("Файл пока грузиться не будет", "Файл пока грузиться не будет.", true);
        Type("Должна запятая автоматически ставиться перед союзом?", "Должна запятая автоматически ставиться перед союзом?");
        Type("Может ли запятая не ставиться", "Может ли запятая не ставиться?", true);
        Type("может ли пока не ставиться запятая", "может ли пока не ставиться запятая?", true);
        Type("почему то самое приложение не работает", "почему то самое приложение не работает?", true);
        Type("супер теперь всё работает", "супер, теперь всё работает");
        Type("спасибо теперь всё работает", "спасибо, теперь всё работает");
        Type("я чувствую как будто что-то мешает", "я чувствую, как будто что-то мешает");
        Type("он как будто устал", "он как будто устал");
        Type("Лицо выглядело как будто восковым", "Лицо выглядело как будто восковым.", true);
        Type("Так и будет пока мы не исправим ошибку", "Так и будет, пока мы не исправим ошибку.", true);
        Type("Так будет пока не исправим ошибку", "Так будет, пока не исправим ошибку.", true);
        Type("А почему то было бесплатным, а это платным?", "А почему то было бесплатным, а это платным?");
        Type("Я проверил файл и ты можешь открыть его", "Я проверил файл, и ты можешь открыть его.", true, predict: false);
        Type("Я уже пишу и ты читаешь", "Я уже пишу, и ты читаешь.", true);
        Type("Я и ты работаем дома", "Я и ты работаем дома.", true);
        Type("Я проверил файл и открыл его", "Я проверил файл и открыл его.", true);
        Type("Я знаю что он работает и ты работаешь", "Я знаю, что он работает и ты работаешь.", true, predict: false);
        Type("Я знаю, кому он звонил и ты писал.", "Я знаю, кому он звонил и ты писал.");
        Type("Ты будешь дома и я смогу зайти?", "Ты будешь дома и я смогу зайти?");
        Type("Я знаю, кому звонил и ты писал.", "Я знаю, кому звонил и ты писал.", predict: false);
        Type("подожди пока я закончу", "подожди, пока я закончу.", true);
        Type("проверь пожалуйста есть ли ошибки", "проверь, пожалуйста, есть ли ошибки");
        Type("я знаю что хочу и что мне нужно", "я знаю, что хочу и что мне нужно");
        Type("Что то пошло не так", "Что-то пошло не так");
        Type("Кто то прислал письмо", "Кто-то прислал письмо");
        Type("Из за дождя", "Из-за дождя");
        Type("это был какой то новый проект", "это был какой то новый проект", predict: false);

        foreach (var unchanged in new[] {
            "я знаю что угодно", "он знает что к чему", "он сказал что ли", "это витамин а", "ты знаешь как свои пять пальцев",
            "покажи как есть", "скажи как можно быстрее", "сделай это как обычно", "пока что всё работает",
            "я только что пришел", "не то чтобы плохо", "работает как надо", "возьми хлеб и сыр", "я выбираю чай или кофе",
            "что бы ты ни решил", "я думаю, что всё хорошо", "мы знаем, как это сделать", "я уже здесь.",
            "я, ты, она пришли вовремя", "я, он, она будем дома",
            "моя цель — сделать все быстро", "ты и я говорим об этом", "он учиться пришёл", "у нас может получиться",
            "может у нас получиться", "я начал ей нравиться", "это то же самое", "хочу что бы ты ни решил",
            "у нас есть то, что нужно", "мой план а затем план б", "я работаю как дизайнер",
            "доклад, во время которого мы встретились", "пример, в котором нет ошибок",
            "я хочу, чтобы ты показал, как это сделать", "он собирается в поход и на рыбалку"
        })
            Type(unchanged, unchanged);

        var noMatch = Enumerable.Repeat(new MarkScores(.99f, 0, 0, 0, 0, 0, 0), 2).ToArray();
        expect(RussianPunctuation.Insert("обычный короткий пример текста", noMatch, true) == null,
            "reject stale scores with another length");
        expect(RussianPunctuation.Insert("привет как дела", [], true, clipped: true) is null, "clipped greeting");
        expect(RussianPunctuation.Insert("какой длинный текст", [], true, finish: true, clipped: true) ==
            "какой длинный текст.", "clipped tail is not a question by itself");
        expect(RussianPunctuation.Insert("я знаю что угодно", model.Predict("я знаю что угодно"), true) == null,
            "idiom beats model");
        expect(RussianPunctuation.Insert("один, два, три!", [], true, finish: true) == null, "no duplicated marks");
        expect(RussianPunctuation.Insert("я знаю что он прав " + longWords, [], true) == null, "reject excessive text");
        var distant = "я думаю что " + string.Join(' ', Enumerable.Repeat("обычное", 10));
        expect(RussianPunctuation.Insert(distant, [], true) == null, "never move across a distant boundary");
        foreach (var invalid in new[] { "один  два", "тут link", "тут 123", "это --текст", "тут\nстрока", "а -слово", "а слово-" })
            expect(RussianPunctuation.Insert(invalid, [], true, finish: true) is null, "reject invalid suffix");

        var edit = new WritingEdit("проверь пожалуйста текст ", "проверь, пожалуйста, текст. ");
        expect(edit.Start == 7 && edit.InsertionsOnly(edit.Start), "insert several marks without rewriting words");
        var dash = new WritingEdit("цель сделать", "цель — сделать");
        expect(dash.InsertionsOnly(dash.Start), "insert a dash with a space");
        expect(!new WritingEdit("он", "она готова сегодня").InsertionsOnly(2), "bounded growth");
        expect(!new WritingEdit("пора", "прошла").InsertionsOnly(1), "not an insertion");
        expect(!edit.InsertionsOnly(-1) && !edit.InsertionsOnly(1000), "out of range");
        var hyphen = new WritingEdit("Кайф где то получилось", "Кайф где-то получилось");
        expect(hyphen.Replacement(hyphen.Start, false) == (1, "-", "то получилось".Length, (char?)null),
            "keep already typed continuation when changing one separator");
        var study = new WritingEdit("он учиться в Китае, и он", "он учится в Китае, и он");
        expect(study.Replacement(study.Start, false) == (1, "", "ся в Китае, и он".Length, (char?)null),
            "only delete the soft sign before a new clause");
        var completed = new WritingEdit("она учиться в Китае ", "она учится в Китае. ");
        expect(completed.Replacement(completed.Start, true) == (1, "", "ся в Китае".Length, (char?)'.'),
            "preserve the last words and the space when completing the sentence");
        expect(completed.Replacement(-1, true) == null && study.Replacement(study.Start, true) == null &&
            new WritingEdit("а" + new string('б', 64), "в" + new string('б', 64)).Replacement(0, false) == null,
            "do not move across invalid or overly long fragments");

        int[] field = [1, 42];
        using var writer = new WritingAssistant(dictionary, WritingMode.Extended);
        using (var slow = new WritingAssistant(dictionary, WritingMode.Extended))
        {
            const string phrase = "Одноклассник теперь учиться в России,";
            var check = new TaskCompletionSource<TextInputGuard.Match>();
            slow.Remember(phrase, true, field);
            expect(slow.DeferConnector("и", check.Task) && !slow.NeedsPreview &&
                !slow.DeferConnector("в", check.Task) && slow.Finish(field) is null, "one unconfirmed connector, no preview");
            check.SetResult(new TextInputGuard.Match([1, 42], true));
            expect(slow.Plan("он", true, null, field)?.After == "Одноклассник теперь учится в России, и он",
                "late editor confirmation keeps the subject");
            foreach (var rejectedField in new int[]?[] { null, [1, 99] })
            {
                slow.Remember(phrase, true, field, restart: true);
                slow.DeferConnector("и", Task.FromResult(new TextInputGuard.Match(rejectedField, true)));
                expect(slow.Plan("он", true, null, field) is null && !slow.HasContext, "never carry an unverified connector");
            }
            slow.Remember(phrase, true, field, restart: true);
            slow.DeferConnector("и", check.Task);
            expect(slow.Plan("он", true, null, [4, 2]) is null && !slow.HasContext, "switched field drops the previous clause");
            slow.Remember(phrase, true, field);
            slow.DeferConnector("и", new TaskCompletionSource<TextInputGuard.Match>().Task);
            expect(slow.Plan("он", true, null, field) is null && !slow.HasContext, "do not wait for a hung editor");
            slow.Remember("она учиться", true, field);
            slow.DeferConnector("в", check.Task);
            slow.Clear();
            expect(slow.ConnectorCheck is null && slow.Plan("китае", true, null, field) is null, "reset drops deferred preposition");
        }
        writer.Remember("Привет, как дела", true, field);
        var firstSentence = writer.Plan("Я", true, null, field);
        expect(firstSentence?.After == "Привет, как дела? Я", "start next sentence");
        writer.Applied("Привет, как дела? Я", true, field);
        expect(writer.Finish(field) is null, "finished question is not part of the new phrase");
        writer.Remember("думаю", true, field);
        writer.Remember("что", true, field);
        expect(writer.Plan("поздно", true, null, field)?.After == "Я думаю, что поздно", "fresh context after question");
        var certain = new MarkScores[4];
        certain[2] = new(0, 0, 0, 0, .99f, 0, 0);
        expect(RussianPunctuation.BeforeNewSentence("Я закончил работу", "Теперь", certain, false) == '.',
            "confirmed capitalized starter");
        expect(RussianPunctuation.BeforeNewSentence("Открой документ", "Посмотри",
            [default, new(0, 0, 0, 0, .23f, 0, .77f), default], false) is null, "plain text beats a weak stop");
        expect(RussianPunctuation.BeforeNewSentence("Я закончил работу", "Теперь", [], false) is null,
            "no speculative stop on unfinished prediction");
        expect(RussianPunctuation.BeforeNewSentence("Я закончил работу", "Теперь", certain, true) is null,
            "no automatic stop in truncated context");
        MarkScores[] later = [default, default, new(.03f, 0, 0, 0, .61f, 0, .32f), default, default];
        var plain = "Я закончил работу";
        var two = plain + " Теперь проверь";
        expect(RussianPunctuation.DelayedBoundary(two, later, false) == (plain.Length, '.'),
            "capitalized starter and another word");
        expect(RussianPunctuation.DelayedBoundary(two + " результат", later, false) == (plain.Length, '.'),
            "previous forecast includes one word after the capitalized starter");
        expect(RussianPunctuation.DelayedBoundary(two, later, true) is null &&
            RussianPunctuation.DelayedBoundary(two, later[..4], false) is null &&
            RussianPunctuation.DelayedBoundary(two, [], false) is null, "no early or truncated boundary");
        foreach (string phrase in new[] { "Я закончил работу, Теперь проверь", "Я закончил работу теперь проверь",
            "Я люблю город Нижний новгород", "Я открыл папку Сегодня утром", "Я нажал кнопку Проверь меня",
            "Я хочу сказать Вам спасибо", "Я читал книгу Сначала подумай", "Я закончил работу Теперь, проверь",
            "Я закончил работу Теперь Проверь", "Я не знаю Как ответить" })
            expect(RussianPunctuation.DelayedBoundary(phrase, later, false) is null, $"protected from late break [{phrase}]");
        later[2] = new(.43f, 0, 0, 0, .40f, 0, .17f);
        expect(RussianPunctuation.DelayedBoundary(two, later, false) is null, "do not turn a likely comma into a full stop");
        later[2] = new(0, 0, 0, 0, .31f, 0, .69f);
        expect(RussianPunctuation.DelayedBoundary(two, later, false) is null, "respect higher plain score after more words");
        foreach (var (source, next) in new[] { ("Я люблю город", "Москву"), ("Я не знаю", "Что"),
            ("Я закончил работу", "теперь"), ("Я ЗАКОНЧИЛ РАБОТУ", "Теперь"), ("Я открываю проект", "Это"),
            ("Я написал в", "Мы"), ("Я хочу сказать", "Вам") })
            expect(RussianPunctuation.BeforeNewSentence(source, next, certain, false) is null,
                $"don't split {source} {next}");
        writer.Clear();
        writer.Remember("как дела", true, field);
        expect(writer.Finish([4, 2]) is null && writer.Finish(null) is null, "finish in the same field only");
        expect(writer.Finish(field) is { Before: "как дела ", After: "как дела? " }, "keep a single trailing space");
        writer.Applied("как дела? ", true, field, finish: true);
        expect(writer.Finish(field) is null && !writer.HasContext, "clear completed sentence");
        using (var capitals = new WritingAssistant(dictionary, WritingMode.Extended) { CapitalizeAfterStop = true })
        {
            capitals.Remember("кино.", true, field);
            var ticket = capitals.CapitalAfter('з', field);
            expect(ticket is { Tail: "кино.", Lower: 'з', Upper: 'З' }, "single uppercase keystroke after a stop");
            expect(new WritingEdit("живу в россии", "живу в России").CapitalsOnly(7), "letter selection for place name");
            expect(!new WritingEdit("кино. доброе", "кино. Добрые").CapitalsOnly(6), "other letters are not capitalization");
            expect(capitals.Plan("забронировать", true, null, field) is null, "never retype completed word to capitalize");
            var confirmed = Task.FromResult(new TextInputGuard.Match(field, true));
            var pending = new TaskCompletionSource<TextInputGuard.Match>();
            expect(!capitals.ConfirmsCapital(field, pending.Task), "do not wait for pending sentence check");
            pending.SetResult(new TextInputGuard.Match(field, true));
            expect(capitals.ConfirmsCapital(field, pending.Task) && capitals.CapitalOnSpace("она") is
                { Before: "кино. она", After: "кино. Она", Start: 6 } cap && cap.CapitalsOnly(cap.Start),
                "late sentence check revalidates the whole suffix and selects only the initial");
            expect(capitals.CapitalOnSpace("я")?.After == "кино. Я", "short delayed capital");
            expect(!capitals.ConfirmsCapital([1, 8], confirmed), "new active field after delayed answer");
            expect(!capitals.ConfirmsCapital(field, Task.FromResult(new TextInputGuard.Match([1, 8], true))),
                "stale delayed sentence field");
            expect(!capitals.ConfirmsCapital(field, Task.FromResult(new TextInputGuard.Match(field, false))),
                "ignore changed sentence prefix");
            foreach (var excluded in new[] { "", "!", "Она", "abc", "один два", "логин@почта" })
                expect(capitals.CapitalOnSpace(excluded) is null, $"skip invalid initial [{excluded}]");
            expect(capitals.Plan("Пожалуста", true, null, field)?.After == "Пожалуйста", "new sentence spelling");
            expect(capitals.Plan("пожалуста", true, null, field)?.After == "пожалуйста", "spelling in case-limited field");
            expect(capitals.CapitalAfter('о', [1, 8]) is null, "capitalization tied to original field");
            expect(capitals.CapitalAfter('i', field) is null, "no English keystroke rewrite");
            expect(capitals.CapitalAfter('Э', field) is null, "manual uppercase untouched");
            capitals.Remember("Забронировать", true, field);
            expect(capitals.CapitalAfter('с', field) is null, "one capital per sentence");
            capitals.Applied("мы приехали! ", true, field, finish: true);
            expect(capitals.CapitalAfter('с', field)?.Upper == 'С', "capital after double space");
            capitals.Remember("придёшь?", true, field);
            expect(capitals.CapitalAfter('я', field)?.Upper == 'Я', "one letter start");
            expect(capitals.CapitalAfter('ё', field)?.Upper == 'Ё', "letter yo");
            capitals.Clear();
            expect(capitals.CapitalAfter('у', field) is null, "clear after moved caret");
            foreach (string end in new[] { "ул.", "руб.", "г.", "др.", "А.", "пример,", "v2.0.", "123.",
                "янв.", "февр.", "авг.", "сент.", "дек.", "акад." })
            {
                capitals.Remember(end, true, field);
                expect(capitals.CapitalAfter('у', field) is null, $"ignore abbreviation or fragment [{end}]");
            }
            capitals.Remember("готово.", true, field);
            capitals.CapitalizeAfterStop = false;
            expect(capitals.CapitalAfter('с', field) is null, "capitalization disabled");
            expect(!capitals.ConfirmsCapital(field, confirmed) && capitals.CapitalOnSpace("снова") is null, "cancel late capital when disabled");
        }
        writer.Remember("он учиться", true, field);
        expect(writer.Finish(field)?.After == "он учится. ", "explicit finish resolves ambiguous soft sign");
        writer.Remember("подруга сейчас учиться в", true, field, restart: true);
        expect(writer.Plan("китае", true, null, field, places: false) is null, "case-limited field keeps lowercase");
        expect(writer.Plan("китае.", true, null, field, places: false)?.After == "подруга сейчас учится в китае.",
            "case-limited field still checks grammar");
        expect(writer.Plan("Китае", true, null, field) == null, "more context needed for inverted infinitive");
        expect(writer.Plan("китае,", true, null, field)?.After == "подруга сейчас учиться в Китае,", "comma can start a parenthesis");
        writer.Remember("подруга сейчас учиться в Китае, и", true, field, restart: true);
        expect(writer.Plan("она", true, null, field)?.After == "подруга сейчас учится в Китае, и она", "new subject confirms clause");
        writer.Remember("подруга сейчас учиться в", true, field, restart: true);
        writer.Remember("Китае", true, field);
        expect(writer.Finish(field)?.After == "подруга сейчас учится в Китае. ", "double space confirms study");
        expect(writer.Plan("не", true, null, field) == null, "possible inverted negation");
        writer.Remember("не", true, field);
        expect(writer.Plan("хочет", true, null, field) == null, "inverted infinitive preserved");
        writer.Remember("он учиться пришёл", true, field, restart: true);
        expect(writer.Finish(field)?.After == "он учиться пришёл. ", "preserve infinitive when followed by purpose verb");
        writer.Remember("ты", true, field, restart: true);
        expect(writer.Plan("хочет", true, null, field) is null, "no growth combined with deletion in a filtered field");
        writer.Remember("мне очень нравится", true, field, restart: true);
        expect(writer.Plan("текст", true, "другое", field) is null, "layout correction wins");
        writer.Remember("одно", true, field, restart: true);
        expect(writer.Finish(field) is null, "no one-word expansion");
        writer.Remember("how are you", false, field, restart: true);
        expect(writer.Finish(field) is null, "do not punctuate English");
        writer.Remember("кто он", true, field, restart: true);
        writer.Mode = WritingMode.Off;
        expect(writer.Finish(field) is null, "disabled completion");
        using var small = new WritingAssistant(dictionary, WritingMode.Economy);
        small.Remember("один два три четыре пять шесть семь восемь девять десять", true, field);
        expect(small.Clipped && !small.NeedsPreview && !small.PunctuationLoaded, "economy memory and context bound");

        using var marks = new PunctuationContext();
        marks.Remember("я думаю что");
        expect(SpinWait.SpinUntil(() => marks.Read("я думаю что").Length == 3, 5000), "punctuation completed");
        marks.Preview("я думаю что", "завтра");
        expect(SpinWait.SpinUntil(() => marks.Read("я думаю что завтра").Length == 4, 5000), "preview completed");
        expect(marks.Read("я думаю что другая").Length == 3, "use only stable prefix after a changed preview");
        marks.Clear();
        expect(marks.Read("я думаю что завтра").Length == 0, "no stale punctuation on field switch");
        using var busy = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var latest = new LatestAnalysis<string, string>("Test.Punctuation", s =>
        {
            busy.Set();
            release.Wait(5000);
            return s;
        });
        var id = latest.Submit("old");
        expect(busy.Wait(5000), "worker started");
        latest.Clear();
        var other = latest.Submit("current");
        release.Set();
        expect(SpinWait.SpinUntil(() => latest.TryRead(other) == "current", 5000) && latest.TryRead(id) == null,
            "discard old in-flight outcome");
    }
}
