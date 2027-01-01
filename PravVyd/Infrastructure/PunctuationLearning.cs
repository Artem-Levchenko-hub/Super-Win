namespace PravVyd.Infrastructure;

// Независимо от словаря сохраняем только код предпочтения и счётчик
// под непрозрачным идентификатором. В файл не попадают фразы или исправления.
internal sealed partial class LearnedWords
{
    private const int MaxPunctuation = 2048;
    private const string Marks = ".?!, ";
    private readonly Dictionary<string, byte> _punctuation = new(StringComparer.Ordinal);
    internal int PunctuationCount
    {
        get { lock (_gate) return _punctuation.Values.Count(x => (x - 1) % 3 >= 1); }
    }

    private string MarkId(string previous, string last, string next) =>
        Id(string.Concat("mark\0", previous, "\0", last, "\0", next));

    // Код 1..15: один из пяти исходов, от одного до трёх подтверждений.
    // Первая случайная правка ничего не меняет. Противоположная гасит один голос.
    internal void ObserveMark(string previous, string last, string next, char mark, int session)
    {
        int kind = Marks.IndexOf(mark);
        if (kind < 0 || !PunctuationLearning.Word(previous) || !PunctuationLearning.Word(last) ||
            !PunctuationLearning.Word(next)) return;
        lock (_gate)
        {
            if (Session != session) return;
            string id = MarkId(previous, last, next);
            int state = _punctuation.GetValueOrDefault(id);
            if (state == 0)
            {
                if (_punctuation.Count >= MaxPunctuation)
                {
                    var oldest = _punctuation.FirstOrDefault(p => (p.Value - 1) % 3 == 0);
                    if (oldest.Key == null) return;
                    _punctuation.Remove(oldest.Key);
                }
                _punctuation[id] = (byte)(3 * kind + 1);
            }
            else if ((state - 1) / 3 != kind)
            {
                if ((state - 1) % 3 == 0) _punctuation.Remove(id);
                else _punctuation[id] = (byte)(state - 1);
            }
            else if (state % 3 == 0) return;
            else _punctuation[id] = (byte)(state + 1);
            MarkChanged();
        }
    }

    internal char PreferredMark(string previous, string last, string next)
    {
        lock (_gate)
        {
            if (_punctuation.Count == 0 || !_enabled || _closed || _loadFailed) return default;
            int state = _punctuation.GetValueOrDefault(MarkId(previous, last, next));
            return state > 0 && (state - 1) % 3 >= 1 ? Marks[(state - 1) / 3] : default;
        }
    }
}

internal static class PunctuationLearning
{
    internal static bool Word(string word) => word.Length is >= 1 and <= 24 &&
        word.All(c => c is >= 'А' and <= 'я' or 'Ё' or 'ё') &&
        (word.Length == 1 || !word.Skip(1).Any(char.IsUpper));
}
