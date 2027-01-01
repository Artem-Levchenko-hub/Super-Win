using System.Runtime.InteropServices;

namespace PravVyd.Infrastructure;

/// <summary>Синтетический ввод: Ctrl+C (снять выделение) и Ctrl+V (вставить).</summary>
public static class InputSimulator
{
    internal const int ReplacementTag = 0x50565350;

    public static void SendCtrlC() => SendCtrlCombo(NativeMethods.VK_C);

    public static void SendCtrlV() => SendCtrlCombo(NativeMethods.VK_V);

    internal static bool TryLetter(char letter)
    {
        NativeMethods.INPUT[] keys = [UnicodeKey(letter, false), UnicodeKey(letter, true)];
        return NativeMethods.SendInput(2, keys, Marshal.SizeOf<NativeMethods.INPUT>()) >= 1;
    }

    /// <summary>Одна очередь ввода: между удалением, словом и пробелом не вклинится следующая буква.</summary>
    public static bool TryReplaceWord(string replacement, int? removeCount = null) =>
        Replace(replacement, removeCount ?? replacement.Length, 0, null);

    internal static bool TryReplaceFragment(WritingEdit edit, int offset, bool finish, bool arrows)
    {
        if (edit.Replacement(offset, finish) is not { } part) return false;
        if (arrows && part.Keep > 0)
        {
            if (part.Text.Length == 0)
                return Replace("", part.Remove, part.Keep, part.Mark);
            // При включённом Insert нельзя вводить букву перед сохранённым словом:
            // выделяем только заменяемый символ. Иначе применяем исходный способ с конца.
            if (!finish && part.Remove == 1 && part.Text.Length == 1)
                return TrySubstitutions(edit, offset);
        }
        return TryReplaceWord(finish ? edit.After[offset..^1] : edit.After[offset..], edit.Before.Length - offset);
    }

    private static bool Replace(string replacement, int remove, int keep, char? mark)
    {
        if (remove is < 0 or > 64 || replacement.Length > 72)
            return false;
        var inputs = new NativeMethods.INPUT[(keep * 2 + remove + replacement.Length + (mark.HasValue ? 3 : 1)) * 2];
        var pos = 0;
        void Press(ushort vk)
        {
            inputs[pos++] = Key(vk, false, ReplacementTag);
            inputs[pos++] = Key(vk, true, ReplacementTag);
        }
        if (mark.HasValue) Press(NativeMethods.VK_BACK); // последний пробел
        for (int i = 0; i < keep; i++) Press(NativeMethods.VK_LEFT);
        for (int i = 0; i < remove; i++) Press(NativeMethods.VK_BACK);
        foreach (var ch in replacement)
        {
            inputs[pos++] = UnicodeKey(ch, keyUp: false);
            inputs[pos++] = UnicodeKey(ch, keyUp: true);
        }
        for (int i = 0; i < keep; i++) Press(NativeMethods.VK_RIGHT);
        if (mark is char end)
        {
            inputs[pos++] = UnicodeKey(end, false);
            inputs[pos++] = UnicodeKey(end, true);
        }
        Press(NativeMethods.VK_SPACE);

        // Если Windows заблокировала ввод, отдаём исходный пробел приложению.
        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        return sent >= inputs.Length - 1;
    }

    // В WPF режим замены мог быть включён до запуска службы. Место для
    // знака уже есть в конце — принятый пробел. Переносим буквы справа
    // налево, выделяя по одному символу. Даже при медленной обработке
    // клавиш фрагмент целиком не исчезает. Ещё один пробел вводим в конце.
    internal static NativeMethods.INPUT[] WpfSentenceKeys(WritingEdit edit, bool titleFirst)
    {
        int offset = edit.Start;
        if (!edit.Live || !edit.SentenceStart(offset) && !edit.SentenceMark(offset)) return [];
        int start = titleFirst ? 0 : offset;
        if (edit.Before.Length - start is < 2 or > WritingEdit.MaxLiveSuffix) return [];
        string before = edit.Before + " ";
        // Вначале переносим исходную букву. Если поле откажется принять
        // заглавную, выделенной останется та же строчная.
        int title = edit.SentenceStart(offset) ? offset + 2 : -1;
        char Moved(int i) => i == title ? before[i - 1] :
            i == 0 ? char.ToUpperInvariant(before[0]) : edit.After[i];
        bool WordStart(int i) => i > offset && before[i - 1] == ' ';
        int length = before.Length - start;
        int count = length * 4 + 2 + (title >= 0 ? 6 : 0);
        for (int i = start; i < before.Length; i++)
        {
            // Шаг клавиши должен соответствовать одному символу.
            if (!char.IsAsciiLetter(before[i]) && before[i] is not (>= 'А' and <= 'я' or 'Ё' or 'ё' or ' ' or ',' or '-' or '—' or ':'))
                return [];
            // При сдвиге удвоенной буквы («класс») временно возникнет
            // третья. Маска может её отвергнуть и исказить слово. Решаем
            // до отправки первого события. Начало до точки не сдвигается.
            // На месте старого пробела временно соприкасаются также
            // последняя и первая буквы соседних слов («макет текста»).
            int previous = i - (WordStart(i) ? 2 : 1);
            if (previous > offset && char.ToLowerInvariant(before[i]) == char.ToLowerInvariant(before[previous]))
                return [];
            if (WordStart(i))
            {
                if (before[i] == ' ' || Moved(i - 1) == ' ') return [];
                count += 8;
            }
            if (before[i] != Moved(i)) count += 6;
        }
        var inputs = new NativeMethods.INPUT[count];
        int pos = 0;
        void Press(ushort vk)
        {
            inputs[pos++] = Key(vk, false, ReplacementTag);
            inputs[pos++] = Key(vk, true, ReplacementTag);
        }
        void Change(char ch)
        {
            inputs[pos++] = Key(NativeMethods.VK_SHIFT, false, ReplacementTag);
            Press(NativeMethods.VK_LEFT);
            inputs[pos++] = Key(NativeMethods.VK_SHIFT, true, ReplacementTag);
            inputs[pos++] = UnicodeKey(ch, false);
            inputs[pos++] = UnicodeKey(ch, true);
        }
        void ChangeAt(int i)
        {
            char ch = Moved(i);
            if (before[i] != ch) Change(ch);
            if (i == title) Change(edit.After[i]);
            Press(NativeMethods.VK_LEFT);
        }
        for (int i = before.Length - 1; i >= start; i--)
        {
            // Сначала занимаем старый разделитель. Иначе два соседних
            // пробела на короткое время могут нарушить маску редактора.
            if (WordStart(i))
            {
                Press(NativeMethods.VK_LEFT);
                ChangeAt(i - 1);
                Press(NativeMethods.VK_RIGHT);
                Press(NativeMethods.VK_RIGHT);
                ChangeAt(i);
                Press(NativeMethods.VK_LEFT);
                i--;
                continue;
            }
            ChangeAt(i);
        }
        for (int i = 0; i < length; i++) Press(NativeMethods.VK_RIGHT);
        Press(NativeMethods.VK_SPACE);
        return pos == inputs.Length ? inputs : [];
    }

    // После проверки каретки в конце поля возвращаем только изменившийся
    // хвост. В режиме Insert ввод знака перед оставшимися буквами затёр бы
    // пробел и сдвинул бы следующую правку на один символ.
    internal static bool TrySentence(WritingEdit edit, bool afterSpace, bool titleFirst, bool wpf = false)
    {
        if (wpf)
        {
            if (!afterSpace) return false;
            var inputs = WpfSentenceKeys(edit, titleFirst);
            return inputs.Length > 0 && NativeMethods.SendInput((uint)inputs.Length, inputs,
                Marshal.SizeOf<NativeMethods.INPUT>()) >= inputs.Length - 1;
        }
        int offset = edit.Start;
        if (!edit.Live || !edit.SentenceStart(offset) && !edit.SentenceMark(offset)) return false;
        int start = titleFirst ? 0 : offset;
        int suffix = edit.Before.Length - start;
        if (suffix is < 2 or > WritingEdit.MaxLiveSuffix) return false;
        string text = titleFirst ? char.ToUpperInvariant(edit.After[0]) + edit.After[1..] : edit.After[offset..];
        return TryReplaceWord(text, suffix + (afterSpace ? 1 : 0));
    }

    // В полях с маской и браузерах лимит может быть недоступен. Не удаляем хвост,
    // чтобы отказ редактора принять ещё один символ не уничтожал уже набранные буквы.
    internal static bool TryInsertions(WritingEdit edit, int offset, bool appendSpace, bool wpf)
    {
        var inputs = InsertionKeys(edit, offset, appendSpace, wpf);
        return inputs.Length > 0 && NativeMethods.SendInput((uint)inputs.Length, inputs,
            Marshal.SizeOf<NativeMethods.INPUT>()) >= inputs.Length - 1;
    }

    internal static NativeMethods.INPUT[] InsertionKeys(WritingEdit edit, int offset, bool appendSpace, bool wpf)
    {
        var suffix = edit.Before.Length - offset;
        int added = edit.After.Length - edit.Before.Length;
        if (suffix is < 0 or > RussianPunctuation.MaxSuffix || !edit.InsertionsOnly(offset))
            return [];
        // WPF может уже находиться в режиме замены при запуске. Один
        // знак перед пробелом не заденет букв. У второго знака позиция
        // зависит от того, был ли принят первый и сдвинулся ли текст.
        if (wpf && (added != 1 || suffix == 0 || edit.Before[offset] != ' ' ||
            edit.After[offset] is not (',' or '.' or '?' or '!' or ':') ||
            !edit.Before.AsSpan(offset).SequenceEqual(edit.After.AsSpan(offset + 1)))) return [];
        var inputs = new NativeMethods.INPUT[4 * suffix + 2 * added + (appendSpace ? 2 : 0)];
        int pos = 0;
        void Press(ushort vk)
        {
            inputs[pos++] = Key(vk, false, ReplacementTag);
            inputs[pos++] = Key(vk, true, ReplacementTag);
        }
        for (int i = 0; i < suffix; i++) Press(NativeMethods.VK_LEFT);
        int original = offset;
        // По исходным буквам проходим стрелкой. Печатаем только новые знаки.
        for (int i = offset; i < edit.After.Length; i++)
        {
            var ch = edit.After[i];
            if (original < edit.Before.Length && ch == edit.Before[original])
            {
                Press(NativeMethods.VK_RIGHT);
                original++;
            }
            else
            {
                inputs[pos++] = UnicodeKey(ch, false);
                inputs[pos++] = UnicodeKey(ch, true);
            }
        }
        if (appendSpace) Press(NativeMethods.VK_SPACE);
        return inputs[..pos];
    }

    // Если редактор отверг символ, исходный всё ещё выделен. Стрелка влево
    // в обоих случаях возвращает каретку к началу заменяемого символа.
    internal static bool TrySubstitutions(WritingEdit edit, int offset, bool afterSpace = false)
    {
        var inputs = SubstitutionKeys(edit, offset, afterSpace);
        return inputs.Length > 0 && NativeMethods.SendInput((uint)inputs.Length, inputs,
            Marshal.SizeOf<NativeMethods.INPUT>()) >= inputs.Length - 1;
    }

    internal static NativeMethods.INPUT[] SubstitutionKeys(WritingEdit edit, int offset, bool afterSpace)
    {
        int suffix = edit.Before.Length - offset;
        if (offset < 0 || suffix is <= 0 or > RussianPunctuation.MaxSuffix || edit.Before.Length != edit.After.Length)
            return [];
        if (afterSpace && !edit.RevisesComma(offset)) return [];
        var inputs = new NativeMethods.INPUT[12 * suffix + (afterSpace ? 4 : 2)];
        int pos = 0;
        void Press(ushort vk)
        {
            inputs[pos++] = Key(vk, false, ReplacementTag);
            inputs[pos++] = Key(vk, true, ReplacementTag);
        }
        if (afterSpace) Press(NativeMethods.VK_LEFT);
        for (int i = 0; i < suffix; i++) Press(NativeMethods.VK_LEFT);
        for (int i = offset; i < edit.After.Length; i++)
        {
            if (edit.Before[i] != edit.After[i])
            {
                inputs[pos++] = Key(NativeMethods.VK_SHIFT, false, ReplacementTag);
                Press(NativeMethods.VK_RIGHT);
                inputs[pos++] = Key(NativeMethods.VK_SHIFT, true, ReplacementTag);
                inputs[pos++] = UnicodeKey(edit.After[i], false);
                inputs[pos++] = UnicodeKey(edit.After[i], true);
                Press(NativeMethods.VK_LEFT);
            }
            Press(NativeMethods.VK_RIGHT);
        }
        if (afterSpace) Press(NativeMethods.VK_RIGHT);
        else Press(NativeMethods.VK_SPACE);
        return inputs[..pos];
    }

    private static NativeMethods.INPUT UnicodeKey(char ch, bool keyUp) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = 0,
                wScan = ch,
                dwExtraInfo = ReplacementTag,
                dwFlags = NativeMethods.KEYEVENTF_UNICODE | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0),
            },
        },
    };

    private static void SendCtrlCombo(ushort key)
    {
        NativeMethods.INPUT[] inputs =
        {
            KeyDown(NativeMethods.VK_CONTROL),
            KeyDown(key),
            KeyUp(key),
            KeyUp(NativeMethods.VK_CONTROL),
        };

        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static NativeMethods.INPUT KeyDown(ushort vk) => Key(vk, keyUp: false);

    private static NativeMethods.INPUT KeyUp(ushort vk) => Key(vk, keyUp: true);

    private static NativeMethods.INPUT Key(ushort vk, bool keyUp, int tag = 0) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = vk,
                dwFlags = (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0) |
                    (vk is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0),
                dwExtraInfo = tag,
            },
        },
    };
}
