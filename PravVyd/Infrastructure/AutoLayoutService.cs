using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using PravVyd.Settings;

namespace PravVyd.Infrastructure;

/// <summary>Исправляет текущее слово по пробелу и запрашивает смену раскладки у поля ввода.</summary>
public sealed class AutoLayoutService : IDisposable
{
    private const int English = 0x09;
    private const int Russian = 0x19;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly Dispatcher _dispatcher;
    private readonly AutoLayoutWord _word;
    private readonly TextInputGuard _guard = new();
    private IntPtr _hook;
    private volatile bool _enabled;
    private int _revision;
    private int _inputRevision;
    private InputTarget _target;
    private uint? _start;
    private uint? _afterReplacement;
    private int? _learningSession;

    public bool IsAvailable => _hook != IntPtr.Zero;
    internal Dispatcher HookDispatcher => _dispatcher;
    internal LearnedWords? Learning { get; }
    internal int InputRevision => Volatile.Read(ref _inputRevision);

    public bool Enabled
    {
        get => _enabled;
        set
        {
            Invalidate();
            _enabled = value;
        }
    }

    public AutoLayoutService(AppSettings settings, WordDictionary dict)
    {
        Enabled = settings.AutoLayoutFix;
        _word = new AutoLayoutWord(dict);
        Learning = dict.Learning;
        _proc = HookCallback;

        // Хук должен обслуживать свою очередь даже во время тяжёлого превью на UI-потоке.
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _hook = NativeMethods.SetWindowsHookEx(
                NativeMethods.WH_KEYBOARD_LL, _proc, NativeMethods.GetModuleHandle(null), 0);
            ready.SetResult(dispatcher);
            try
            {
                Dispatcher.Run();
            }
            finally
            {
                if (_hook != IntPtr.Zero)
                    NativeMethods.UnhookWindowsHookEx(_hook);
            }
        }) { IsBackground = true, Name = "AutoLayout" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = ready.Task.GetAwaiter().GetResult();
    }

    // Даже клик внутри того же поля может перенести курсор. Сам буфер трогает только поток хука.
    public void Invalidate()
    {
        Interlocked.Increment(ref _revision);
        Interlocked.Increment(ref _inputRevision);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (int)wParam is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN)
        {
            try
            {
                var injected = (Marshal.ReadInt32(lParam, 8) & NativeMethods.LLKHF_INJECTED) != 0;
                // Отменяем ожидающую ручную вставку при новом вводе, в том числе при снятии выделения.
                if (!injected)
                    Interlocked.Increment(ref _inputRevision);
                if (!Enabled || injected || (int)wParam == NativeMethods.WM_SYSKEYDOWN)
                {
                    if (Marshal.ReadIntPtr(lParam, 16) != InputSimulator.ReplacementTag)
                        Reset();
                }
                else if (OnKeyDown(Marshal.ReadInt32(lParam), Held(NativeMethods.VK_SHIFT),
                             (NativeMethods.GetKeyState(NativeMethods.VK_CAPITAL) & 1) != 0))
                    return new IntPtr(1);
            }
            catch
            {
                Reset();
            }
        }
        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void Reset()
    {
        _word.Reset();
        _afterReplacement = null;
        _start = null;
        _learningSession = null;
    }

    private bool OnKeyDown(int vk, bool shift, bool caps)
    {
        if (vk is NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT
            or NativeMethods.VK_CAPITAL)
            return false;

        if (Held(NativeMethods.VK_CONTROL) || Held(NativeMethods.VK_MENU)
            || Held(NativeMethods.VK_LWIN) || Held(NativeMethods.VK_RWIN)
            || (shift && vk == NativeMethods.VK_SPACE)
            || vk is not (NativeMethods.VK_BACK or NativeMethods.VK_SPACE
                or >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2))
        {
            Reset();
            return false;
        }

        var target = InputTarget.Current(Volatile.Read(ref _revision));
        if (target != _target)
        {
            Reset();
            _target = target;
        }
        if (target == default)
            return false;

        var pending = _afterReplacement;
        _afterReplacement = null;
        if (vk == NativeMethods.VK_BACK)
            _word.Backspace();
        else if (vk == NativeMethods.VK_SPACE)
            return TryCorrect(target);
        else
        {
            if (_word.IsEmpty)
            {
                _learningSession = Learning?.Session;
                if (target.IsEdit)
                    _start = pending ?? (NativeMethods.TryGetSelection(target.Focus, out var position, out _) ? position : null);
                _guard.Prepare();
            }
            _word.Append(vk, shift, caps);
        }
        return false;
    }

    private bool TryCorrect(InputTarget target)
    {
        var russian = Language(target.Layout) == Russian;
        var replacement = _word.Suggest(russian);
        var original = _word.Original(russian);
        _word.Reset();
        if (original is null || (replacement is null &&
            (_learningSession is null || !_word.CanLearn(original, russian))))
            return false;

        // Даже нативный Edit может скрывать пароль без ES_PASSWORD (например, MaskedTextBox).
        // Всегда проверяем защиту поля и фокус. Для обучения дополнительно сверяем само слово.
        if (!_guard.Matches(original, verifyText: !target.IsEdit || replacement is null))
            return false;
        // При быстром вводе последнее WM_CHAR может ещё ждать в очереди. Проверяем позицию
        // после UIA и непосредственно перед заменой. Поля с MaxLength могут принять лишь часть слова.
        if (target.IsEdit && (_start is null ||
            !NativeMethods.TryGetSelection(target.Focus, out var start, out var end) ||
            start != end || start != _start + original.Length))
            return false;

        // Считаем только проверенное слово, оставленное пользователем в исходной раскладке.
        // Результаты автозамены и синтетические клавиши не обучают словарь.
        if (replacement is null)
        {
            if (Enabled && target == InputTarget.Current(Volatile.Read(ref _revision)) && _learningSession is int session)
                Learning?.Observe(original, session);
            return false;
        }

        // Не откладываем Backspace в очередь UI: к тому моменту курсор уже может быть в другом поле.
        if (!TryGetHkl(russian ? English : Russian, out var layout)
            || !Enabled || target != InputTarget.Current(Volatile.Read(ref _revision))
            || !InputSimulator.TryReplaceWord(replacement))
            return false;

        // У следующего слова каретка ещё может находиться внутри предыдущей замены.
        // Переносим ожидаемую позицию только в то же поле с запрошенной раскладкой.
        // На следующем пробеле обязательно сверим её с фактической позицией.
        _target = target with { Layout = layout };
        _afterReplacement = target.IsEdit ? _start + (uint)replacement.Length + 1 : null;
        NativeMethods.PostMessage(target.Focus, NativeMethods.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
        return true;
    }

    private static bool Held(int key) => NativeMethods.GetAsyncKeyState(key) < 0;

    private static int Language(IntPtr layout) => (int)(layout.ToInt64() & 0x3FF);

    private static bool TryGetHkl(int lang, out IntPtr hkl)
    {
        var count = NativeMethods.GetKeyboardLayoutList(0, Array.Empty<IntPtr>());
        var layouts = new IntPtr[count];
        if (count > 0)
            NativeMethods.GetKeyboardLayoutList(layouts.Length, layouts);
        hkl = Array.Find(layouts, h => Language(h) == lang);
        return hkl != IntPtr.Zero;
    }

    private readonly record struct InputTarget(IntPtr Window, IntPtr Focus, IntPtr Layout, int Revision, bool IsEdit)
    {
        public static InputTarget Current(int revision)
        {
            if (!NativeMethods.TryGetForegroundInfo(out var info) || info.hwndMenuOwner != IntPtr.Zero
                || info.hwndMoveSize != IntPtr.Zero || !AcceptsText(info.hwndFocus, out var isEdit))
                return default;

            var tid = NativeMethods.GetWindowThreadProcessId(info.hwndFocus, out _);
            if (tid == 0)
                return default;
            var layout = NativeMethods.GetKeyboardLayout(tid);
            return Language(layout) is English or Russian
                ? new InputTarget(info.hwndActive, info.hwndFocus, layout, revision, isEdit)
                : default;
        }

        private static bool AcceptsText(IntPtr focus, out bool isEdit)
        {
            isEdit = false;
            var name = new StringBuilder(128);
            if (NativeMethods.GetClassName(focus, name, name.Capacity) == 0)
                return false;
            var cls = name.ToString();
            if (cls.Equals("Edit", StringComparison.OrdinalIgnoreCase)
                || cls.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)
                || cls.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)
                || cls.StartsWith("WindowsForms10.RichEdit", StringComparison.OrdinalIgnoreCase))
            {
                isEdit = true;
                const int skip = NativeMethods.ES_PASSWORD | NativeMethods.ES_READONLY | NativeMethods.ES_NUMBER;
                return (NativeMethods.GetWindowLong(focus, NativeMethods.GWL_STYLE) & skip) == 0;
            }
            return cls is not ("Button" or "SysListView32" or "SysTreeView32" or "DirectUIHWND");
        }
    }

    public void Dispose()
    {
        Enabled = false;
        _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
    }
}
