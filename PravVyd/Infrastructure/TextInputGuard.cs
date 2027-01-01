using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace PravVyd.Infrastructure;

/// <summary>Проверка активного элемента и слова перед курсором через UI Automation.</summary>
internal sealed class TextInputGuard
{
    public Task<Match>? Origin { get; private set; }
    private Task _pending = Task.CompletedTask;
    private Task? _pair;
    private bool _firstCheck = true;

    // Получаем свойства вместе с фокусом в одном запросе UIA. Даже короткое «в» должно
    // успеть подтвердить поле до пробела. Между нажатиями свойства не переиспользуем.
    private static AutomationElement? ReadField(bool checkNavigation = false, bool mixedWord = false)
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element };
        request.Add(AutomationElement.IsPasswordProperty);
        request.Add(AutomationElement.IsEnabledProperty);
        if (checkNavigation)
        {
            request.Add(AutomationElement.FrameworkIdProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.ClassNameProperty);
            request.Add(AutomationElement.ProcessIdProperty);
        }
        if (mixedWord) request.Add(AutomationElement.AutomationIdProperty);
        using var active = request.Activate();
        var field = AutomationElement.FocusedElement;
        return field is not null && !field.Cached.IsPassword && field.Cached.IsEnabled ? field : null;
    }

    // В браузере несколько полей ввода делят один HWND. Сравниваем также идентификатор
    // элемента, полученный при начале слова. Запросы к редактору исполняются вне хука.
    public void Prepare(Task<Match>? preceding = null)
    {
        Origin = null;
        // После короткого слова его проверка может ещё идти. Снимаем фокус в начале
        // нового слова без ожидания. Разрешена ровно одна такая пара запросов.
        bool paired = !_pending.IsCompleted;
        if (paired && (_pending != preceding || _pair is { IsCompleted: false }))
            return;
        var check = Task.Run(() =>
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
        Origin = paired ? CheckPair(preceding!, check) : check;
        _pair = paired ? Origin : null;
        _pending = Origin;
    }

    private static async Task<Match> CheckPair(Task<Match> preceding, Task<Match> check)
    {
        var before = await preceding.ConfigureAwait(false);
        var current = await check.ConfigureAwait(false);
        return before.Field is { } id && id.AsSpan().SequenceEqual(current.Field) ? current : default;
    }

    internal readonly record struct Match(int[]? Field, bool PrefixMatches, bool? LeftToRight = null,
        bool MessageEditor = false, bool FromStart = false, bool Wpf = false);

    // Не читаем другие участки документа и не печатаем пробные символы. В обычной
    // строке ввода по-прежнему нужна заглавная, набранная самим пользователем.
    private static bool IsMessageEditor(AutomationElement field)
    {
        var info = field.Cached;
        // Chromium представляет редактируемый абзац без роли textbox как Group.
        if (info.FrameworkId != "Chrome" || info.ControlType != ControlType.Group &&
            info.ControlType != ControlType.Edit && info.ControlType != ControlType.Document) return false;
        if (info.ClassName?.Split(' ').Contains("ProseMirror") != true) return false;
        // Класс HTML сам по себе не исключает маску. Разрешение на первый
        // ввод прописной ограничено редактором сообщений настольного Codex.
        return NativeMethods.HasPackageFamily(info.ProcessId, "OpenAI.Codex_2p2nqsd0c76g0");
    }

    private static readonly string[] RestrictedInputKinds =
    [
        "password", "credential", "email", "e-mail", "address", "omnibox", "url",
        "monaco", "inputarea", "codemirror", "cm-content", "ace_text-input",
        "codeeditor", "code-editor", "code-block", "terminal", "console"
    ];

    private static bool AllowsMixedWord(AutomationElement field)
    {
        var info = field.Cached;
        return (info.ControlType == ControlType.Edit || IsMessageEditor(field)) &&
            !RestrictedMixedInput(info.ClassName) && !RestrictedMixedInput(info.AutomationId);
    }

    internal static bool RestrictedMixedInput(string? name) => name is not null &&
        RestrictedInputKinds.Any(kind => name.Contains(kind, StringComparison.OrdinalIgnoreCase));

    // Максимум один символ слева от слова. Ссылка, имя файла и код могут
    // содержать такой же суффикс, но у него нет самостоятельной границы.
    internal static bool MatchesMixedToken(ReadOnlySpan<char> text, ReadOnlySpan<char> word, bool fromStart) =>
        text.EndsWith(word, StringComparison.Ordinal) &&
        (text.Length == word.Length && fromStart ||
         text.Length == word.Length + 1 && text[0] is ' ' or '\u00a0');

    internal enum Purpose { Edit, ConfirmEnd, EditAtEnd, AfterSpace, AfterSentence, MixedWord, LearnMark }
    public int[]? ReadyField => Origin is { IsCompletedSuccessfully: true } ? Origin.Result.Field : null;

    public Match Verify(string original, bool verifyText, string prefix, int[]? previousField,
        out Task<Match>? delayed, Purpose purpose = Purpose.Edit, long? startedAt = null)
    {
        // Даже в нативном Edit замена нескольких слов требует точного совпадения всего суффикса.
        // Бюджет длиннее только на явное завершение двойным пробелом. Буквы не ждут его.
        var timeout = purpose is Purpose.ConfirmEnd or Purpose.MixedWord ? 60 :
            purpose is Purpose.AfterSpace or Purpose.AfterSentence ? 90 : original == " " ? 220 :
            _firstCheck ? 120 : prefix.Length > 0 ? 90 : 60;
        // Отсчёт для второго пробела включает проверку регистра на этом же нажатии.
        long deadline = (startedAt ?? Environment.TickCount64) + timeout;
        delayed = null;
        if (deadline <= Environment.TickCount64) return default;
        var query = QueryAsync(verifyText || prefix.Length > 0 ? original : null, prefix, previousField,
            purpose, deadline);
        _firstCheck = false;
        int remaining = (int)Math.Clamp(deadline - Environment.TickCount64, 0, timeout);
        delayed = query.Wait(remaining) ? null : query;
        return delayed is null ? query.Result : default;
    }

    public async Task<bool> SameFieldAsync() => (await QueryAsync(null).ConfigureAwait(false)).Field is not null;

    public async Task<bool> MatchesAsync(string original) =>
        (await QueryAsync(original).ConfigureAwait(false)).Field is not null;

    private Task<Match> QueryAsync(string? original, string prefix = "", int[]? previousField = null,
        Purpose purpose = Purpose.Edit, long deadline = 0)
    {
        // Зависший редактор не должен блокировать клавиатуру и накапливать запросы.
        var origin = Origin;
        if (origin is null)
            return Task.FromResult(default(Match));
        var query = Task.Run(async () =>
        {
            if ((await origin.ConfigureAwait(false)).Field is not { } id) return default;
            var expected = id.AsSpan().SequenceEqual(previousField) ? prefix : "";
            var match = Check(original, id, expected, purpose, out var incomplete);
            // WPF и Chromium могут ещё обрабатывать предыдущую автозамену или пробел.
            // Несколько снимков подряд могут отставать. Повторяем только точную
            // проверку завершения, на том же элементе и в рамках одного ожидания.
            for (int attempt = 0; incomplete && attempt < (purpose == Purpose.ConfirmEnd ? 1 : 3); attempt++)
            {
                if (Environment.TickCount64 + 5 >= deadline) break;
                await Task.Delay(4).ConfigureAwait(false);
                if (Environment.TickCount64 >= deadline) break;
                match = Check(original, id, expected, purpose, out incomplete);
            }
            return match;
        });
        _pending = query;
        return query;
    }

    // Единственная проверка вне потока ввода. Нужны и три точных слова со
    // знаком, и фактически принятый пробел, и то же разрешённое поле.
    internal static bool ConfirmMark(MarkSample sample) =>
        Check(" ", sample.Field, sample.Text, Purpose.LearnMark, out _).PrefixMatches ||
        sample.IsUndo && Check(sample.Text, sample.Field, "", Purpose.LearnMark, out _).PrefixMatches;

    private static Match Check(string? original, int[] id, string prefix, Purpose purpose, out bool incomplete)
    {
        incomplete = false;
        try
        {
            bool navigation = original != null && purpose != Purpose.ConfirmEnd;
            bool mixed = purpose == Purpose.MixedWord;
            bool restricted = mixed || purpose == Purpose.LearnMark;
            var field = ReadField(checkNavigation: navigation, mixedWord: restricted);
            if (field is null || !Automation.Compare(id, field.GetRuntimeId()) || restricted && !AllowsMixedWord(field))
                return default;
            if (original is null)
                return new Match(id, true);
            bool editor = purpose == Purpose.AfterSentence && IsMessageEditor(field);
            if (!field.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                return default;

            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges.Length != 1)
                return default;

            var caret = ranges[0];
            if (caret.CompareEndpoints(TextPatternRangeEndpoint.Start, caret, TextPatternRangeEndpoint.End) != 0)
            {
                // Во время замены одной буквы редактор кратко показывает выделение.
                // Никогда не пишем в него. После двойного пробела ещё раз проверяем
                // то же поле, отсутствие выделения и всю фразу с конца.
                incomplete = navigation && original == " " && prefix.Length > 0;
                return default;
            }
            if (caret.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true)
                return default;
            // В однострочном поле Chromium последний пробел иногда уже за концом
            // DocumentRange. Пробел и слово перед ним всё равно проверяем буквально.
            bool wpf = navigation && field.Cached.FrameworkId == "WPF";
            // В режиме замены шаг после вставки знака может сдвинуть
            // каретку на одну букву дальше. В WPF нужен конец поля.
            var document = purpose == Purpose.Edit && !wpf ? null : ((TextPattern)pattern).DocumentRange;
            int fromEnd = document == null ? 0 : caret.CompareEndpoints(TextPatternRangeEndpoint.End,
                document, TextPatternRangeEndpoint.End);
            if (fromEnd < 0 || (mixed || wpf) && fromEnd != 0)
            {
                // Сразу после пробела Chromium может показать новый конец
                // документа вместе со старой кареткой. Только повторная полная
                // сверка вправе подтвердить ввод. В середине текста не пишем.
                incomplete = purpose is Purpose.AfterSpace or Purpose.AfterSentence;
                return default;
            }

            // Не читаем документ. При расхождении в начале допустима только замена текущего слова.
            var length = prefix.Length + original.Length;
            var read = mixed ? length + 1 : length;
            var moved = caret.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -read);
            var text = caret.GetText(read + 1);
            if (mixed && !MatchesMixedToken(text, original, document != null &&
                caret.CompareEndpoints(TextPatternRangeEndpoint.Start, document, TextPatternRangeEndpoint.Start) == 0))
                return default;
            // Chromium в contenteditable показывает только что набранный пробел как U+00A0.
            // Исключение только для этого одного символа при завершении проверенной фразы.
            bool trailingBlank = original == " " && prefix.Length > 0 && text.EndsWith('\u00a0');
            incomplete = original == " " && prefix.Length > 0 && (text.Length < length ||
                text.Length == length && (!text.StartsWith(prefix, StringComparison.Ordinal) ||
                    !trailingBlank && !text.EndsWith(' ')));
            if (incomplete || text.Length != -moved || !trailingBlank && !text.EndsWith(original, StringComparison.Ordinal))
                return default;
            // Не судим о направлении по языку: в WPF и Chromium русская фраза
            // может находиться в абзаце с обратным ходом стрелок.
            bool? leftToRight = null;
            if (navigation && purpose != Purpose.LearnMark)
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
            bool fromStart = purpose is Purpose.AfterSpace or Purpose.AfterSentence && document != null &&
                caret.CompareEndpoints(TextPatternRangeEndpoint.Start, document, TextPatternRangeEndpoint.Start) == 0;
            bool matched = mixed || text.Length == length && text.StartsWith(prefix, StringComparison.Ordinal);
            // Проверка фокуса последняя. Даже в пределах одного HWND мог смениться редактор.
            if (ReadField() is not { } current || !Automation.Compare(id, current.GetRuntimeId()))
                return default;
            return new Match(id, matched, leftToRight, matched && leftToRight == true && editor, fromStart && matched, wpf);
        }
        catch (Exception)
        {
            // Поле закрылось, сменился фокус или провайдер не поддерживает нужную операцию.
            return default;
        }
    }
}
