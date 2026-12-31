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
    public static bool TryReplaceWord(string replacement, int? removeCount = null)
    {
        // При правке орфографии и запятых длина исходного фрагмента может отличаться.
        var remove = removeCount ?? replacement.Length;
        if (remove is < 0 or > 64 || replacement.Length > 72)
            return false;
        var inputs = new NativeMethods.INPUT[(remove + replacement.Length + 1) * 2];
        var pos = 0;
        for (int i = 0; i < remove; i++)
        {
            inputs[pos++] = Key(NativeMethods.VK_BACK, keyUp: false, ReplacementTag);
            inputs[pos++] = Key(NativeMethods.VK_BACK, keyUp: true, ReplacementTag);
        }
        foreach (var ch in replacement)
        {
            inputs[pos++] = UnicodeKey(ch, keyUp: false);
            inputs[pos++] = UnicodeKey(ch, keyUp: true);
        }
        inputs[pos++] = Key(NativeMethods.VK_SPACE, keyUp: false, ReplacementTag);
        inputs[pos] = Key(NativeMethods.VK_SPACE, keyUp: true, ReplacementTag);

        // Если Windows заблокировала ввод, отдаём исходный пробел приложению.
        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        return sent >= inputs.Length - 1;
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

    // Выделяем только заменяемую букву. Если редактор отверг заглавную, исходная всё ещё
    // выделена. Стрелка влево в обоих случаях возвращает каретку к началу этой буквы.
    internal static bool TryCapitals(WritingEdit edit, int offset)
    {
        int suffix = edit.Before.Length - offset;
        if (suffix is <= 0 or > RussianPunctuation.MaxSuffix || !edit.CapitalsOnly(offset)) return false;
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
