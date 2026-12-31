using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace PravVyd.Infrastructure;

/// <summary>Проверка активного элемента и слова перед курсором через UI Automation.</summary>
internal sealed class TextInputGuard
{
    public Task<Match>? Origin { get; private set; }
    private Task _pending = Task.CompletedTask;
    private bool _firstCheck = true;

    // Получаем свойства вместе с фокусом в одном запросе UIA. Даже короткое «в» должно
    // успеть подтвердить поле до пробела. Между нажатиями свойства не переиспользуем.
    private static AutomationElement? ReadField(bool checkNavigation = false)
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element };
        request.Add(AutomationElement.IsPasswordProperty);
        request.Add(AutomationElement.IsEnabledProperty);
        if (checkNavigation)
        {
            request.Add(AutomationElement.FrameworkIdProperty);
            request.Add(AutomationElement.ControlTypeProperty);
        }
        using var active = request.Activate();
        var field = AutomationElement.FocusedElement;
        return field is not null && !field.Cached.IsPassword && field.Cached.IsEnabled ? field : null;
    }

    // В браузере несколько полей ввода делят один HWND. Сравниваем также идентификатор
    // элемента, полученный при начале слова. Запросы к редактору исполняются вне хука.
    public void Prepare()
    {
        Origin = null;
        if (!_pending.IsCompleted)
            return;
        Origin = Task.Run(() =>
        {
            try
            {
                var field = ReadField();
                return field is null ? default : new Match(field.GetRuntimeId(), true);
            }
            catch (Exception)
            {
                return default;
            }
        });
        _pending = Origin;
    }

    internal readonly record struct Match(int[]? Field, bool PrefixMatches, bool? LeftToRight = null);
    public int[]? ReadyField => Origin is { IsCompletedSuccessfully: true } ? Origin.Result.Field : null;

    public Match Verify(string original, bool verifyText, string prefix, int[]? previousField,
        out Task<Match>? delayed, bool endOnly = false)
    {
        // Даже в нативном Edit замена нескольких слов требует точного совпадения всего суффикса.
        var query = QueryAsync(verifyText || prefix.Length > 0 ? original : null, prefix, previousField, endOnly);
        var timeout = endOnly ? 60 : _firstCheck || original == " " ? 120 : prefix.Length > 0 ? 90 : 60;
        _firstCheck = false;
        delayed = query.Wait(timeout) ? null : query;
        return delayed is null ? query.Result : default;
    }

    public async Task<bool> SameFieldAsync() => (await QueryAsync(null).ConfigureAwait(false)).Field is not null;

    public async Task<bool> MatchesAsync(string original) =>
        (await QueryAsync(original).ConfigureAwait(false)).Field is not null;

    private Task<Match> QueryAsync(string? original, string prefix = "", int[]? previousField = null, bool endOnly = false)
    {
        // Зависший редактор не должен блокировать клавиатуру и накапливать запросы.
        var origin = Origin;
        if (origin is null)
            return Task.FromResult(default(Match));
        var query = Task.Run(async () =>
        {
            if ((await origin.ConfigureAwait(false)).Field is not { } id) return default;
            var expected = id.AsSpan().SequenceEqual(previousField) ? prefix : "";
            var match = Check(original, id, expected, endOnly, out var incomplete);
            // WPF и Chromium могут ещё обрабатывать предыдущую автозамену или пробел.
            // Повторно сверяем всё поле в пределах исходного лимита времени.
            if (incomplete && !endOnly)
            {
                await Task.Delay(4).ConfigureAwait(false);
                match = Check(original, id, expected, false, out _);
            }
            return match;
        });
        _pending = query;
        return query;
    }

    private static Match Check(string? original, int[] id, string prefix, bool endOnly, out bool incomplete)
    {
        incomplete = false;
        try
        {
            var field = ReadField(checkNavigation: original != null && !endOnly);
            if (field is null || !Automation.Compare(id, field.GetRuntimeId()))
                return default;
            if (original is null)
                return new Match(id, true);
            if (!field.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                return default;

            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges.Length != 1)
                return default;

            var caret = ranges[0];
            if (caret.CompareEndpoints(TextPatternRangeEndpoint.Start, caret, TextPatternRangeEndpoint.End) != 0
                || caret.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true)
                return default;
            // В однострочном поле Chromium последний пробел иногда уже за концом
            // DocumentRange. Пробел и слово перед ним всё равно проверяем буквально.
            if (endOnly && caret.CompareEndpoints(TextPatternRangeEndpoint.End,
                    ((TextPattern)pattern).DocumentRange, TextPatternRangeEndpoint.End) < 0)
                return default;

            // Не читаем документ. При расхождении в начале допустима только замена текущего слова.
            var length = prefix.Length + original.Length;
            var moved = caret.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -length);
            var text = caret.GetText(length + 1);
            // Не судим о направлении по языку: в WPF и Chromium русская фраза
            // может находиться в абзаце с обратным ходом стрелок.
            bool? leftToRight = null;
            if (!endOnly)
            {
                // В составном документе WPF направление фрагмента может отличаться
                // от направления абзаца, по которому движется курсор.
                if (field.Cached.FrameworkId == "WPF" && field.Cached.ControlType != ControlType.Edit)
                    leftToRight = false;
                else
                {
                    var flow = caret.GetAttributeValue(TextPattern.TextFlowDirectionsAttribute);
                    if (flow != AutomationElement.NotSupported)
                        leftToRight = flow is FlowDirections.Default;
                }
            }
            // Chromium в contenteditable показывает только что набранный пробел как U+00A0.
            // Исключение только для этого одного символа при завершении проверенной фразы.
            bool trailingBlank = original == " " && prefix.Length > 0 && text.EndsWith('\u00a0');
            incomplete = original == " " && prefix.Length > 0 && (text.Length < length ||
                text.Length == length && (!text.StartsWith(prefix, StringComparison.Ordinal) ||
                    !trailingBlank && !text.EndsWith(' ')));
            if (text.Length != -moved || !trailingBlank && !text.EndsWith(original, StringComparison.Ordinal) ||
                ReadField() is not { } current || !Automation.Compare(id, current.GetRuntimeId()))
                return default;
            return new Match(id, text.Length == length && text.StartsWith(prefix, StringComparison.Ordinal), leftToRight);
        }
        catch (Exception)
        {
            // Поле закрылось, сменился фокус или провайдер не поддерживает нужную операцию.
            return default;
        }
    }
}
