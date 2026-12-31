using System.Text;

namespace PravVyd.Infrastructure;

/// <summary>Перекладка текста по позиции клавиш QWERTY↔ЙЦУКЕН (исправление неправильной раскладки).</summary>
public static class LayoutConverter
{
    private const string En = "qwertyuiop[]asdfghjkl;'zxcvbnm,./`QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?~";
    private const string Ru = "йцукенгшщзхъфывапролджэячсмитьбю.ёЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,Ё";

    private static readonly Dictionary<char, char> EnToRu = Build(En, Ru);
    private static readonly Dictionary<char, char> RuToEn = Build(Ru, En);

    /// <summary>Конвертит текст в другую раскладку. Направление по содержимому: есть кириллица → RU→EN, иначе EN→RU.</summary>
    public static string Convert(string text)
    {
        var hasCyrillic = text.Any(c => c is (>= 'А' and <= 'я') or 'ё' or 'Ё');
        var map = hasCyrillic ? RuToEn : EnToRu;

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
            builder.Append(map.TryGetValue(c, out var mapped) ? mapped : c);

        return builder.ToString();
    }

    // Одна физическая клавиша даёт два варианта. Caps Lock влияет на Х, но не на [.
    internal static (char English, char Russian) ReadKey(int vk, bool shift, bool caps)
    {
        if (vk is >= 'A' and <= 'Z')
        {
            var letter = (char)((shift ^ caps ? 'A' : 'a') + vk - 'A');
            return (letter, EnToRu[letter]);
        }

        if (shift && vk is >= '0' and <= '9')
            return (")!@#$%^&*("[vk - '0'], ")!\"№;%:?*("[vk - '0']);
        // Дефис нужен для контекста «почему кто-то молчит». Составное слово
        // по-прежнему не подходит для смены раскладки или обучения.
        if (!shift && vk == 0xBD) return ('-', '-');

        var key = vk switch
        {
            0xDB => shift ? '{' : '[',
            0xDD => shift ? '}' : ']',
            0xBA => shift ? ':' : ';',
            0xDE => shift ? '"' : '\'',
            0xBC => shift ? '<' : ',',
            0xBE => shift ? '>' : '.',
            0xBF => shift ? '?' : '/',
            0xC0 => shift ? '~' : '`',
            _ => '\0',
        };
        if (key == '\0')
            return default;

        var ru = EnToRu[key];
        if (caps && char.IsLetter(ru))
            ru = shift ? char.ToLowerInvariant(ru) : char.ToUpperInvariant(ru);
        return (key, ru);
    }

    private static Dictionary<char, char> Build(string from, string to)
    {
        var map = new Dictionary<char, char>(from.Length);
        for (var i = 0; i < from.Length && i < to.Length; i++)
            map[from[i]] = to[i];

        return map;
    }
}
