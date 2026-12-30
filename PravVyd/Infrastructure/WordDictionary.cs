using System.IO;
using System.Reflection;

namespace PravVyd.Infrastructure;

/// <summary>Частотные словари EN/RU (вшиты как embedded-ресурсы) + список IT-терминов.
/// Отвечает на вопрос «это реальное слово языка?» — основа авто-смены раскладки в обе стороны.</summary>
public sealed class WordDictionary
{
    private readonly HashSet<string> _en;
    private readonly HashSet<string> _ru;
    private readonly Dictionary<(char, int), string[]> _byInitial;
    private readonly HashSet<string> _common = new(StringComparer.Ordinal);
    private readonly HashSet<string> _personal = new(StringComparer.Ordinal);
    private readonly HashSet<(char, char, char)> _triples = new();
    private readonly HashSet<string> _preferredRussianKeys = new(StringComparer.Ordinal) { "dr", "dj" };

    // латиница без гласных, но валидные термины — НЕ конвертим EN→RU (иначе sql→ыйд).
    private static readonly HashSet<string> ItTerms = new(StringComparer.Ordinal)
    {
        "sql", "html", "css", "php", "xml", "json", "http", "https", "www", "ftp", "ssh",
        "sdk", "api", "npm", "git", "jvm", "jdk", "csv", "pdf", "png", "jpg", "jpeg", "gif",
        "svg", "yml", "yaml", "js", "ts", "tsx", "jsx", "py", "rs", "go", "cpp", "cs",
        "db", "sqlite", "mysql", "psql", "nginx", "dns", "tcp", "udp", "ip", "ssl", "tls",
        "jwt", "orm", "mvc", "crud", "regex", "cli", "gui", "ui", "ux", "ci", "cd", "vm",
        "vpn", "url", "uri", "uuid", "ascii", "utf", "ram", "cpu", "gpu", "ssd", "hdd",
        "linux", "unix", "bash", "zsh", "vim", "grep", "curl", "wget", "docker", "k8s",
        "redis", "mongodb", "postgres", "kafka", "github", "gitlab", "devops", "frontend",
        "backend", "kwargs", "args", "stdin", "stdout", "stderr", "env", "tmp", "src", "dist",
        "javascript", "typescript", "vscode", "openai", "chatgpt",
    };

    internal LearnedWords? Learning { get; }

    public WordDictionary(string? personalFile = null) : this(personalFile, null) { }

    internal WordDictionary(string? personalFile, LearnedWords? learning)
    {
        Learning = learning;
        _en = Load("PravVyd.Resources.en_words.txt", russian: false);
        _ru = Load("PravVyd.Resources.ru_words.txt", russian: true);
        if (personalFile is not null)
            LoadPersonal(personalFile);
        // Ссылки на готовые строки, чтобы на пробеле не создавать сотни вариантов слова.
        _byInitial = _ru.Where(w => w.Length is >= 4 and <= 19)
            .GroupBy(w => (w[0], w.Length)).ToDictionary(g => g.Key, g => g.ToArray());
    }

    // Исключения для коротких слов в переписке. Регистр важен для Dr., DR и DJ.
    internal bool PreferAlternative(string word, bool russian)
    {
        if (!russian && _preferredRussianKeys.Contains(word))
            return true;
        if (Learning is null || !word.All(char.IsLower) || ItTerms.Contains(word) || Learning.IsConfirmed(word))
            return false;
        var other = LayoutConverter.Convert(word);
        return !(russian && _preferredRussianKeys.Contains(other)) && Learning.IsConfirmed(other);
    }

    private void LoadPersonal(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 2 * 1024 * 1024)
                return;
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                var word = Norm(line);
                var preferred = word.StartsWith('+');
                if (preferred)
                    word = word[1..];
                if (word.Length is < 2 or > 40)
                    continue;
                if (!preferred && word.All(char.IsAsciiLetter))
                {
                    _en.Add(word);
                    _personal.Add(word);
                }
                else if (word.All(c => c is >= 'а' and <= 'я' or 'ё'))
                {
                    _ru.Add(NormRu(word));
                    _personal.Add(NormRu(word));
                    if (preferred)
                        _preferredRussianKeys.Add(LayoutConverter.Convert(word));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Необязательный локальный файл. Встроенные словари остаются доступны.
        }
    }

    public bool IsEnglish(string word)
    {
        var w = Norm(word);
        return _en.Contains(w) || ItTerms.Contains(w) || Learning?.Contains(w) == true;
    }

    public bool IsRussian(string word)
    {
        var w = NormRu(word);
        return _ru.Contains(w) || Learning?.Contains(w) == true;
    }

    internal bool IsPersonal(string word)
    {
        var w = NormRu(word);
        return _personal.Contains(w) || Learning?.Contains(w) == true;
    }

    internal bool ProtectedSpelling(string word) =>
        IsPersonal(word) || ItTerms.Contains(Norm(word)) || _preferredRussianKeys.Contains(Norm(word));

    private static string Norm(string w) => w.Trim().ToLowerInvariant();

    // ё→е: списки/ввод могут различаться написанием — приводим к одному виду.
    private static string NormRu(string w) => Norm(w).Replace('ё', 'е');

    // Слабая подсказка используется только вместе с другими словами той же фразы.
    internal ContextWord? InContext(string input, bool russian)
    {
        var word = input.EndsWith(',') ? input[..^1] : input;
        if (word.Length is 0 or > 24 || word.Skip(1).Any(char.IsUpper)
            || !word.All(c => russian ? c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё'
                                      : char.IsAsciiLetter(c)))
            return null;
        var source = NormRu(word);
        if (_personal.Contains(source) || ItTerms.Contains(source) || Learning?.Contains(source) == true ||
            source is "vk" or "dr" or "dj" || (word.Length > 1 && _common.Contains(source)) ||
            (word.Length >= 4 && (_en.Contains(source) || _ru.Contains(source))))
            return null;

        var converted = LayoutConverter.Convert(word);
        var target = NormRu(converted);
        if (!target.All(char.IsLetter) || (russian && _preferredRussianKeys.Contains(target)))
            return null;
        var common = target.Length == 1
            ? (russian ? "ia" : "явисуаок").Contains(target[0])
            : _common.Contains(target);
        if (!common)
        {
            // Незнакомое слово допускаем только при явной разнице в сочетаемости букв.
            // Например, в «приветосики» все тройки встречаются в словаре, в ghbdtnjcbrb — почти нет.
            if (source.Length < 5 || _en.Contains(source) || _ru.Contains(source) ||
                MissingTriples(source) * 2 < source.Length - 2 || MissingTriples(target) != 0)
                return null;
        }
        return new ContextWord(converted + input[word.Length..], common);
    }

    private int MissingTriples(string word)
    {
        int missing = 0;
        for (int i = 2; i < word.Length; i++)
            if (!_triples.Contains((word[i - 2], word[i - 1], word[i])))
                missing++;
        return missing;
    }

    // Проверяем только внутренние опечатки. По началу и окончанию слова нельзя
    // надёжно отличить осознанную словоформу от случайной замены клавиши.
    internal string? UniqueRussianTypo(string word)
    {
        if (word.Length is < 5 or > 18 || !word.All(c => c is >= 'а' and <= 'я') || IsRussian(word))
            return null;

        bool rare = MissingTriples(word) > 0;
        string? best = null;
        bool allowed = false;
        const string keys = "йцукенгшщзхъ фывапролджэ ячсмитьбю";
        var input = word.AsSpan();
        for (int length = word.Length - 1; length <= word.Length + 1; length++)
        {
            if (!_byInitial.TryGetValue((word[0], length), out var options)) continue;
            foreach (var option in options)
            {
                var correct = option.AsSpan();
                int i = input.CommonPrefixLength(correct);
                if (i == Math.Min(input.Length, length)) continue;
                bool plausible;
                if (length > input.Length)
                {
                    if (!input[i..].SequenceEqual(correct[(i + 1)..])) continue;
                    plausible = rare;
                }
                else if (length < input.Length)
                {
                    if (!input[(i + 1)..].SequenceEqual(correct[i..])) continue;
                    plausible = rare && input[i - 1] == input[i];
                }
                else if (input[(i + 1)..].SequenceEqual(correct[(i + 1)..]))
                {
                    plausible = rare && i < input.Length - 1 &&
                        Math.Abs(keys.IndexOf(input[i]) - keys.IndexOf(correct[i])) == 1;
                }
                else
                {
                    if (i + 1 >= length || input[i] != correct[i + 1] || input[i + 1] != correct[i] ||
                        !input[(i + 2)..].SequenceEqual(correct[(i + 2)..])) continue;
                    plausible = i < length - 2;
                }

                // Даже менее вероятное второе чтение делает выбор неоднозначным.
                if (best != null) return null;
                best = option;
                allowed = plausible;
            }
        }
        return allowed && best is not null && !IsPersonal(best) ? best : null;
    }

    private HashSet<string> Load(string resource, bool russian)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream is null)
            return set;

        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var w = russian ? NormRu(line) : Norm(line);
            if (w.Length == 0 || !set.Add(w))
                continue;
            // Оба встроенных списка упорядочены по убыванию частоты.
            if (set.Count <= 1500)
                _common.Add(w);
            for (int i = 2; i < w.Length; i++)
                _triples.Add((w[i - 2], w[i - 1], w[i]));
        }

        return set;
    }
}
