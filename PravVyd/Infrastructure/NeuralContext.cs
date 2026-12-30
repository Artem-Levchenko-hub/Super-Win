using PravVyd.Settings;

namespace PravVyd.Infrastructure;

/// <summary>Один фоновый исполнитель. Заменяет ожидающий запрос более свежим. Никогда не вводит текст.</summary>
internal sealed class NeuralContext : IDisposable
{
    private sealed record Request(long Id, string Before, string After, bool Russian, int Limit);
    private sealed record Result(long Id, TinyBert.Choice[] Scores);
    private readonly object _gate = new();
    private Request? _pending;
    private Result? _ready;
    private long _id;
    private bool _stopped;
    private volatile bool _loaded, _failed;
    public bool Loaded => _loaded;
    public bool Failed => _failed;

    public NeuralContext()
    {
        new Thread(Run) { IsBackground = true, Name = "PravVyd.Context",
            Priority = ThreadPriority.BelowNormal }.Start();
    }

    public long Submit(string before, string after, bool russian, WritingMode mode)
    {
        lock (_gate)
        {
            if (_stopped || _failed || mode == WritingMode.Off) return 0;
            var request = new Request(++_id, before, after, russian, mode == WritingMode.Extended ? 40 : 14);
            _pending = request;
            Monitor.Pulse(_gate);
            return request.Id;
        }
    }

    public TinyBert.Choice[]? TryRead(long id)
    {
        var found = Volatile.Read(ref _ready);
        return found is not null && found.Id == id ? found.Scores : null;
    }

    public void Clear()
    {
        lock (_gate)
        {
            ++_id;
            _pending = null;
            Volatile.Write(ref _ready, null);
        }
    }

    private void Run()
    {
        TinyBert? model = null;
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
                model ??= new TinyBert();
                _loaded = true;
                var scores = model.Predict(request.Before, request.After, request.Russian, request.Limit);
                lock (_gate)
                    if (!_stopped && request.Id == _id)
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
