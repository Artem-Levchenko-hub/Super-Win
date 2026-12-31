using System.Text;

namespace PravVyd.Infrastructure;

/// <summary>Проверка отдельной копии. Не читает буфер обмена, не обращается к чужому окну.</summary>
internal sealed class RussianTextReview(WordDictionary dictionary, bool useModel)
{
    public const int MaxLength = 6000;
    private PunctuationModel? _model;
    public bool ModelFailed { get; private set; }

    public string Check(string source, bool complete, CancellationToken token = default)
    {
        if (source.Length > MaxLength) throw new ArgumentOutOfRangeException(nameof(source));
        var result = new StringBuilder(source.Length);
        int position = 0, sentenceStart = 0;
        bool beginning = true, afterStop = false;
        while (position < source.Length)
        {
            token.ThrowIfCancellationRequested();
            if (char.IsWhiteSpace(source[position]))
            {
                if (source[position] is '\r' or '\n')
                {
                    beginning = true;
                    afterStop = false;
                    sentenceStart = position + 1;
                }
                result.Append(source[position++]);
                continue;
            }

            int end = WordEnd(source, position);
            var first = source[position..end];
            if (!RussianToken(first))
            {
                // Узкое исключение для названия в русской фразе. Ссылки, команды и имена файлов не трогаем.
                if (complete && !beginning && first.TrimEnd(',', '.', '!', '?') is "wechat" or "WeChat" or "Wechat" &&
                    RussianContext(source, position) && !source.AsSpan(end).TrimStart().StartsWith("-", StringComparison.Ordinal))
                {
                    result.Append("WeChat").Append(first.AsSpan(6));
                    int next = SkipSpaces(source, end);
                    if (first.Length == 6 && (source.AsSpan(next).StartsWith("но ", StringComparison.Ordinal) ||
                        source.AsSpan(next).StartsWith("а ", StringComparison.Ordinal))) result.Append(',');
                }
                else result.Append(first);
                position = end;
                if (complete && !beginning && IsNumber(first))
                {
                    int after = SkipSpaces(source, position);
                    if (after == source.Length || source[after] is '\r' or '\n')
                        result.Append(MixedEnding(source[sentenceStart..position]));
                }
                afterStop = beginning = RussianPunctuation.EndsSentence(first);
                if (beginning) sentenceStart = position;
                continue;
            }

            // Сохраняем пробелы, табуляцию и неразрывные пробелы, но читаем слова одной фразой.
            var words = new List<string> { first };
            Dictionary<int, string>? spaces = null;
            int normalizedLength = first.Length;
            position = end;
            while (position < source.Length && words[^1][^1] is not ('.' or '?' or '!'))
            {
                int next = SkipSpaces(source, position);
                if (next == source.Length || source[next] is '\r' or '\n') break;
                end = WordEnd(source, next);
                string word = source[next..end];
                if (!RussianToken(word)) break;
                if (next != position + 1 || source[position] != ' ')
                    (spaces ??= [])[normalizedLength] = source[position..next];
                words.Add(word);
                normalizedLength += 1 + word.Length;
                position = end;
            }

            bool ended = words[^1][^1] is '.' or '?' or '!';
            int tail = SkipSpaces(source, position);
            bool lineEnd = tail == source.Length || source[tail] is '\r' or '\n';
            string edited = ReviewSentence(words, beginning, complete, lineEnd && !ended, token);
            if (spaces is not null)
                edited = RestoreSpaces(string.Join(' ', words), edited, spaces);
            if (!beginning && complete && lineEnd && !ended && char.IsLetter(edited[^1]))
                edited += MixedEnding(source[sentenceStart..position]);
            if (complete && beginning && (words.Count >= 2 || afterStop || ended) && char.IsLower(edited[0]))
                result.Append(char.ToUpperInvariant(edited[0])).Append(edited, 1, edited.Length - 1);
            else
                result.Append(edited);
            afterStop = beginning = ended && RussianPunctuation.EndsSentence(words[^1]);
            if (beginning) sentenceStart = position;
        }
        return result.ToString();
    }

    private static bool RussianContext(string text, int position)
    {
        var prefix = text.AsSpan(0, position).TrimEnd();
        int space = prefix.LastIndexOfAny(' ', '\t', '\n');
        return prefix[(space + 1)..].ToString().ToLowerInvariant() is
            "в" or "через" or "мессенджер" or "мессенджере" or "приложении" or "есть" or "используют"
            or "используем" or "макса" or "работает" or "из" or "про";
    }

    // Числа и сокращения делят окно модели, но не обязательно заканчивают предложение.
    private static string MixedEnding(string sentence)
    {
        var words = sentence.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int russian = 0;
        foreach (var word in words)
        {
            if (RussianToken(word)) russian++;
            else if (!IsNumber(word)) return "";
        }
        return russian < 2 ? "" : RussianPunctuation.ReviewEnd(string.Join(' ', words), default).ToString();
    }

    // Одна десятичная запятая или точка внутри числа. Версии, адреса и формулы не принимаем.
    private static bool IsNumber(ReadOnlySpan<char> word)
    {
        if (word.IsEmpty) return false;
        if (word[0] is '+' or '-' or '−') word = word[1..];
        if (word.Length > 0 && word[^1] == '%') word = word[..^1];
        if (word.Length is 0 or > 12 || !char.IsAsciiDigit(word[0]) || !char.IsAsciiDigit(word[^1]))
            return false;
        bool fraction = false;
        foreach (char c in word)
        {
            if (char.IsAsciiDigit(c)) continue;
            if (fraction || c is not (',' or '.')) return false;
            fraction = true;
        }
        return true;
    }

    private static int WordEnd(string source, int position)
    {
        while (position < source.Length && !char.IsWhiteSpace(source[position])) position++;
        return position;
    }

    private static int SkipSpaces(string source, int position)
    {
        while (position < source.Length && char.IsWhiteSpace(source[position]) && source[position] is not ('\r' or '\n'))
            position++;
        return position;
    }

    private static bool RussianToken(string word)
    {
        string letters = word.TrimEnd(',', '.', '?', '!');
        return RussianPunctuation.IsWord(letters) && word.Length - letters.Length <= 2;
    }

    private static string RestoreSpaces(string normalized, string edited, Dictionary<int, string> spaces)
    {
        var output = new StringBuilder();
        int i = 0, j = 0;
        while (i < normalized.Length && j < edited.Length)
        {
            if (normalized[i] == edited[j])
            {
                if (normalized[i] == ' ' && spaces.TryGetValue(i, out var gap))
                {
                    output.Append(gap);
                }
                else output.Append(edited[j]);
                i++;
                j++;
            }
            else
            {
                var (removed, added) = ReviewHighlights.NextMatch(normalized, i, edited, j);
                output.Append(edited, j, added);
                i += removed;
                j += added;
            }
        }
        // В «какой  нибудь» дефис заменяет весь разделитель. Остальные интервалы сохраняются.
        return output.Append(edited, j, edited.Length - j).ToString();
    }

    private string ReviewSentence(List<string> words, bool beginning, bool complete, bool lineEnd, CancellationToken token)
    {
        // Как при печати, но любые исправления происходят только в предварительном просмотре.
        var corrected = new List<string>(words.Count);
        var ready = new StringBuilder();
        int from = 0, length = 0;
        for (int current = 0; current < words.Count; current++)
        {
            token.ThrowIfCancellationRequested();
            var word = words[current];
            if (complete && beginning && from == 0 && corrected.Count >= 2 && char.IsUpper(word[0]))
            {
                string prefix = string.Join(' ', corrected);
                string next = word.TrimEnd(',', '.', '?', '!');
                var boundary = RussianPunctuation.BeforeNewSentence(prefix, next, Predict(prefix + " " + next), false);
                if (boundary is null && useModel && current + 1 < words.Count && next == word)
                {
                    int right = 1;
                    while (right < 4 && current + right < words.Count && char.IsLower(words[current + right][0])) right++;
                    if (right >= 2)
                    {
                        string phrase = prefix + " " + string.Join(' ', words.GetRange(current, right));
                        if (RussianPunctuation.DelayedBoundary(phrase, Predict(phrase), false) is { } delayed &&
                            delayed.Offset == prefix.Length) boundary = delayed.Mark;
                    }
                }
                if (boundary is char mark)
                {
                    corrected[^1] += mark;
                    ready.Append(Punctuate(corrected, true, false, token)).Append(' ');
                    corrected.Clear();
                    length = 0;
                }
            }
            corrected.Add(word);
            length += word.Length + 1;
            while (corrected.Count - from > 30 || length > 420) length -= corrected[from++].Length + 1;
            var input = string.Join(' ', corrected.GetRange(from, corrected.Count - from));
            string? proposal = RussianWritingRules.Correct(input, true, clipped: !beginning || from != 0,
                pending: current < words.Count - 1);
            if (proposal is null || new WritingEdit(input, proposal).ChangesPersonal(dictionary)) continue;
            corrected.RemoveRange(from, corrected.Count - from);
            corrected.AddRange(proposal.Split(' '));
            length = proposal.Length + 1;
        }

        return ready.Append(Punctuate(corrected, beginning, complete && beginning && lineEnd, token)).ToString();
    }

    private string Punctuate(List<string> corrected, bool beginning, bool finish, CancellationToken token)
    {
        // На длинной строке окна перекрываются. Место стыка получает контекст с обеих сторон.
        for (int start = 0; start < corrected.Count - 1;)
        {
            token.ThrowIfCancellationRequested();
            int end = start, chars = 0;
            while (end < corrected.Count && end - start < 32 && chars + corrected[end].Length < 490)
                chars += corrected[end++].Length + 1;
            bool last = end == corrected.Count;
            var text = string.Join(' ', corrected.GetRange(start, end - start));
            bool clipped = !beginning || start != 0;
            var marks = Predict(text);
            if (last && finish && start > 0 && char.IsLetter(text[^1]))
                text += RussianPunctuation.ReviewEnd(string.Join(' ', corrected), marks.Length == 0 ? default : marks[^1]);
            var updated = RussianPunctuation.Insert(text, marks, true, finish: finish && last, clipped: clipped,
                review: true) ?? text;
            // После постановки точки наконец различим «он учиться» и «он учиться пришёл».
            if (last && finish && updated.Length > 0 && updated[^1] is '.' or '?' or '!' &&
                RussianWritingRules.Correct(updated, true, clipped: clipped) is { } closed &&
                !new WritingEdit(updated, closed).ChangesPersonal(dictionary))
                updated = closed;
            var parts = updated.Split(' ');
            corrected.RemoveRange(start, end - start);
            corrected.InsertRange(start, parts);
            if (last) break;
            start += Math.Max(1, parts.Length - 8);
        }
        return string.Join(' ', corrected);
    }

    private MarkScores[] Predict(string input)
    {
        if (!useModel || ModelFailed) return [];
        try { return (_model ??= new PunctuationModel()).Predict(input); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or InvalidOperationException)
        {
            ModelFailed = true;
            return [];
        }
    }
}
