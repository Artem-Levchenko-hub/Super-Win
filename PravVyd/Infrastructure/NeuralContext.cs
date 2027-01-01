using PravVyd.Settings;

namespace PravVyd.Infrastructure;

/// <summary>Фоновый исполнитель с одной заменяемой заявкой. Никогда не вводит текст.</summary>
internal sealed class LatestAnalysis<TInput, TOutput> : IDisposable where TOutput : class
{
    private sealed record Request(long Id, TInput Data);
    private sealed record Result(long Id, TOutput Scores);
    private readonly Func<TInput, TOutput> _predict;
    private readonly object _gate = new();
    private Request? _pending;
    private Result? _ready;
    private long _id, _allowedPrevious;
    private bool _stopped;
    private volatile bool _loaded, _failed;
    public bool Loaded => _loaded;
    public bool Failed => _failed;

    public LatestAnalysis(string name, Func<TInput, TOutput> predict)
    {
        _predict = predict;
        new Thread(Run) { IsBackground = true, Name = name,
            Priority = ThreadPriority.BelowNormal }.Start();
    }

    public long Submit(TInput input, long acceptPrevious = 0)
    {
        lock (_gate)
        {
            if (_stopped || _failed) return 0;
            // Только один предшественник, когда вызывающий подтвердил точный
            // префикс. В остальных режимах нужен только последний результат.
            _allowedPrevious = acceptPrevious == _id ? acceptPrevious : 0;
            var request = new Request(++_id, input);
            _pending = request;
            Monitor.Pulse(_gate);
            return request.Id;
        }
    }

    public TOutput? TryRead(long id)
    {
        var found = Volatile.Read(ref _ready);
        return found is not null && found.Id == id ? found.Scores : null;
    }

    public void Clear()
    {
        lock (_gate)
        {
            ++_id;
            _allowedPrevious = 0;
            _pending = null;
            Volatile.Write(ref _ready, null);
        }
    }

    private void Run()
    {
        try
        {
            while (true)
            {
                Request request;
                lock (_gate)
                {
                    while (!_stopped && _pending is null) Monitor.Wait(_gate);
                    if (_stopped) return;
                    request = _pending!;
                    _pending = null;
                }
                var scores = _predict(request.Data);
                _loaded = true;
                lock (_gate)
                    if (!_stopped && (request.Id == _id || request.Id == _allowedPrevious))
                        Volatile.Write(ref _ready, new Result(request.Id, scores));
                // Пока поток спит, ему не нужен предыдущий текст.
                request = null!;
            }
        }
        catch (Exception)
        {
            _failed = true;
            Clear(); // Словари и правила не зависят от доступности нейросети.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopped = true;
            _pending = null;
            Volatile.Write(ref _ready, null);
            Monitor.Pulse(_gate);
        }
    }
}

internal sealed class NeuralContext : IDisposable
{
    private sealed record Words(string Before, string After, bool Russian, int Limit);
    private readonly LatestAnalysis<Words, TinyBert.Choice[]> _worker;

    public NeuralContext()
    {
        TinyBert? model = null;
        _worker = new("PravVyd.Context", w =>
            (model ??= new TinyBert()).Predict(w.Before, w.After, w.Russian, w.Limit));
    }

    public bool Loaded => _worker.Loaded;
    public bool Failed => _worker.Failed;
    public long Submit(string before, string after, bool russian, WritingMode mode) =>
        mode == WritingMode.Off ? 0 : _worker.Submit(new Words(before, after, russian, mode == WritingMode.Extended ? 40 : 14));
    public TinyBert.Choice[]? TryRead(long id) => _worker.TryRead(id);
    public void Clear() => _worker.Clear();
    public void Dispose() => _worker.Dispose();
}
