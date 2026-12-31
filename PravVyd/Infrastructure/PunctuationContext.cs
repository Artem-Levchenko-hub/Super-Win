namespace PravVyd.Infrastructure;

/// <summary>Оценки полностью набранной части и, если успели, следующего слова.</summary>
internal sealed class PunctuationContext : IDisposable
{
    private readonly LatestAnalysis<string, MarkScores[]> _worker;
    private long _confirmed, _preview, _lastRequest;
    private string? _pending;
    private MarkScores[]? _stable;

    public PunctuationContext()
    {
        PunctuationModel? model = null;
        _worker = new("PravVyd.Punctuation", text => (model ??= new PunctuationModel()).Predict(text));
    }

    public bool Failed => _worker.Failed;
    public bool Loaded => _worker.Loaded;

    public void Clear()
    {
        _confirmed = _preview = 0;
        _stable = null;
        _pending = null;
        _worker.Clear();
    }

    public void Remember(string text)
    {
        _stable = null;
        if (!text.Contains(' '))
        {
            Clear();
            return;
        }
        // Прогноз, совпавший с фактическим набором, не нужно вычислять ещё раз.
        _confirmed = text == _pending ? _preview : _worker.Submit(text);
        _preview = 0;
        _pending = null;
    }

    public void Preview(string prefix, string word)
    {
        var now = Environment.TickCount64;
        if (now - _lastRequest < 65 || _worker.Failed) return;
        _stable ??= _worker.TryRead(_confirmed);
        _lastRequest = now;
        _pending = prefix + " " + word;
        _preview = _worker.Submit(_pending);
    }

    // Прогноз для оборванного слова, старого поля или отредактированной фразы использовать нельзя.
    public MarkScores[] Read(string text) =>
        (_pending == text ? _worker.TryRead(_preview) : null) ?? _stable ?? _worker.TryRead(_confirmed) ?? [];

    public void Dispose() => _worker.Dispose();
}
