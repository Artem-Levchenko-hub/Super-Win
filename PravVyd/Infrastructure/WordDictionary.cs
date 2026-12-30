using System.IO;
using System.Reflection;

namespace PravVyd.Infrastructure;

/// <summary>Частотные словари EN/RU (вшиты как embedded-ресурсы) + список IT-терминов.
/// Отвечает на вопрос «это реальное слово языка?» — основа авто-смены раскладки в обе стороны.</summary>
public sealed class WordDictionary
{
    private readonly HashSet<string> _en;
    private readonly HashSet<string> _ru;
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
                    _en.Add(word);
                else if (word.All(c => c is >= 'а' and <= 'я' or 'ё'))
                {
                    _ru.Add(NormRu(word));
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

    private static string Norm(string w) => w.Trim().ToLowerInvariant();

    // ё→е: списки/ввод могут различаться написанием — приводим к одному виду.
    private static string NormRu(string w) => Norm(w).Replace('ё', 'е');

    private static HashSet<string> Load(string resource, bool russian)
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
            if (w.Length > 0)
                set.Add(w);
        }

        return set;
    }
}
