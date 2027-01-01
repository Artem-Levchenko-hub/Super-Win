namespace PravVyd.Infrastructure;

/// <summary>Оценки полностью набранной части и, если успели, следующего слова.</summary>
internal sealed class PunctuationContext : IDisposable
{
    private readonly LatestAnalysis<string, MarkScores[]> _worker;
    private long _confirmed, _preview, _lastRequest, _previousId;
    private string? _pending, _text;
    private MarkScores[]? _stable, _previous;
    private readonly bool _large;
    private volatile bool _calibrated;

    public PunctuationContext(string? folder = null, bool large = false)
    {
        _large = large;
        PunctuationModel? model = null;
        _worker = new(large ? "PravVyd.Sentences" : "PravVyd.Punctuation", text =>
        {
            model ??= new PunctuationModel(folder, large);
            _calibrated = model.Calibrated;
            return model.Predict(text);
        });
    }

    public bool Failed => _worker.Failed;
    public bool Loaded => _worker.Loaded;
    internal bool Calibrated => _calibrated;

    public void Clear()
    {
        _confirmed = _preview = _previousId = 0;
        _stable = _previous = null;
        _pending = _text = null;
        _worker.Clear();
    }

    public void Remember(string text)
    {
        if (!text.Contains(' '))
        {
            Clear();
            return;
        }
        // На отпускании пробела подробный разбор ещё может отставать на одно
        // слово. Сохраняем только проверенный префикс без каких-либо изменений.
        _previousId = _large && Follows(_text, text) ? _confirmed : 0;
        _previous = _previousId == 0 ? null : _stable ?? _worker.TryRead(_previousId);
        _text = text;
        _stable = null;
        // Прогноз, совпавший с фактическим набором, не нужно вычислять ещё раз.
        _confirmed = text == _pending ? _preview : _worker.Submit(text, _previousId);
        _preview = 0;
        _pending = null;
    }

    public void Preview(string prefix, string word)
    {
        var now = Environment.TickCount64;
        if (now - _lastRequest < (_large ? 110 : 65) || _worker.Failed) return;
        _stable ??= _worker.TryRead(_confirmed);
        // Длинное слово может начаться во время расчёта предыдущей фразы.
        // Не вытесняем подтверждённую заявку прогнозом на незаконченный слог.
        if (_large && _confirmed != 0 && _stable is null) return;
        _lastRequest = now;
        _pending = prefix + " " + word;
        _preview = _worker.Submit(_pending);
    }

    private static bool Follows(string? prefix, string text) =>
        prefix != null && text.Length > prefix.Length + 1 && text.LastIndexOf(' ') == prefix.Length &&
        text.StartsWith(prefix, StringComparison.Ordinal);

    public MarkScores[] Read(string text)
    {
        if (_pending == text && _worker.TryRead(_preview) is { } ready) return ready;
        if (_text != text && !Follows(_text, text)) return [];
        return _stable ?? _worker.TryRead(_confirmed) ?? (_text == text ? _previous ?? _worker.TryRead(_previousId) : null) ?? [];
    }

    public void Dispose() => _worker.Dispose();
}
