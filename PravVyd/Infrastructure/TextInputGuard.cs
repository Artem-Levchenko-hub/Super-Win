using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace PravVyd.Infrastructure;

/// <summary>Проверка слова в редакторах без стандартного Win32 Edit (WPF, браузеры).</summary>
internal sealed class TextInputGuard
{
    private Task<int[]?>? _origin;
    private Task _pending = Task.CompletedTask;

    // В браузере несколько полей ввода делят один HWND. Сравниваем также идентификатор
    // элемента, полученный при начале слова. Запросы к редактору исполняются вне хука.
    public void Prepare()
    {
        _origin = null;
        if (!_pending.IsCompleted)
            return;
        _origin = Task.Run(() =>
        {
            try
            {
                var field = AutomationElement.FocusedElement;
                return field is null || field.Current.IsPassword ? null : field.GetRuntimeId();
            }
            catch (Exception)
            {
                return null;
            }
        });
        _pending = _origin;
    }

    public bool Matches(string original)
    {
        // Зависший редактор не должен блокировать клавиатуру и накапливать запросы.
        var origin = _origin;
        if (origin is null)
            return false;
        var query = Task.Run(async () => await origin.ConfigureAwait(false) is { } id && Check(original, id));
        _pending = query;
        return query.Wait(60) && query.Result;
    }

    private static bool Check(string original, int[] id)
    {
        try
        {
            var field = AutomationElement.FocusedElement;
            if (field is null || !Automation.Compare(id, field.GetRuntimeId())
                || field.Current.IsPassword || !field.Current.IsEnabled
                || !field.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                return false;

            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges.Length != 1)
                return false;

            var caret = ranges[0];
            if (caret.CompareEndpoints(TextPatternRangeEndpoint.Start, caret, TextPatternRangeEndpoint.End) != 0
                || caret.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true)
                return false;

            // Смотрим только ожидаемые символы перед кареткой. Никакого чтения всего документа.
            var moved = caret.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -original.Length);
            return moved == -original.Length && caret.GetText(original.Length + 1) == original
                && AutomationElement.FocusedElement is { } current
                && Automation.Compare(id, current.GetRuntimeId());
        }
        catch (Exception)
        {
            // Поле закрылось, сменился фокус или провайдер не поддерживает нужную операцию.
            return false;
        }
    }
}
