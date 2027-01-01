using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PravVyd.Infrastructure;

/// <summary>Локальные счётчики слов. Не сохраняет текст, последовательность ввода или названия окон.</summary>
internal sealed partial class LearnedWords : IDisposable
{
    private const byte Threshold = 3;
    private const byte Confirmed = 4;
    private const int MaxEntries = 16384;
    private readonly string _path;
    private readonly object _gate = new();
    private readonly object _writer = new();
    private readonly Timer _timer;
    private readonly Dictionary<string, byte> _scores = new(StringComparer.Ordinal);
    private byte[] _key = RandomNumberGenerator.GetBytes(32);
    private bool _enabled;
    private bool _closed;
    private bool _dirty;
    private bool _loadFailed;
    private bool _saveFailed;
    private int _retryDelay = 1500;
    private int _generation;

    private sealed record Profile(byte[] Key, Dictionary<string, byte> Scores, Dictionary<string, byte>? Punctuation = null);

    public LearnedWords(string path, bool enabled)
    {
        _path = path;
        _enabled = enabled;
        _timer = new Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length is 0 or > 2 * 1024 * 1024)
                throw new InvalidDataException();
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            var profile = JsonSerializer.Deserialize<Profile>(
                ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
            if (profile?.Key is not { Length: 32 } || profile.Scores is null ||
                profile.Scores.Count > MaxEntries || profile.Scores.Any(p =>
                    p.Key.Length != 64 || !p.Key.All(char.IsAsciiHexDigit) || p.Value is < 1 or > Confirmed))
                throw new InvalidDataException();
            if (profile.Punctuation is { } marks)
            {
                if (marks.Count > MaxPunctuation || marks.Any(p => p.Key.Length != 64 ||
                    !p.Key.All(char.IsAsciiHexDigit) || p.Value is 0 or > 15)) throw new InvalidDataException();
                _punctuation = marks;
            }
            _key = profile.Key;
            _scores = profile.Scores;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Первое использование. Файл создаётся только после первого подходящего слова.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   CryptographicException or JsonException or InvalidDataException)
        {
            _loadFailed = true; // Не затираем профиль, который не удалось прочитать.
        }
    }

    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                _enabled = value;
                _generation++;
            }
        }
    }

    public int? Session
    {
        get { lock (_gate) return _enabled && !_closed && !_loadFailed ? _generation : null; }
    }

    public (int Learned, bool HasData, bool Error) Status
    {
        get
        {
            lock (_gate)
                return (_scores.Values.Count(n => n >= Threshold), _scores.Count > 0 || _punctuation.Count > 0 || _loadFailed,
                    _loadFailed || _saveFailed);
        }
    }

    public bool Contains(string normalized) => Score(normalized) >= Threshold;
    public bool IsConfirmed(string normalized) => Score(normalized) == Confirmed;

    private byte Score(string word)
    {
        lock (_gate)
            return _scores.Count == 0 ? (byte)0 : _scores.GetValueOrDefault(Id(word));
    }

    private string Id(string word) => Convert.ToHexString(
        HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(word.ToLowerInvariant().Replace('ё', 'е'))));

    // Для автоматического обучения берём одно обычное слово или короткую аббревиатуру.
    // Явная правка допускает и двухбуквенное слово, но не фразу или идентификатор.
    public static string? Candidate(string input, bool manual = false)
    {
        if (input.Length > 40)
            return null;
        // При выделении двойным кликом редактор часто захватывает пробел после слова.
        if (manual)
            input = input.Trim(' ', '\t', '\u00A0');
        var word = input.TrimStart('(', '"', '\'').TrimEnd('.', ',', '!', '?', ':', ';', ')', '"', '\'');
        if (word.Length < (manual ? 2 : 3) || word.Length > 24)
            return null;
        var lower = word.ToLowerInvariant();
        if (!lower.All(char.IsAsciiLetter) && !lower.All(c => c is >= 'а' and <= 'я' or 'ё'))
            return null;
        if (!manual)
        {
            var abbreviation = word.Length <= 6 && word.All(char.IsUpper);
            if (!abbreviation && (word.Skip(1).Any(char.IsUpper) ||
                !lower.Any(c => "aeiouyаеёиоуыэюя".Contains(c))))
                return null;
            if (lower.All(c => c == lower[0]))
                return null;
        }
        return lower;
    }

    public void Observe(string word, int session, bool manual = false)
    {
        var normalized = Candidate(word, manual);
        if (normalized is null)
            return;
        lock (_gate)
        {
            if (Session != session)
                return;
            var id = Id(normalized);
            var previous = _scores.GetValueOrDefault(id);
            if (previous >= (manual ? Confirmed : Threshold))
                return;
            if (previous == 0 && _scores.Count >= MaxEntries)
            {
                // Удаляем только неподтверждённые одиночные наблюдения.
                foreach (var key in _scores.Where(p => p.Value == 1).Take(256).Select(p => p.Key).ToArray())
                    _scores.Remove(key);
                if (_scores.Count >= MaxEntries)
                    return;
            }

            if (manual)
            {
                var opposite = Id(LayoutConverter.Convert(normalized));
                if (_scores.GetValueOrDefault(opposite) == Confirmed)
                    _scores[opposite] = Threshold;
            }
            _scores[id] = manual ? Confirmed : (byte)(previous + 1);
            MarkChanged();
        }
    }

    private void MarkChanged()
    {
        if (!_dirty || _saveFailed) _timer.Change(750, Timeout.Infinite);
        _dirty = true;
    }

    // Снимок под короткой блокировкой. Шифрование и запись выполняются вне потока клавиатуры.
    private void Save()
    {
        lock (_writer)
        {
            KeyValuePair<string, byte>[] snapshot;
            Dictionary<string, byte>? marks;
            byte[] key;
            lock (_gate)
            {
                if (!_dirty)
                    return;
                snapshot = _scores.ToArray();
                marks = _punctuation.Count == 0 ? null : new(_punctuation);
                key = _key;
                _dirty = false;
            }
            try
            {
                var scores = snapshot.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .ToDictionary(p => p.Key, p => p.Value);
                var data = JsonSerializer.SerializeToUtf8Bytes(new Profile(key, scores, marks));
                var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllBytes(_path + ".tmp", encrypted);
                File.Move(_path + ".tmp", _path, overwrite: true);
                lock (_gate)
                {
                    _saveFailed = false;
                    _retryDelay = 1500;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                lock (_gate)
                {
                    _dirty = _saveFailed = true;
                    if (!_closed)
                    {
                        _timer.Change(_retryDelay, Timeout.Infinite);
                        _retryDelay = Math.Min(60000, _retryDelay * 2);
                    }
                }
            }
        }
    }

    public void Forget()
    {
        lock (_writer)
        {
            try
            {
                File.Delete(_path + ".tmp");
                File.Delete(_path);
            }
            catch (DirectoryNotFoundException)
            {
                // Ещё нет каталога при сбросе до первой записи.
            }
            lock (_gate)
            {
                _generation++;
                _scores.Clear();
                _punctuation.Clear();
                _retryDelay = 1500;
                _key = RandomNumberGenerator.GetBytes(32);
                _loadFailed = _saveFailed = _dirty = false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) _closed = true;
        _timer.Dispose();
        Save();
    }
}
