namespace PravVyd.Infrastructure;

internal static class ReviewHighlights
{
    // Подсветка строится по результату проверки и не меняет текст, который копирует пользователь.
    internal static IEnumerable<(int Start, int Length, bool Changed)> Ranges(string source, string result)
    {
        var highlight = new bool[result.Length];
        int i = 0, j = 0;
        while (i < source.Length && j < result.Length)
        {
            if (source[i] == result[j]) { i++; j++; continue; }
            var (removed, added) = NextMatch(source, i, result, j);
            if (added == 0)
            {
                // После удаления подсвечиваем оставшееся слово рядом с исправлением.
                int k = j;
                while (k < result.Length && char.IsLetter(result[k])) highlight[k++] = true;
                if (k == j && j > 0) highlight[j - 1] = true;
            }
            else Array.Fill(highlight, true, j, added);
            i += removed;
            j += added;
        }
        if (j < result.Length) Array.Fill(highlight, true, j, result.Length - j);
        if (i < source.Length && j > 0) highlight[j - 1] = true;
        for (int p = 1; p < result.Length; p++)
            if (char.IsSurrogatePair(result[p - 1], result[p]))
                highlight[p] = highlight[p - 1] = highlight[p] || highlight[p - 1];

        for (int start = 0; start < result.Length;)
        {
            int end = start + 1;
            while (end < result.Length && highlight[end] == highlight[start]) end++;
            yield return (start, end - start, highlight[start]);
            start = end;
        }
    }

    internal static (int Removed, int Added) NextMatch(string source, int i, string result, int j)
    {
        // Правки короткие. Ищем ближайший общий фрагмент, без матрицы на весь документ.
        for (int distance = 1; distance <= 24; distance++)
        {
            for (int x = 0; x <= distance && i + x < source.Length; x++)
            {
                int y = distance - x;
                if (j + y >= result.Length || source[i + x] != result[j + y]) continue;
                int size = Math.Min(3, Math.Min(source.Length - i - x, result.Length - j - y));
                if (source.AsSpan(i + x, size).SequenceEqual(result.AsSpan(j + y, size))) return (x, y);
            }
        }
        return (1, 1);
    }
}
