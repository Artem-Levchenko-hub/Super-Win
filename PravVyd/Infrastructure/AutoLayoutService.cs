using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using PravVyd.Settings;

namespace PravVyd.Infrastructure;

/// <summary>Исправляет раскладку на пробеле с учётом предыдущих слов в этом же поле.</summary>
public sealed class AutoLayoutService : IDisposable
{
    private const int English = 0x09;
    private const int Russian = 0x19;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly Dispatcher _dispatcher;
    private readonly AutoLayoutWord _word;
    private readonly WordDictionary _dictionary;
    private readonly AutoLayoutPhrase _phrase = new();
    private sealed record DeferredWord(string Original, ContextWord Alternative, Task<TextInputGuard.Match> Check);
    private DeferredWord? _deferred;
    private sealed record CaseExample(Task<TextInputGuard.Match> Origin, string Text)
    {
        public int[]? Field => Origin.IsCompletedSuccessfully ? Origin.Result.Field : null;
    }
    private CaseExample? _example;
    private int[]? _caseField;
    private Task<TextInputGuard.Match>? _lateCapital;
    private sealed record PendingSpace(WritingEdit Edit, int[] Field, InputTarget Target, int Revision);
    private PendingSpace? _pendingSpace;
    private int? _checkOnRelease;
    private long _lastTyped;
    private readonly TypingRhythm _rhythm = new();
    private readonly PunctuationFeedback _feedback = new();
    private Task _confirming = Task.CompletedTask;
    private (MarkSample Sample, InputTarget Target, long At)? _undo;
    private DispatcherTimer _expiry = null!;
    private readonly TextInputGuard _guard = new();
    private readonly List<int[]> _overtype = new();
    private IntPtr _hook;
    private volatile bool _enabled;
    private int _revision;
    private int _inputRevision;
    private InputTarget _target;
    private IntPtr _requestedLayout;
    private uint? _start;
    private uint? _afterReplacement;
    private uint? _continuation;
    private int? _learningSession;
    private long _lastSpace;
    private bool _spaceReleased;
    internal volatile bool FinishOnDoubleSpace;

    public bool IsAvailable => _hook != IntPtr.Zero;
    internal Dispatcher HookDispatcher => _dispatcher;
    internal LearnedWords? Learning { get; }
    internal WritingAssistant Writing { get; }
    internal WordDictionary Dictionary => _dictionary;
    private IntPtr _reviewWindow;

    internal void SetReviewWindow(IntPtr handle)
    {
        Volatile.Write(ref _reviewWindow, handle);
        Invalidate();
    }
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
        _dictionary = dict;
        _word = new AutoLayoutWord(dict);
        FinishOnDoubleSpace = settings.FinishOnDoubleSpace;
        Writing = new WritingAssistant(dict, settings.Writing, SentenceProfile.Folder)
        {
            CapitalizeAfterStop = settings.CapitalizeAfterStop, LiveSentences = settings.LiveSentences
        };
        Learning = dict.Learning;
        _proc = HookCallback;

        // Хук должен обслуживать свою очередь даже во время тяжёлого превью на UI-потоке.
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _expiry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            _expiry.Tick += (_, _) =>
            {
                _undo = null;
                ClearPhrase(keepLiteral: true);
            };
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
        if (nCode >= 0 && (int)wParam is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN or NativeMethods.WM_KEYUP)
        {
            try
            {
                var injected = (Marshal.ReadInt32(lParam, 8) & NativeMethods.LLKHF_INJECTED) != 0;
                if ((int)wParam == NativeMethods.WM_KEYUP)
                {
                    if (!injected && Marshal.ReadInt32(lParam) == NativeMethods.VK_SPACE)
                    {
                        _spaceReleased = true;
                        if (_pendingSpace is { } pending) CompleteSpace(pending);
                        else if (_checkOnRelease is { } current)
                        {
                            _checkOnRelease = null;
                            if (Enabled && current == InputRevision && Writing.Field is { } field &&
                                Writing.OnSpaceReleased(field, AcceptsCapitals(field)) is { } edit)
                                CompleteSpace(new PendingSpace(edit, field, _target, current));
                        }
                        ConfirmFeedback();
                    }
                    return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
                }
                // Отменяем ожидающую ручную вставку при новом вводе, в том числе при снятии выделения.
                if (!injected)
                    Interlocked.Increment(ref _inputRevision);
                var vk = Marshal.ReadInt32(lParam);
                if (!injected && _undo != null) CheckUndo(vk);
                if (!Enabled || injected || (int)wParam == NativeMethods.WM_SYSKEYDOWN && !IsLayoutModifier(vk))
                {
                    if (Marshal.ReadIntPtr(lParam, 16) != InputSimulator.ReplacementTag)
                    {
                        _undo = null;
                        Reset();
                    }
                }
                else if (OnKeyDown(vk, Held(NativeMethods.VK_SHIFT),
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

    private bool CanLearnMarks => Enabled && Writing.LiveSentences && Writing.Mode == WritingMode.Extended;

    private void RememberUndo(WritingEdit edit, int[] field, InputTarget target)
    {
        _undo = CanLearnMarks && _learningSession is int session && Learning?.Session == session &&
            MarkSample.Undo(edit, field, session, InputRevision) is { } sample
            ? (sample, target, Environment.TickCount64) : null;
    }

    private void CheckUndo(int vk)
    {
        if (_undo is not { } undo || vk is NativeMethods.VK_CONTROL or 0xA2 or 0xA3) return;
        _undo = null;
        if (vk != 'Z' || !Held(NativeMethods.VK_CONTROL) || Held(NativeMethods.VK_SHIFT) ||
            Held(NativeMethods.VK_MENU) || Held(NativeMethods.VK_LWIN) || Held(NativeMethods.VK_RWIN) ||
            Environment.TickCount64 - undo.At > 4000 || InputRevision != undo.Sample.Revision + 2 ||
            undo.Target != InputTarget.Current(Volatile.Read(ref _revision))) return;
        // Не перехватываем отмену и не отправляем клавиш. Редактор сам
        // решает, что отменить. Проверяем его результат позднее, один раз.
        ConfirmFeedback(undo.Sample with { Revision = InputRevision });
    }

    private void ConfirmFeedback(MarkSample? restored = null)
    {
        var sample = restored ?? _feedback.Take(InputRevision);
        if (sample == null || !_confirming.IsCompleted || !CanLearnMarks || Learning?.Session != sample.Session) return;
        // Задержка провайдера UIA не задерживает следующую клавишу. Если
        // проверка уже идёт или человек продолжил печатать, пропускаем пример.
        _confirming = Task.Run(async () =>
        {
            if (restored != null) await Task.Delay(65).ConfigureAwait(false);
            if (sample.Revision == InputRevision && CanLearnMarks && Learning.Session == sample.Session &&
                TextInputGuard.ConfirmMark(sample) && sample.Revision == InputRevision && CanLearnMarks)
                Learning.ObserveMark(sample.Previous, sample.Last, sample.Next, sample.Mark, sample.Session);
        });
    }

    private void ClearPhrase(bool keepLiteral = false)
    {
        _feedback.Clear();
        _phrase.Reset();
        Writing.Clear(keepLiteral);
        _expiry.Stop();
        _deferred = null;
        _example = null;
        _lateCapital = null;
        _pendingSpace = null;
        _checkOnRelease = null;
        _continuation = null;
    }

    private void Reset()
    {
        _word.Reset();
        _rhythm.Reset();
        ClearPhrase();
        _lastSpace = 0;
        _afterReplacement = null;
        _requestedLayout = IntPtr.Zero;
        _start = null;
        _learningSession = null;
    }

    private bool OnKeyDown(int vk, bool shift, bool caps)
    {
        _checkOnRelease = null;
        // При быстром наборе следующая клавиша может прийти до отпускания
        // пробела. Отменяем замену, но на следующем пробеле сможем заново
        // проверить уже более длинную фразу, включая пропущенную границу.
        if (_pendingSpace is { } waiting)
        {
            bool clipped = Writing.Clipped;
            ClearPhrase();
            if (vk != NativeMethods.VK_SPACE && waiting.Revision + 1 == InputRevision &&
                waiting.Target == InputTarget.Current(Volatile.Read(ref _revision)))
            {
                Writing.Remember(waiting.Edit.Before, true, waiting.Field, restart: true, clipped: clipped);
                if (Writing.HasContext) _expiry.Start();
            }
        }
        long previousSpace = _lastSpace;
        if (vk != NativeMethods.VK_SPACE)
        {
            _lastSpace = 0;
            _spaceReleased = false;
        }
        if (vk is NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT
            or NativeMethods.VK_CAPITAL)
            return false;

        // Alt+Shift, Ctrl+Shift и Win+Space не вводят символ. Остальные
        // сочетания отменят слово при нажатии немодификатора.
        if (IsLayoutModifier(vk) && !_word.IsEmpty) return false;
        bool control = Held(NativeMethods.VK_CONTROL), alt = Held(NativeMethods.VK_MENU);
        bool win = Held(NativeMethods.VK_LWIN) || Held(NativeMethods.VK_RWIN);
        if (vk == NativeMethods.VK_SPACE && win && !control && !alt)
        {
            _lastSpace = 0;
            return false;
        }

        // В режиме замены запятая может затереть пробел. У UIA нет общего
        // признака этого режима. Учитываем обычный Insert, но не Shift+Insert и Ctrl+Insert.
        const int insertKey = 0x2D;
        if (vk == insertKey && !shift && !control && !alt && !win)
        {
            // Несколько полей WPF или браузера могут делить одно окно HWND.
            var before = InputTarget.Current(Volatile.Read(ref _revision));
            _guard.Prepare();
            if (before != default && _guard.Origin is { } check && check.Wait(60) &&
                check.Result.Field is { } id && before == InputTarget.Current(Volatile.Read(ref _revision)))
            {
                int index = _overtype.FindIndex(f => id.AsSpan().SequenceEqual(f));
                if (index >= 0) _overtype.RemoveAt(index);
                else _overtype.Add(id);
            }
            Reset();
            return false;
        }

        if (control || alt || win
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
            bool sameEditor = target.SameEditor(_target);
            if (sameEditor && !_word.IsEmpty && Language(target.Layout) != Language(_target.Layout))
            {
                _word.MarkLayoutChange();
                _learningSession = null;
                ClearPhrase(keepLiteral: true);
            }
            else if (!sameEditor || target.Layout != _requestedLayout)
                Reset();
            if (target.Window != _target.Window || target.Focus != _target.Focus) _caseField = null;
            _target = target;
        }
        _requestedLayout = IntPtr.Zero;
        if (target == default || target.Window == Volatile.Read(ref _reviewWindow))
            return false;

        long now = Environment.TickCount64;
        bool paused = _lastTyped != 0 && now - _lastTyped >= 120;
        bool pauseBetweenWords = _rhythm.IsPause(previousSpace, now);
        _lastTyped = now;
        if (paused && !_word.LayoutChanged && vk != NativeMethods.VK_BACK && Language(target.Layout) == Russian &&
            !AcceptsCapitals(_guard.ReadyField) && Writing.Mode != WritingMode.Off)
            ConfirmCaseAfterPause();
        var pending = _afterReplacement;
        _afterReplacement = null;
        if (vk == NativeMethods.VK_BACK)
        {
            _lateCapital = null;
            if (_word.IsEmpty)
            {
                Writing.LiteralBackspace();
                ClearPhrase(keepLiteral: true); // Удалён пробел между словами.
            }
            _word.Backspace();
        }
        else if (vk == NativeMethods.VK_SPACE)
            return TryCorrect(target);
        else
        {
            if (Language(target.Layout) == Russian && vk is >= 0x41 and <= 0x5A)
                _rhythm.Letter(now, _word.IsEmpty);
            if (_word.IsEmpty)
            {
                _learningSession = Learning?.Session;
                if (target.IsEdit)
                {
                    _start = pending ?? (NativeMethods.TryGetSelection(target.Focus, out var position, out _) ? position : null);
                    // Редактор мог переставить курсор программно к другому вхождению тех же слов.
                    if (!Writing.InLiteral && (_deferred is not null || _phrase.Prefix.Length > 0 || Writing.HasContext)
                        && (_start is null || _start != _continuation))
                        ClearPhrase();
                }
                if (!shift && !caps && Language(target.Layout) == Russian && TryBeginSentence(target, vk))
                    return true;
                if (pauseBetweenWords) Writing.NotePause();
                _guard.Prepare(_lateCapital ?? Writing.ConnectorCheck ?? _example?.Origin);
            }
            bool russian = Language(target.Layout) == Russian;
            _word.Append(vk, shift, caps, russian);
            if (!_word.LayoutChanged && Writing.NeedsPreview)
            {
                Writing.Preview(_word.Original(russian), russian, _guard.ReadyField);
            }
        }
        return false;
    }

    // Поля с масками могут молча выбрасывать заглавные. Разрешаем правки регистра
    // лишь после подтверждённой русской заглавной, уже введённой в этот же редактор.
    private bool AcceptsCapitals(int[]? field) => field != null && field.AsSpan().SequenceEqual(_caseField);

    private void RememberCaseExample(string word)
    {
        var prior = _example;
        _example = null;
        var field = _guard.ReadyField;
        if (_guard.Origin is not { } origin || AcceptsCapitals(field) || Writing.Mode == WritingMode.Off ||
            !RussianPunctuation.IsWord(word.TrimEnd(',', '.', '?', '!'))) return;
        // «У меня» и «Я думаю»: пробел может прийти раньше ответа о поле.
        // До подтверждения храним только одну начальную букву. Сама по себе
        // она не разрешает замену: после паузы проверим поле и текст заново.
        if (field is null && (word.Length != 1 || origin.IsCompletedSuccessfully && origin.Result.Field is null)) return;
        if (word[0] is >= 'А' and <= 'Я' or 'Ё')
            _example = new CaseExample(origin, word);
        else if (prior != null && field != null && field.AsSpan().SequenceEqual(prior.Field) &&
                 prior.Text.Length + 1 + word.Length <= RussianPunctuation.MaxSuffix)
            _example = new CaseExample(origin, prior.Text + " " + word);
    }

    // Проверяем то, что поле действительно сохранило после паузы с последнего
    // нажатия. Фильтр может удалять прописные с задержкой после всего слова.
    private void ConfirmCaseAfterPause()
    {
        if (_guard.ReadyField is not { } field) return;
        bool prior = _example != null && field.AsSpan().SequenceEqual(_example.Field);
        string? partial = _word.Original(true);
        if (partial == null && !_word.IsEmpty) return;
        if (!prior && (partial == null || partial[0] is not (>= 'А' and <= 'Я' or 'Ё'))) return;
        string prefix = prior ? _example!.Text + (partial == null ? "" : " ") : "";
        int revision = InputRevision;
        var match = _guard.Verify(partial ?? " ", true, prefix, field, out _, TextInputGuard.Purpose.ConfirmEnd);
        if (InputRevision == revision && match.PrefixMatches && field.AsSpan().SequenceEqual(match.Field))
        {
            _caseField = field;
            _example = null;
        }
    }

    // В начало нового слова отправляем сразу одну букву в правильном регистре.
    // Для этого не выделяем и не удаляем содержимое поля. В середине текста не вмешиваемся.
    private bool TryBeginSentence(InputTarget target, int vk)
    {
        if (Writing.Field is not { } field ||
            Writing.CapitalAfter(LayoutConverter.ReadKey(vk, false, false).Russian, field) is not { } stroke)
            return false;
        if (!AcceptsCapitals(field)) return false;
        int revision = InputRevision;
        var match = _guard.Verify(" ", true, stroke.Tail, field, out _lateCapital, TextInputGuard.Purpose.ConfirmEnd);
        if (!match.PrefixMatches || !field.AsSpan().SequenceEqual(match.Field) ||
            !Enabled || InputRevision != revision || target != InputTarget.Current(Volatile.Read(ref _revision)) ||
            target.IsEdit && (!NativeMethods.TryGetSelection(target.Focus, out var pos, out var end) ||
                pos != end || pos != _start) ||
            !InputSimulator.TryLetter(stroke.Upper)) return false;
        _caseField = field;
        _example = null;
        _word.Append(vk, shift: true, caps: false, russian: true);
        return true;
    }

    private void Defer(string original, ContextWord alternative, Task<TextInputGuard.Match>? check)
    {
        if (check is null || (check.IsCompletedSuccessfully && check.Result.Field is null))
        {
            ClearPhrase();
            return;
        }
        _deferred = new DeferredWord(original, alternative, check);
        _continuation = _start + (uint)original.Length + 1;
        _expiry.Start();
    }

    private bool TryCorrect(InputTarget target)
    {
        var russian = Language(target.Layout) == Russian;
        if (_word.IsEmpty)
        {
            if (Writing.InLiteral)
            {
                Writing.LiteralSpace();
                return false;
            }
            var elapsed = _lastSpace > 0 ? Environment.TickCount64 - _lastSpace : -1;
            _lastSpace = 0;
            if (FinishOnDoubleSpace && russian && _spaceReleased && elapsed is >= 0 and <= 750 &&
                Writing.Finish(_guard.ReadyField) is { } finish)
                return TryFinish(target, finish);
            ClearPhrase();
            return false;
        }
        _lastSpace = Environment.TickCount64;
        _spaceReleased = false;
        if (_word.LayoutChanged) return TryCorrectMixed(target);

        var direct = _word.Suggest(russian);
        var original = _word.Original(russian);
        if (original == null && Writing.InLiteral) Writing.LiteralSpace(_word.Length);
        _word.Reset();
        _expiry.Stop();
        if (original is null)
        {
            ClearPhrase(keepLiteral: true);
            return false;
        }

        if (Writing.InLiteral)
        {
            _feedback.Clear();
            Writing.Remember(original, russian, _guard.ReadyField);
            _continuation = _start + (uint)original.Length + 1;
            if (Writing.HasContext) _expiry.Start();
            return false;
        }
        if (russian) RememberCaseExample(original);

        // Завершение фоновой проверки ничего не печатает. Её результат можно использовать
        // только на следующем пробеле, с новой сверкой всей фразы и фокуса.
        if (_deferred is { } prior)
        {
            _deferred = null;
            if (prior.Check.IsCompletedSuccessfully && prior.Check.Result.Field is { } field)
                _phrase.Resolve(prior.Original, null, prior.Alternative, field, prefixMatches: true);
            else
                _phrase.Reset();
        }

        var alternative = direct is null ? _dictionary.InContext(original, russian) : null;
        var delayedCapital = _lateCapital;
        _lateCapital = null;
        var wordField = _guard.ReadyField;
        bool places = AcceptsCapitals(wordField);
        var edit = _phrase.Prefix.Length == 0
            ? Writing.Plan(original, russian, direct, wordField, places: places, canCheckLimit: target.IsEdit,
                checkSpace: !target.IsEdit) : null;
        if (edit is { Live: true } && alternative is not null) edit = null;
        // У орфографии и смены раскладки приоритет. Если проверка ещё идёт,
        // строим лишь предложение. Verify дождётся пары в рамках бюджета пробела.
        var retry = edit is null && delayedCapital is not null && russian && AcceptsCapitals(Writing.Field) &&
            direct is null && alternative is null && _phrase.Prefix.Length == 0
            ? Writing.CapitalOnSpace(original) : null;
        edit ??= retry;
        if (russian && edit is null && direct is null && alternative is null && CanLearnMarks &&
            _phrase.Prefix.Length == 0 && _deferred is null)
            _feedback.Typed(original, wordField, _learningSession, InputRevision);
        else
            _feedback.Clear();
        if (!target.IsEdit && edit is { Live: true } pending &&
            (pending.After.Length > pending.Before.Length || pending.RevisesComma(pending.Start)))
        {
            if ((pending.After.Length == pending.Before.Length + 1 || pending.RevisesComma(pending.Start)) &&
                wordField != null && pending.IsSafeLiveEdit)
            {
                _pendingSpace = new PendingSpace(pending, wordField, target, InputRevision);
                _expiry.Start();
            }
            else ClearPhrase();
            return false;
        }
        if (edit is null && alternative is { } candidate && _phrase.Prefix.Length == 0)
        {
            // Одного спорного слова недостаточно для замены. Первый пробел пропускаем сразу.
            Writing.Clear();
            Defer(original, candidate, _guard.Origin);
            return false;
        }
        var learn = edit is null && direct is null && alternative is null && _learningSession is not null &&
            _word.CanLearn(original, russian);
        if (edit is null && direct is null && alternative is null && !learn)
        {
            // Для обычного слова достаточно фоновой проверки поля. Не задерживаем пробел.
            var ready = _guard.ReadyField;
            _phrase.Resolve(original, null, null, ready, prefixMatches: true);
            if (ready != null || !russian || !Writing.DeferConnector(original, _guard.Origin))
                Writing.Remember(original, russian, ready);
            if (!target.IsEdit && russian && ready != null && Writing.LiveSentences &&
                Writing.Mode == WritingMode.Extended && _phrase.Prefix.Length == 0) _checkOnRelease = InputRevision;
            _continuation = _start + (uint)original.Length + 1;
            if (_phrase.Field is not null || Writing.HasContext)
                _expiry.Start();
            return false;
        }

        // Даже нативный Edit может скрывать пароль без ES_PASSWORD (например, MaskedTextBox).
        // Всегда проверяем защиту поля и фокус. Для обучения дополнительно сверяем само слово.
        var prefix = edit is { } proposed ? proposed.Before[..^original.Length] : learn ? "" : _phrase.Prefix;
        var priorField = edit is not null ? Writing.Field : _phrase.Field;
        int revision = InputRevision;
        var match = _guard.Verify(original, edit is not null || !target.IsEdit || direct is null,
            prefix, priorField, out var delayed,
            retry is not null || edit is { Live: true } ? TextInputGuard.Purpose.EditAtEnd : TextInputGuard.Purpose.Edit);
        if (match.Field is null || edit is { Live: true } && revision != InputRevision || retry is not null &&
            (revision != InputRevision || !Writing.ConfirmsCapital(match.Field, delayedCapital)))
        {
            ClearPhrase();
            // Если редактор ответит с опозданием, ещё можно исправить пропуск вместе
            // со следующим словом. Отклонённая проверка не даёт права на повтор.
            if (direct is not null && delayed is not null && original.All(char.IsLetter))
                Defer(original, new ContextWord(direct, false), delayed);
            return false;
        }
        // При быстром вводе последнее WM_CHAR может ещё ждать в очереди. Проверяем позицию
        // после UIA и непосредственно перед заменой. Поля с MaxLength могут принять лишь часть слова.
        if (target.IsEdit && (_start is null ||
            !NativeMethods.TryGetSelection(target.Focus, out var start, out var end) ||
            start != end || start != _start + original.Length))
        {
            ClearPhrase();
            return false;
        }

        if (edit is { } correction)
        {
            if (match.PrefixMatches && (prefix.Length == 0 || match.Field.AsSpan().SequenceEqual(priorField)))
                return ApplyWriting(target, correction, match.Field, match.LeftToRight, match.Wpf, original.Length, russian);
            ClearPhrase();
            if (direct is null) return false;
        }

        var replacement = _phrase.Resolve(original, direct, alternative, match.Field, match.PrefixMatches);
        if (replacement is null)
        {
            _continuation = target.IsEdit ? _start + (uint)original.Length + 1 : null;
            if (alternative is null) Writing.Remember(original, russian, match.Field);
            else Writing.Clear();
            if (_phrase.Field is not null || Writing.HasContext)
                _expiry.Start();
            // Не обучаем словарь на сомнительном вводе и автозаменах.
            if (learn && Enabled && target == InputTarget.Current(Volatile.Read(ref _revision)) && _learningSession is int session)
                Learning?.Observe(original, session);
            return false;
        }

        // Не откладываем Backspace в очередь UI: к тому моменту курсор уже может быть в другом поле.
        if (!TryGetHkl(russian ? English : Russian, out var layout)
            || !Enabled || target != InputTarget.Current(Volatile.Read(ref _revision))
            || !InputSimulator.TryReplaceWord(replacement))
            return false;

        // Windows может применить запрос после первых клавиш следующего слова.
        // Храним фактическую раскладку и отдельно ожидаемый переход.
        // _start — начало последнего слова, длина уже набранного префикса не меняется.
        _afterReplacement = target.IsEdit ? _start + (uint)original.Length + 1 : null;
        if (NativeMethods.PostMessage(target.Focus, NativeMethods.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout))
            _requestedLayout = layout;
        _continuation = _afterReplacement;
        Writing.Remember(replacement, !russian, match.Field, restart: true);
        if (Writing.HasContext) _expiry.Start();
        return true;
    }

    // У обычного EDIT нет атрибута TextFlowDirections. Проверяем стили окна.
    private static bool CanNavigate(InputTarget target, bool? leftToRight)
    {
        const int rtlReading = 0x2000, rtlLayout = 0x400000;
        return (leftToRight ?? target.IsEdit) && (!target.IsEdit ||
            (NativeMethods.GetWindowLong(target.Focus, NativeMethods.GWL_EXSTYLE) & (rtlReading | rtlLayout)) == 0);
    }

    private bool TryCorrectMixed(InputTarget target)
    {
        bool literal = Writing.InLiteral;
        var edit = literal ? null : _word.SuggestMixed();
        int typed = _word.Length;
        _word.Reset();
        ClearPhrase(keepLiteral: literal);
        if (literal)
        {
            Writing.LiteralSpace(typed);
            _expiry.Start();
        }
        if (edit is not { } correction || target.IsEdit && (_start is null ||
            !NativeMethods.CanApplyWriting(target.Focus, growth: 1, appendSpace: false))) return false;

        int revision = InputRevision;
        var match = _guard.Verify(correction.Original, true, "", null, out _, TextInputGuard.Purpose.MixedWord);
        // Оба написания равной длины. При отказе фильтра остаётся
        // исходная буква. Не удаляем всё слово и не вводим его заново.
        var editWord = new WritingEdit(correction.Original, correction.Corrected);
        if (!match.PrefixMatches || match.Field is not { } field || !CanNavigate(target, match.LeftToRight) ||
            _overtype.Exists(id => field.AsSpan().SequenceEqual(id)) ||
            target.IsEdit && (!NativeMethods.TryGetSelection(target.Focus, out var start, out var end) ||
                start != end || start != _start + typed) ||
            !Enabled || InputRevision != revision || target != InputTarget.Current(Volatile.Read(ref _revision)) ||
            !InputSimulator.TrySubstitutions(editWord, correction.Offset))
            return false;

        _afterReplacement = _continuation = target.IsEdit ? _start + (uint)typed + 1 : null;
        if (correction.Russian == (Language(target.Layout) == Russian))
        {
            Writing.Remember(correction.Corrected, correction.Russian, field, restart: true);
            if (Writing.HasContext) _expiry.Start();
        }
        return true;
    }

    // В WPF и браузере лимит ввода может быть неизвестен. Пропускаем сам
    // пробел, а на отпускании проверяем, действительно ли он принят. Правка
    // помещается в уже подтверждённое место. Фоновый таймер ничего не печатает.
    private void CompleteSpace(PendingSpace pending)
    {
        _pendingSpace = null;
        var (edit, field, target, revision) = pending;
        bool valid = Enabled && Writing.LiveSentences && Writing.Mode == WritingMode.Extended &&
            revision == InputRevision && target == InputTarget.Current(Volatile.Read(ref _revision)) &&
            field.AsSpan().SequenceEqual(Writing.Field) && !_overtype.Exists(id => field.AsSpan().SequenceEqual(id));
        if (valid)
        {
            bool revise = edit.RevisesComma(edit.Start);
            bool checkEditor = Writing.CapitalizeAfterStop && !AcceptsCapitals(field) &&
                (edit.SentenceMark(edit.Start) || revise);
            var result = _guard.Verify(" ", true, edit.Before, field, out _,
                checkEditor ? TextInputGuard.Purpose.AfterSentence : TextInputGuard.Purpose.AfterSpace);
            if (result.PrefixMatches && result.LeftToRight == true && field.AsSpan().SequenceEqual(result.Field) &&
                InputRevision == revision && Enabled && Writing.LiveSentences && Writing.Mode == WritingMode.Extended &&
                ((!edit.SentenceStart(edit.Start) && !(revise && edit.Before[edit.Start + 2] != edit.After[edit.Start + 2])) ||
                    Writing.CapitalizeAfterStop && AcceptsCapitals(field)) &&
                target == InputTarget.Current(Volatile.Read(ref _revision)))
            {
                bool clipped = Writing.Clipped;
                int offset = edit.Start;
                if (result.MessageEditor) edit = Writing.TitleInEditor(edit);
                bool sentence = edit.SentenceMark(offset) || edit.SentenceStart(offset);
                bool comma = edit.InsertsComma(offset);
                bool first = sentence && result.FromStart && (result.MessageEditor || AcceptsCapitals(field)) && CanTitleFirst(edit);
                ClearPhrase();
                // UI Automation у WPF не сообщает ни исходный режим Insert,
                // ни маску запятых. Предпочтение всё ещё блокирует точку,
                // но не даёт права сдвигать буквы в таком поле.
                if (comma && result.Wpf)
                {
                    Writing.Remember(edit.Before, true, field, restart: true, clipped: clipped);
                    if (Writing.HasContext) _expiry.Start();
                    return;
                }
                if (revise ? InputSimulator.TrySubstitutions(edit, offset, afterSpace: true) :
                    sentence ? InputSimulator.TrySentence(edit, afterSpace: true, first, result.Wpf) :
                    comma ?
                        InputSimulator.TryInsertions(new WritingEdit(edit.Before + " ", edit.After + " "), offset, appendSpace: false, wpf: result.Wpf) :
                    InputSimulator.TryReplaceWord(edit.After[offset..], edit.Before.Length - offset + 1))
                {
                    RememberUndo(edit, field, target);
                    Writing.Applied(edit.After, true, field, clipped, before: edit.Before);
                    if (Writing.HasContext) _expiry.Start();
                }
                return;
            }
        }
        ClearPhrase();
    }

    private bool CanTitleFirst(WritingEdit edit)
    {
        if (!Writing.CapitalizeAfterStop || Writing.Clipped || edit.Before.Length > WritingEdit.MaxLiveSuffix ||
            edit.Before[0] is not (>= 'а' and <= 'я' or 'ё')) return false;
        var first = edit.Before[..edit.Before.IndexOf(' ')].TrimEnd(',');
        return first.All(char.IsLower) && !_dictionary.ProtectedSpelling(first);
    }

    private bool TryFinish(InputTarget target, WritingEdit edit)
    {
        // Завершаем только ту же фразу в том же поле, включая уже введённый первый пробел.
        int revision = InputRevision;
        var match = _guard.Verify(" ", true, edit.Before[..^1], Writing.Field, out _, startedAt: _lastTyped);
        if (revision != InputRevision || match.Field is null || !match.PrefixMatches || !match.Field.AsSpan().SequenceEqual(Writing.Field) ||
            target.IsEdit && (!NativeMethods.TryGetSelection(target.Focus, out var start, out var end) ||
                start != end || start != _continuation))
        {
            ClearPhrase();
            return false;
        }
        return ApplyWriting(target, edit, match.Field, match.LeftToRight, match.Wpf, 0, russian: true, finish: true);
    }

    private bool ApplyWriting(InputTarget target, WritingEdit edit, int[] field, bool? leftToRight, bool wpf,
        int typed, bool russian, bool finish = false)
    {
        int offset = edit.Start;
        int growth = edit.After.Length - edit.Before.Length;
        bool split = edit.Live && edit.SentenceStart(offset);
        bool insert = edit.InsertionsOnly(offset);
        bool clipped = Writing.Clipped;
        // При двойном пробеле первый пробел уже принят. Отсчёт идёт от проверенной позиции.
        uint? caret = finish ? _continuation : _start + (uint)typed + 1;
        // Запятая в «Привет, как…» не должна терять введённую человеком
        // заглавную до первой паузы. Подтверждение по-прежнему требует UIA.
        var example = !finish && russian && _example is { } sample && sample.Text == edit.Before &&
            edit.After.Length is > 0 and <= RussianPunctuation.MaxSuffix &&
            edit.After[0] == sample.Text[0] && field.AsSpan().SequenceEqual(sample.Field)
            ? sample with { Text = edit.After } : null;
        ClearPhrase();
        if (edit.Live && (!Writing.LiveSentences || Writing.Mode != WritingMode.Extended || !edit.IsSafeLiveEdit ||
                split && (!Writing.CapitalizeAfterStop || !AcceptsCapitals(field))) ||
            growth > 0 && !insert && !(edit.Live && target.IsEdit) ||
            finish && (!FinishOnDoubleSpace || growth < 0) ||
            target.IsEdit && !NativeMethods.CanApplyWriting(target.Focus, growth, !finish) ||
            !Enabled || Writing.Mode == WritingMode.Off || target != InputTarget.Current(Volatile.Read(ref _revision)))
            return false;

        bool capitals = !finish && edit.CapitalsOnly(offset);
        bool revise = edit.RevisesComma(offset);
        if (capitals && !AcceptsCapitals(field) || revise && edit.Before[offset + 2] != edit.After[offset + 2] &&
            (!Writing.CapitalizeAfterStop || !AcceptsCapitals(field))) return false;
        bool arrows = CanNavigate(target, leftToRight);
        if (!arrows && (insert || capitals || edit.Live) ||
            (insert || edit.Live) && _overtype.Exists(id => field.AsSpan().SequenceEqual(id)))
            return false;
        bool sentence = edit.Live && (split || edit.SentenceMark(offset));
        bool titleFirst = false;
        if (sentence && target.IsEdit && !clipped && AcceptsCapitals(field))
            titleFirst = _start + (uint)typed == edit.Before.Length && CanTitleFirst(edit);
        bool sent = sentence
            ? InputSimulator.TrySentence(edit, afterSpace: false, titleFirst)
            : edit.Live && growth > 0 && target.IsEdit
            ? InputSimulator.TryReplaceWord(edit.After[offset..], edit.Before.Length - offset)
            : capitals || revise
            ? InputSimulator.TrySubstitutions(edit, offset)
            : insert
            ? InputSimulator.TryInsertions(edit, offset, appendSpace: !finish, wpf: wpf)
            : InputSimulator.TryReplaceFragment(edit, offset, finish, arrows);
        if (!sent)
            return false;

        _afterReplacement = target.IsEdit && caret is { } at ? (uint)((long)at + growth) : null;
        _continuation = _afterReplacement;
        if (!finish && russian) RememberUndo(edit, field, target);
        Writing.Applied(edit.After, russian, field, clipped, finish, edit.Before);
        _example = example;
        if (Writing.HasContext) _expiry.Start();
        return true;
    }

    private static bool Held(int key) => NativeMethods.GetAsyncKeyState(key) < 0;

    private static bool IsLayoutModifier(int key) => key is NativeMethods.VK_SHIFT or NativeMethods.VK_CONTROL or
        NativeMethods.VK_MENU or NativeMethods.VK_LWIN or NativeMethods.VK_RWIN or >= 0xA0 and <= 0xA5;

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

    internal readonly record struct InputTarget(IntPtr Window, IntPtr Focus, IntPtr Layout, int Revision, bool IsEdit)
    {
        public bool SameEditor(InputTarget other) => Window != IntPtr.Zero && Window == other.Window &&
            Focus == other.Focus && Revision == other.Revision && IsEdit == other.IsEdit;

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
        Writing.Dispose();
        if (!_dispatcher.HasShutdownStarted)
            _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        // Диспетчер владеет скрытым окном WPF. Даём ему снять хук и закрыть окно
        // до общей очистки WPF при выходе. Зависший редактор не удержит приложение.
        if (!_dispatcher.CheckAccess()) _dispatcher.Thread.Join(500);
    }
}
