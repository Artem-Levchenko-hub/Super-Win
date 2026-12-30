namespace PravVyd.Infrastructure;

internal readonly record struct ContextWord(string Text, bool Common);

/// <summary>Удерживает только спорное окончание фразы до следующего пробела.</summary>
internal sealed class AutoLayoutPhrase
{
    private const int MaxWords = 5;
    private const int MaxChars = 64;
    private int _sourceWords;
    private int _pending;
    private bool _canConfirm = true;
    private string _translated = "";
    public string Prefix { get; private set; } = "";
    public int[]? Field { get; private set; }

    public void Reset()
    {
        _sourceWords = _pending = 0;
        _canConfirm = true;
        Field = null;
        Prefix = _translated = "";
    }

    public string? Resolve(string original, string? direct, ContextWord? alternative,
        int[]? field, bool prefixMatches)
    {
        if (field is null || !field.AsSpan().SequenceEqual(Field) || !prefixMatches ||
            Prefix.Length + original.Length > MaxChars)
            Reset();

        if (direct is not null)
        {
            var replacement = _translated + direct;
            Reset();
            return replacement;
        }

        if (alternative is null || field is null || _sourceWords >= 2 ||
            (_sourceWords > 0 && alternative.Value.Common))
        {
            // Даже одно обычное слово защищает последующее сокращение: «use ns» или «github vs».
            // Более сильную подсказку по сочетаниям букв отклоняем после двух слов.
            // Сам текст уже законченных слов не нужен.
            var sameLanguage = _sourceWords;
            Reset();
            if (field is not null && original.All(char.IsLetter))
            {
                _sourceWords = Math.Min(2, sameLanguage + 1);
                Field = field;
            }
            return null;
        }

        var candidate = alternative.Value;
        // vs может быть началом «мы хотим» или частью сравнения «Ye vs Drake».
        // В таком случае ждём однозначное слово, даже если обе альтернативы частотные.
        var canConfirm = candidate.Common && !original.Equals("vs", StringComparison.OrdinalIgnoreCase);
        if (_pending > 0 && _canConfirm && canConfirm && _sourceWords == 0
            && (original.Length > 1 || Prefix.Length > 2 * _pending))
        {
            // Даже без однозначного слова два частотных варианта усиливают друг друга: lf ns → да ты.
            var replacement = _translated + candidate.Text;
            Reset();
            return replacement;
        }

        if (_pending == MaxWords)
            Reset();
        _canConfirm &= canConfirm;
        Field = field;
        Prefix += original + " ";
        _translated += candidate.Text + " ";
        _pending++;
        return null;
    }
}
