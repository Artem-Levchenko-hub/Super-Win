namespace PravVyd.Infrastructure;

// Пауза даёт дополнительный признак, но не запускает редактирование.
// Храним лишь сглаженный интервал внутри слова и число замеров.
internal sealed class TypingRhythm
{
    private long _last;
    private double _interval;
    private int _samples;

    internal int PauseMilliseconds => _samples < 8 ? 300 : (int)Math.Clamp(2.65 * _interval, 190, 720);

    internal void Reset()
    {
        _last = 0;
        _interval = _samples = 0;
    }

    internal void Letter(long now, bool first)
    {
        long delta = now - _last;
        if (!first && _last != 0 && delta is >= 15 and <= 450)
        {
            if (_samples < 8) _interval += (delta - _interval) / ++_samples;
            else _interval += .125 * (Math.Clamp(delta, _interval * .45, _interval * 2.2) - _interval);
        }
        _last = now;
    }

    internal bool IsPause(long previousSpace, long now) =>
        previousSpace > 0 && now - previousSpace >= PauseMilliseconds && now - previousSpace < 3000;
}
