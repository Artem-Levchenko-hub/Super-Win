using System.Runtime.InteropServices;

namespace PravVyd.Infrastructure;

/// <summary>Синтетический ввод: Ctrl+C (снять выделение) и Ctrl+V (вставить).</summary>
public static class InputSimulator
{
    internal const int ReplacementTag = 0x50565350;

    public static void SendCtrlC() => SendCtrlCombo(NativeMethods.VK_C);

    public static void SendCtrlV() => SendCtrlCombo(NativeMethods.VK_V);

    /// <summary>Одна очередь ввода: между удалением, словом и пробелом не вклинится следующая буква.</summary>
    public static bool TryReplaceWord(string replacement)
    {
        // Каждая клавиша в обеих поддерживаемых раскладках даёт ровно один символ.
        var inputs = new NativeMethods.INPUT[replacement.Length * 4 + 2];
        var pos = 0;
        for (int i = 0; i < replacement.Length; i++)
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
                dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0,
                dwExtraInfo = tag,
            },
        },
    };
}
