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

    // После проверки каретки в конце поля возвращаем только изменившийся
    // хвост. В режиме Insert ввод знака перед оставшимися буквами затёр бы
    // пробел и сдвинул бы следующую правку на один символ.
    internal static bool TrySentence(WritingEdit edit, bool afterSpace, bool titleFirst)
    {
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
    internal static bool TryInsertions(WritingEdit edit, int offset, bool appendSpace)
    {
        var suffix = edit.Before.Length - offset;
        int added = edit.After.Length - edit.Before.Length;
        if (suffix is < 0 or > RussianPunctuation.MaxSuffix || !edit.InsertionsOnly(offset))
            return false;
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
        return NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>())
            >= inputs.Length - 1;
    }

    // Если редактор отверг символ, исходный всё ещё выделен. Стрелка влево
    // в обоих случаях возвращает каретку к началу заменяемого символа.
    internal static bool TrySubstitutions(WritingEdit edit, int offset)
    {
        int suffix = edit.Before.Length - offset;
        if (offset < 0 || suffix is <= 0 or > RussianPunctuation.MaxSuffix || edit.Before.Length != edit.After.Length)
            return false;
        var inputs = new NativeMethods.INPUT[12 * suffix + 2];
        int pos = 0;
        void Press(ushort vk)
        {
            inputs[pos++] = Key(vk, false, ReplacementTag);
            inputs[pos++] = Key(vk, true, ReplacementTag);
        }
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
        Press(NativeMethods.VK_SPACE);
        return NativeMethods.SendInput((uint)pos, inputs, Marshal.SizeOf<NativeMethods.INPUT>()) >= pos - 1;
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
