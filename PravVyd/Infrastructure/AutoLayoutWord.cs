namespace PravVyd.Infrastructure;

/// <summary>Только текущее слово, в двух раскладках. Без доступа к окнам и буферу обмена.</summary>
internal sealed class AutoLayoutWord(WordDictionary dictionary)
{
    private const int Limit = 40;
    private const string Opening = "(\"";
    private const string Closing = ".,!?:;)\"'";
    private readonly char[] _en = new char[Limit];
    private readonly char[] _ru = new char[Limit];
    private int _length;
    internal int Length => _length;
    public bool IsEmpty => _length == 0;

    public string? Original(bool russian) =>
        _length is >= 1 and <= Limit ? new string(russian ? _ru : _en, 0, _length) : null;

    public bool CanLearn(string input, bool russian) =>
        LearnedWords.Candidate(input) is { } word && !Known(word, russian);

    public void Append(int vk, bool shift, bool caps)
    {
        // Пропускаем длинное слово целиком. Цифры и прочие неподходящие клавиши
        // занимают позицию с '\0', чтобы не исправить хвост логина или имени файла.
        if (_length < Limit)
            (_en[_length], _ru[_length]) = LayoutConverter.ReadKey(vk, shift, caps);
        _length++;
    }

    public void Backspace()
    {
        if (_length > 0 && --_length < Limit)
            _en[_length] = _ru[_length] = '\0';
    }

    public void Reset()
    {
        Array.Clear(_en);
        Array.Clear(_ru);
        _length = 0;
    }

    public string? Suggest(bool russian)
    {
        if (_length is < 2 or > Limit)
            return null;

        var source = russian ? _ru : _en;
        var target = russian ? _en : _ru;
        if (source.AsSpan(0, _length).ContainsAny('\0', '@'))
            return null;

        int start = 0, end = _length;
        while (start < end && Opening.Contains(source[start]))
            start++;
        // Апостроф в начале может быть русской «э», как в 'ne → эту.
        if (start < end && source[start] == '\'' && source[end - 1] == '\'')
            start++;
        while (end > start && Closing.Contains(source[end - 1]))
            end--;
        // «ул.» и «янв.» — сокращения даже при наличии словарного совпадения в другой раскладке.
        if (russian && end > start && end < _length && source[end] == '.' &&
            !RussianPunctuation.EndsSentence(new string(source, start, end - start + 1))) return null;

        // Валидное исходное слово, включая IT-термины, всегда имеет приоритет.
        if (end > start)
        {
            var original = new string(source, start, end - start);
            if (Known(original, russian))
            {
                // При явном выборе меняем именно это слово. В «lf.» точка не должна
                // превращать подтверждённое «да» в более длинное «даю».
                if (!dictionary.PreferAlternative(original, russian) || !IsWord(target, start, end, !russian))
                    return null;
                return new string(source, 0, start) + new string(target, start, end - start)
                    + new string(source, end, _length - end);
            }
        }

        // Сначала ищем самое длинное чтение: в k.,k. обе точки означают «ю».
        // Знак в конце мог быть набран в любой из двух раскладок.
        for (end = _length; end >= 2; end--)
        {
            if (IsWord(target, 0, end, !russian))
                return new string(target, 0, _length);
            if (start > 0 && IsWord(target, start, end, !russian))
                return new string(source, 0, start) + new string(target, start, _length - start);

            var i = end - 1;
            if (Closing.Contains(source[i]))
                target[i] = source[i];
            else if (!Closing.Contains(target[i]))
                break;
        }
        return null;
    }

    private bool IsWord(char[] text, int start, int end, bool russian)
    {
        if (end - start < 2)
            return false;
        for (int i = start; i < end; i++)
            if (!char.IsLetter(text[i]))
                return false;
        return Known(new string(text, start, end - start), russian);
    }

    private bool Known(string text, bool russian) =>
        russian ? dictionary.IsRussian(text) : dictionary.IsEnglish(text);
}
