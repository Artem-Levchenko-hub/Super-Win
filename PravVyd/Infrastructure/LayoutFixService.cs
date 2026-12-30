namespace PravVyd.Infrastructure;

/// <summary>Ctrl+Alt+R — перекладывает выделенный текст в правильную раскладку и вставляет на место.</summary>
internal sealed class LayoutFixService
{
    private readonly SelectionCapture _capture;
    private readonly ClipboardService _clipboard;
    private readonly Action<string>? _notify;
    private readonly LearnedWords _learning;
    private readonly Func<int> _inputRevision;
    private readonly TextInputGuard _guard = new();
    private bool _busy;

    public LayoutFixService(GlobalHotkeys hotkeys, SelectionCapture capture, ClipboardService clipboard,
        Action<string> notify, LearnedWords learning, Func<int> inputRevision)
    {
        _learning = learning;
        _inputRevision = inputRevision;
        _capture = capture;
        _clipboard = clipboard;
        _notify = notify;
        hotkeys.Register(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, NativeMethods.VK_R, () => _ = FixAsync());
    }

    private async Task FixAsync()
    {
        if (_busy)
            return;

        _busy = true;
        try
        {
            if (!NativeMethods.TryGetForegroundInfo(out var source))
                return;
            var revision = _inputRevision();
            bool SameWindow() => revision == _inputRevision() && NativeMethods.TryGetForegroundInfo(out var current) &&
                current.hwndActive == source.hwndActive && current.hwndFocus == source.hwndFocus;
            var session = _learning.Session;
            _guard.Prepare();
            // Клик отменяет операцию. Внутри одного окна проверяем и логическое поле ввода.
            async Task<bool> SameFieldAsync() => SameWindow() &&
                await _guard.SameFieldAsync().WaitAsync(TimeSpan.FromMilliseconds(400)) && SameWindow();

            // Не посылаем Ctrl+C, пока ещё зажата комбинация Ctrl+Alt+R.
            for (int i = 0; i < 50; i++)
            {
                if (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) >= 0 &&
                    NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) >= 0)
                    break;
                if (i == 49)
                    return;
                await Task.Delay(20);
            }
            if (!await SameFieldAsync())
                return;
            var text = await _capture.CaptureAsync();
            if (string.IsNullOrEmpty(text))
            {
                _notify?.Invoke("Выделите текст");
                return;
            }

            var converted = LayoutConverter.Convert(text);
            if (converted == text || !await SameFieldAsync())
                return;

            if (!_clipboard.SetText(converted))
                return;
            var sequence = NativeMethods.GetClipboardSequenceNumber();
            await Task.Delay(40);
            if (!await SameFieldAsync() || sequence != NativeMethods.GetClipboardSequenceNumber())
                return;
            InputSimulator.SendCtrlV();

            // Ручная правка — сильный сигнал только после проверки результата в том же поле.
            if (session is int id && LearnedWords.Candidate(converted, manual: true) is not null)
            {
                await Task.Delay(120);
                if (SameWindow() && await _guard.MatchesAsync(converted).WaitAsync(TimeSpan.FromMilliseconds(400)) && SameWindow())
                    _learning.Observe(converted, id, manual: true);
            }
        }
        catch (TimeoutException)
        {
            // Редактор не ответил. Не продолжаем операцию в непроверенном поле.
        }
        catch (Exception ex)
        {
            _notify?.Invoke("Раскладка: " + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }
}
