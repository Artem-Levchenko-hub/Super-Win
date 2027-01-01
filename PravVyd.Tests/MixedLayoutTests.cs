using PravVyd.Infrastructure;

internal static class MixedLayoutTests
{
    public static void Run(Action<bool, string> expect)
    {
        var word = new AutoLayoutWord(new WordDictionary());

        void Press(string keys, bool russian)
        {
            foreach (char key in keys)
            {
                var (vk, shift) = key switch
                {
                    ',' => (0xBC, false),
                    '.' => (0xBE, false),
                    '_' => (0xBD, true),
                    '@' => ('2', true),
                    _ => (char.ToUpperInvariant(key), char.IsUpper(key))
                };
                word.Append(vk, shift, caps: false, russian);
            }
        }

        void Check(string leading, string trailing, bool russian, MixedLayoutEdit? expected)
        {
            word.Reset();
            Press(leading, russian);
            word.MarkLayoutChange();
            Press(trailing, !russian);
            expect(word.SuggestMixed() == expected, $"Смена раскладки внутри {leading}|{trailing}");
            expect(word.Suggest(!russian) is null, $"Обычная смена не срабатывает на {leading}|{trailing}");
            if (expected is { } correction)
            {
                var input = new WritingEdit(correction.Original, correction.Corrected);
                var keys = InputSimulator.SubstitutionKeys(input, correction.Offset, false);
                int changes = input.Before.Where((c, i) => c != input.After[i]).Count();
                expect(keys.Length > 0 && keys.All(e => e.u.ki.wVk != NativeMethods.VK_BACK) &&
                    keys.Count(e => e.u.ki.wVk == 0) == changes * 2 &&
                    keys.Count(e => e.u.ki.wVk == NativeMethods.VK_SPACE) == 2,
                    $"Только выделение изменяемых букв в {leading}|{trailing}");
            }
        }

        Check("eybrfkmy", "sq", true, new("уникальнsq", "уникальный", 8, true));
        Check("Eybrfkmy", "sq", true, new("Уникальнsq", "Уникальный", 8, true));
        Check("rjnjh", "sq", true, new("которsq", "который", 5, true));
        Check("rhfcbd", "sq", true, new("красивsq", "красивый", 6, true));
        Check("hf,jnf", "tn", true, new("работаtn", "работает", 6, true));
        Check("ghbd", "tn", true, new("привtn", "привет", 4, true));
        Check("gh", "bdtn", false, new("ghивет", "привет", 0, true));
        Check("ct", "ujlyz", false, new("ctгодня", "сегодня", 0, true));
        Check("Hell", "o", false, new("Hellщ", "Hello", 4, false));
        Check("w", "orld", true, new("цorld", "world", 0, false));

        Check("eybrfkmy", "", true, null);
        Check("e", "sq", true, null);
        Check("eybrfkmy", "dr", true, null);
        Check("ghbdtn", "api", true, null);
        Check("C,th", "ID", true, null);
        Check("eybrfkmy", "SQ", true, null);
        Check("eybrfkmy", "sq3", true, null);
        Check("eybrfkmy", "sq@site", true, null);
        Check("eybrfkmy", "sq.", true, null);
        Check("eybrfkmy", "_sq", true, null);
        Check(new string('e', 41), "sq", true, null);

        word.Reset();
        Press("eybr", true);
        word.MarkLayoutChange();
        Press("fk", false);
        word.MarkLayoutChange();
        Press("mysq", true);
        expect(word.SuggestMixed() is null, "Два перехода внутри слова не считаются одним сбоем");

        word.Reset();
        Press("eybrfkmy", true);
        word.MarkLayoutChange();
        Press("sa", false);
        word.Backspace();
        Press("q", false);
        expect(word.SuggestMixed() == new MixedLayoutEdit("уникальнsq", "уникальный", 8, true),
            "Backspace заменяет позицию последней клавиши");
        while (!word.IsEmpty) word.Backspace();
        Press("hello", true);
        expect(!word.LayoutChanged && word.Suggest(russian: true) == "hello",
            "После удаления слова обычное переключение RU → EN работает");
        word.Reset();
        Press("ghbdtn", false);
        expect(word.SuggestMixed() is null && word.Suggest(russian: false) == "привет",
            "Обычное переключение EN → RU работает");

        const string mixed = "уникальнsq";
        expect(TextInputGuard.MatchesMixedToken(mixed, mixed, fromStart: true), "Точное слово с начала поля");
        expect(TextInputGuard.MatchesMixedToken(" " + mixed, mixed, fromStart: false), "Точное отдельное слово");
        expect(TextInputGuard.MatchesMixedToken("\u00a0" + mixed, mixed, fromStart: false), "Граница слова NBSP");
        expect(!TextInputGuard.MatchesMixedToken(mixed, mixed, fromStart: false), "Суффикс без известной границы");
        expect(!TextInputGuard.MatchesMixedToken("уникальнSq", mixed, fromStart: true), "Регистр суффикса различается");
        expect(!TextInputGuard.MatchesMixedToken(" " + mixed + " ", mixed, fromStart: false), "Каретка после пробела");
        foreach (char prefix in "./@`_'\t")
            expect(!TextInputGuard.MatchesMixedToken(prefix + mixed, mixed, fromStart: false),
                $"Нет отдельного токена после символа {(int)prefix}");
        foreach (string kind in new[] { "emailInput", "passwordBox", "addressBar", "Monaco-editor", "cm-content" })
            expect(TextInputGuard.RestrictedMixedInput(kind), $"Служебное поле {kind} защищено");
        expect(!TextInputGuard.RestrictedMixedInput("ProseMirror"), "Поле сообщения допускает проверку");

        var target = new AutoLayoutService.InputTarget((IntPtr)1, (IntPtr)2, (IntPtr)3, 4, true);
        expect(target.SameEditor(target with { Layout = (IntPtr)5 }), "Смена раскладки сохраняет редактор");
        expect(!target.SameEditor(target with { Focus = (IntPtr)5 }), "Другое поле в окне");
        expect(!target.SameEditor(target with { Window = (IntPtr)5 }), "Другое окно");
        expect(!target.SameEditor(target with { Revision = 5 }), "Инвалидация после клика");
        expect(!default(AutoLayoutService.InputTarget).SameEditor(default), "Отклонение неизвестного поля");
    }
}
