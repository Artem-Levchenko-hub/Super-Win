namespace PravVyd.Infrastructure;

internal sealed record MarkSample(string Previous, string Last, char Mark, string Next,
    int[] Field, int Session, int Revision)
{
    private string? Restored { get; init; }
    internal bool IsUndo => Restored != null;
    internal string Text => Restored ?? $"{Previous} {Last}{Mark} {Next}";

    // Учитываем Ctrl+Z только при точном восстановлении исходной фразы.
    // Временный якорь начинается с двух слов перед знаком. Автозамены
    // слов и несколько вставок не дают однозначного примера.
    internal static MarkSample? Undo(WritingEdit edit, int[] field, int session, int revision)
    {
        int at = edit.Start;
        bool restoringComma = edit.RevisesComma(at);
        if (!restoringComma && !edit.SentenceStart(at) && !edit.SentenceMark(at) ||
            edit.Before.Length - at > RussianPunctuation.MaxSuffix) return null;
        int space = edit.Before.LastIndexOf(' ', at - 1);
        if (space < 1) return null;
        int from = edit.Before.LastIndexOf(' ', space - 1) + 1;
        int first = at + (restoringComma ? 2 : 1);
        int end = edit.Before.IndexOf(' ', first);
        var previous = edit.Before[from..space];
        var last = edit.Before[(space + 1)..at];
        var next = edit.Before[first..(end < 0 ? edit.Before.Length : end)].TrimEnd(',', '.', '?', '!');
        if (!PunctuationLearning.Word(previous) || !PunctuationLearning.Word(last) ||
            !PunctuationLearning.Word(next)) return null;
        return new MarkSample(previous, last, restoringComma ? ',' : ' ', next, field, session, revision)
            { Restored = edit.Before[from..] };
    }
}

// Только физически набранный знак между двумя словами. Состояние не переносится
// между полями, через автозамену, смену языка или отключение обучения.
internal sealed class PunctuationFeedback
{
    private int[]? _field;
    private string? _previous, _last;
    private char _mark;
    private int _session;
    private MarkSample? _pending;

    internal void Clear()
    {
        _field = null;
        _previous = _last = null;
        _mark = default;
        _pending = null;
    }

    internal void Typed(string raw, int[]? field, int? session, int revision)
    {
        _pending = null;
        if (field is null || session is null || raw.Length is 0 or > 25)
        {
            Clear();
            return;
        }
        char mark = raw[^1] is '.' or '!' or '?' or ',' ? raw[^1] : default;
        string word = mark == default ? raw : raw[..^1];
        if (!PunctuationLearning.Word(word) || mark == '.' && !RussianPunctuation.EndsSentence(raw))
        {
            Clear();
            return;
        }
        if (session != _session || !field.AsSpan().SequenceEqual(_field)) Clear();
        _field = field;
        _session = session.Value;
        if (_previous != null && _last != null && _mark != default && mark == default)
            _pending = new MarkSample(_previous, _last, _mark, word, field, _session, revision);
        _previous = _mark == default ? _last : null;
        _last = word;
        _mark = mark;
    }

    internal MarkSample? Take(int revision)
    {
        var sample = _pending;
        _pending = null;
        return sample?.Revision == revision ? sample : null;
    }
}
