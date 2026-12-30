using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace PravVyd.Infrastructure;

/// <summary>Глобальный mouse-hook. Drag-выделение (зажал → провёл → отпустил) → показываем панель у курсора;
/// клик мимо панели → прячем. Не читает само выделение — лишь распознаёт жест.</summary>
public sealed class SelectionWatcher : IDisposable
{
    private const int DragThresholdSquaredPx = 36; // (6px)^2 — мельче считаем обычным кликом, не выделением

    private readonly Func<int, int, bool> _insidePill;
    private readonly Action<int, int> _onSelection;
    private readonly Action _onDismiss;
    private readonly Dispatcher _dispatcher;
    private readonly NativeMethods.LowLevelMouseProc _proc; // держим ссылку — иначе GC соберёт делегат

    private IntPtr _hook;
    private int _downX;
    private int _downY;
    private bool _downInside;
    private bool _hasDown;

    public bool Enabled { get; set; } = true;
    public event Action? PointerPressed;

    public SelectionWatcher(Dispatcher hookDispatcher, Func<int, int, bool> insidePill,
        Action<int, int> onSelection, Action onDismiss)
    {
        _insidePill = insidePill;
        _onSelection = onSelection;
        _onDismiss = onDismiss;
        _dispatcher = Application.Current.Dispatcher;
        _proc = HookCallback;
        _hook = hookDispatcher.Invoke(() => NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_MOUSE_LL, _proc, NativeMethods.GetModuleHandle(null), 0));
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = (int)wParam;
            if (message is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_XBUTTONDOWN)
                PointerPressed?.Invoke();

            if (message is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_LBUTTONUP)
            {
                var pt = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam).pt;
                _dispatcher.BeginInvoke(() => HandleSelection(message, pt.x, pt.y));
            }
        }

        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    // Проверка попадания в панель и весь жест остаются на UI-потоке WPF.
    private void HandleSelection(int message, int x, int y)
    {
        if (!Enabled)
        {
            _hasDown = false;
            return;
        }
        if (message == NativeMethods.WM_LBUTTONDOWN)
        {
            _downX = x;
            _downY = y;
            _downInside = _insidePill(x, y);
            _hasDown = true;
            if (!_downInside)
                _onDismiss();
        }
        else if (_hasDown)
        {
            _hasDown = false;
            var dx = x - _downX;
            var dy = y - _downY;
            if (!_downInside && dx * dx + dy * dy >= DragThresholdSquaredPx)
                _onSelection(x, y);
        }
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero)
            return;

        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}
