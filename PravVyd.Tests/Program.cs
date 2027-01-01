using PravVyd.Infrastructure;

// Локальный прогон без установки глобальных хуков и без отправки клавиш в активное окно.
// Вход тестов — позиции клавиш на US-клавиатуре, включая Shift, а не готовый текст.
var standard = new WordDictionary();
var word = new AutoLayoutWord(standard);
int passed = 0, failed = 0;
const string plain = "`1234567890[];',./-";
const string shifted = "~!@#$%^&*(){}:\"<>?_";
int[] codes = [0xC0, '1', '2', '3', '4', '5', '6', '7', '8', '9', '0',
    0xDB, 0xDD, 0xBA, 0xDE, 0xBC, 0xBE, 0xBF, 0xBD];

void Type(string keys, bool caps = false)
{
    foreach (var key in keys)
    {
        if (key == '\b')
        {
            word.Backspace();
            continue;
        }

        if (char.IsAsciiLetter(key))
        {
            word.Append(char.ToUpperInvariant(key), char.IsUpper(key), caps);
            continue;
        }
        var index = plain.IndexOf(key);
        var shift = index < 0;
        if (shift)
            index = shifted.IndexOf(key);
        if (index < 0)
            throw new ArgumentException($"Нет тестовой клавиши для {key}");
        word.Append(codes[index], shift, caps);
    }
}

void Check(string keys, string? expected, bool ru = false, bool caps = false)
{
    Type(keys, caps);
    var actual = word.Suggest(ru);
    word.Reset();
    if (actual == expected)
        passed++;
    else
    {
        failed++;
        Console.Error.WriteLine($"{(ru ? "RU" : "EN")} {keys}: ожидалось [{expected}], получено [{actual}]");
    }
}

Check("ghbdtn", "привет");
Check("dr", "вк");
Check("dr,", "вк,");
Check("dr!", "вк!");
Check("dr.", "вк.");
Check("(dr)", "(вк)");
Check("dr", null, ru: true);
Check("dr/", null, ru: true); // На русской раскладке точка набирается клавишей /.
Check("Dr.", null);
Check("DR", null);
Check("dr.ru", null);
Check("user_dr", null);
Check("vk", null);
Check("dj", "во");
Check("dj.", "во.");
Check("dj", null, ru: true);
Check("DJ", null);
Check("Dj", null);
Check("dcnhjtyyjq", "встроенной");
Check("dcnhjtyyjq", null, ru: true);
Check("drkflrt", "вкладке");
Check("drkflrt", null, ru: true);
Check("drkflrt.", "вкладке.");
Check("nu", null);
Check("nu", null, ru: true);
Check("nktuhfv", null);
Check("ntktuhfv", "телеграм");
Check("drjynfrnt", "вконтакте");
Check("fdnjgthtdjlxbr", "автопереводчик");
Check("Ghbdtn", "Привет");
Check("ghbdtn", "ПРИВЕТ", caps: true);
Check("Ghbdtn", "пРИВЕТ", caps: true);
Check("ghbDtn", "приВет");
Check("hello", "hello", ru: true);
Check("Hello", "Hello", ru: true);
Check("hello", "HELLO", ru: true, caps: true);
Check("world", "world", ru: true);
Check("github", "github", ru: true);
Check("ChatGPT", "ChatGPT", ru: true);
Check("sql", "sql", ru: true);
Check("ghbdtn,", "привет,");
Check("Ghbdtn!", "Привет!");
Check("rfr?", "как?");
Check("rfr&", "как?");
Check("ghbdtn...", "привет...");
Check("ghbdtn?!", "привет?!");
Check("ghbdtn/", "привет.");
Check("(ghbdtn)", "(привет)");
Check("\"ghbdtn\"", "\"привет\"");
Check("hello,", "hello,", ru: true);
Check("hello?", "hello,", ru: true);
Check("hello.", "hello.", ru: true);
Check("hello!", "hello!", ru: true);
Check("k.,k.", "люблю");
Check("k.,k.,", "люблю,");
Check("vj;yj", "можно");
Check("cgfcb,j", "спасибо");
Check("'nj", "это");
Check("'ne", "эту");
Check("{jhjij", "Хорошо");
Check("[jhjij", "ХОРОШО", caps: true);
Check("`krf", "ёлка");
Check("~krf", "Ёлка");
Check("ghbdtx\bn", "привет");
Check("ghbdtn1\b", "привет");
Check("ghbdtn,\b!", "привет!");

foreach (var keys in new[] { "", "a", "f", "ns", "lf", "it.", "hello", "Hello,", "github", "sql",
    "html", "API", "JSON", "user_ghbdtn", "1ghbdtn", "ghbdtn42", "x-ghbdtn", "ghbdtn@",
    "mail@ghbdtn", "https://ghbdtn", "file.ghbdtn", "qzxxzz", new string('x', 41) + "ghbdtn" })
    Check(keys, null);

foreach (var keys in new[] { "ghbdtn", "vbh", "k.,k.", "rfr", "ghbdtn!", "j,d", "ntcn", "here" })
    Check(keys, null, ru: true);
foreach (var abbr in new[] { "ул.", "янв.", "февр.", "акад.", "пер.", "просп.", "кв.", "руб." })
    Check(LayoutConverter.Convert(abbr), null, ru: true);

Type("ghb");
word.Reset();
Check("dtn", null);

// Файл с тестовыми словами не связан с личным словарём пользователя.
var path = Path.GetTempFileName();
try
{
    File.WriteAllLines(path, ["  Которадар ", "Catscope", "x1", "два слова", "aбв", "+тг"]);
    var personal = new WordDictionary(path);
    word = new AutoLayoutWord(personal);
    Check("rjnjhflfh", "которадар");
    Check("catscope", "catscope", ru: true);
    Check("nu", "тг");
    Check("NU", null);
    Check("nu", null, ru: true);
    if (personal.IsRussian("два слова") || personal.IsRussian("aбв") || personal.IsEnglish("x1"))
        throw new Exception("Личный словарь принял недопустимую строку.");
}
finally
{
    File.Delete(path);
}
word = new AutoLayoutWord(new WordDictionary(path));
Check("ghbdtn", "привет");
Check("rjnjhflfh", null);

void Expect(bool condition, string name)
{
    if (condition) passed++;
    else
    {
        failed++;
        Console.Error.WriteLine($"Failed: {name}");
    }
}

// Последовательные пробелы. Проверяем промежуточный результат и замену ровно одного суффикса.
void Phrase(string keys, string expected, bool ru = false, WordDictionary? dictionary = null,
    bool changeField = false, bool mismatch = false, bool reset = false)
{
    var dict = dictionary ?? standard;
    var before = word;
    word = new AutoLayoutWord(dict);
    var phrase = new AutoLayoutPhrase();
    var result = "";
    foreach (var token in keys.Split(' '))
    {
        if (reset) phrase.Reset();
        Type(token);
        var original = word.Original(ru);
        var direct = word.Suggest(ru);
        word.Reset();
        if (original is null)
        {
            phrase.Reset();
            result += " ";
            continue;
        }
        var alternative = direct is null ? dict.InContext(original, ru) : null;
        int[] field = [1, changeField && result.Length > 0 ? 2 : 1];
        var prefix = !mismatch && result.EndsWith(phrase.Prefix, StringComparison.Ordinal);
        var replacement = phrase.Resolve(original, direct, alternative, field, prefix);
        result += original;
        if (replacement is not null)
        {
            result = result[..^replacement.Length] + replacement;
            ru = !ru;
        }
        result += " ";
    }
    Expect(result == expected + " ", $"phrase [{keys}] expected [{expected}] got [{result}]");
    word = before;
}

Phrase("z", "z");
Phrase("ns", "ns");
Phrase("z [jxe", "я хочу");
Phrase("Z [jxe", "Я хочу");
Phrase("lf, rjytxyj!", "да, конечно!");
Phrase("ns rfr", "ты как");
Phrase("lf ns", "да ты");
Phrase("z d dr", "я в вк");
Phrase("d dcnhjtyyjq drkflrt", "в встроенной вкладке");
Phrase("dj dcnhjtyyjq drkflrt", "во встроенной вкладке");
Phrase("z yt gjybvf.", "я не понимаю");
Phrase("ghbdtnjcbrb rfr", "приветосики как");
Phrase("rjnjhflfh ghbdtn", "которадар привет");
Phrase("I want", "I want", ru: true);
Phrase("hi world", "hi world", ru: true);
Phrase("i want", "i want");
Phrase("hello ghbdtn", "hello привет");
Phrase("use ns ghbdtn", "use ns привет");
Phrase("we use ns ghbdtn", "we use ns привет");
Phrase("sql ghbdtn", "sql привет");
Phrase("vk ghbdtn", "vk привет");
Phrase("DJ ghbdtn", "DJ привет");
Phrase("here ghbdtn", "here привет");
Phrase("qzxxzz ghbdtn", "qzxxzz привет");
Phrase("foo.bar ghbdtn", "foo.bar привет");
Expect(standard.InContext("abc123", false) is null, "ignore numbers in a phrase");
Phrase("z. [jxe", "z. хочу");
Phrase("z  [jxe", "z  хочу");
Phrase("z [jxe", "z хочу", changeField: true);
Phrase("z [jxe", "z хочу", mismatch: true);
Phrase("z [jxe", "z хочу", reset: true);
Phrase("z hello [jxe", "z hello хочу");
Phrase("z [jxw\be", "я хочу");
Phrase("z d vjcrdt", "я в москве");
Phrase("z [jxe hello", "я хочу hello");
Phrase("LF ghbdtn", "LF привет");
Phrase("github vs ghbdtn", "github vs привет");
Phrase("Herb vs spice", "Herb vs spice");
Phrase("herb ghbdtn", "herb привет");
Phrase("tot vs toddler", "tot vs toddler");
Phrase("Ye vs Drake", "Ye vs Drake");
Phrase("vs [jnbv", "мы хотим");
Phrase("lf vs [jnbv", "да мы хотим");

// Профиль в отдельном временном каталоге. Проверяем и реальные запись/чтение Windows DPAPI.
var dir = Directory.CreateTempSubdirectory("PravVyd.Tests-");
var learnedFile = Path.Combine(dir.FullName, "learned-v1.dat");
var manualFile = Path.Combine(dir.FullName, "personal-words.txt");
try
{
    File.WriteAllText(manualFile, "+тг");
    using (var early = new LearnedWords(Path.Combine(dir.FullName, "missing", "test.dat"), true))
    {
        early.Observe("catscope", early.Session!.Value);
        early.Forget();
        Expect(!early.Status.HasData, "clear before first save");
    }
    using (var learning = new LearnedWords(learnedFile, enabled: true))
    {
        var session = learning.Session!.Value;
        var dictionary = new WordDictionary(manualFile, learning);
        word = new AutoLayoutWord(dictionary);
        foreach (var invalid in new[] { "12345", "https://example", "abc@work", "aьc", "два слова", "id_foo",
                     "aBcdEf", "слово1", "aa", "aaaaaaaa", "ghbdtn", "abc\0def", new string('а', 25) })
            learning.Observe(invalid, session);
        Expect(!learning.Status.HasData, "unsafe or unsuitable input discarded");
        Expect(!word.CanLearn("привет,", true) && !word.CanLearn("git", false), "no known words");
        Expect(word.CanLearn("Которадар!", true), "new punctuated word qualifies");
        learning.Observe("Которадар!", session);
        Check("rjnjhflfh", null);
        learning.Observe("которадар", session);
        Expect(learning.Status.Learned == 0, "two appearances below threshold");
        Check("rjnjhflfh", null);
    }
    using (var learning = new LearnedWords(learnedFile, enabled: true))
    {
        var dictionary = new WordDictionary(manualFile, learning);
        word = new AutoLayoutWord(dictionary);
        var session = learning.Session!.Value;
        learning.Observe("которадар,", session);
        Expect(learning.Status.Learned == 1, "third occurrence across restart");
        Check("rjnjhflfh", "которадар");
        Check("Rjnjhflfh!", "Которадар!");
        Check("rjnjhflfh", null, ru: true);
        learning.Observe("catscope", session, manual: true);
        Check("catscope", "catscope", ru: true);
        Check("lf", null);
        Expect(LearnedWords.Candidate("два слова ", manual: true) is null, "no learning from a selected phrase");
        learning.Observe("да ", session, manual: true);
        Check("lf", "да");
        Check("lf.", "да.");
        Check("(lf).", "(да).");
        Check("LF", null);
        Check("lf", null, ru: true);
        learning.Observe("lf", session, manual: true);
        Check("lf", null);
        Check("lf", "lf", ru: true);
        Phrase("lf ghbdtn", "lf привет", dictionary: dictionary);
        learning.Observe("ыйд", session, manual: true);
        Check("sql", null);
        learning.Enabled = false;
        Expect(learning.Session is null, "paused");
        learning.Observe("наклейкомат", session, manual: true);
        Expect(!learning.Contains("наклейкомат"), "no learning while paused");
        learning.Enabled = true;
        learning.Observe("наклейкомат", session, manual: true);
        Expect(!learning.Contains("наклейкомат"), "old session invalidated");
        Check("rjnjhflfh", "которадар");
    }
    var encrypted = File.ReadAllBytes(learnedFile);
    var profile = System.Security.Cryptography.ProtectedData.Unprotect(encrypted, null,
        System.Security.Cryptography.DataProtectionScope.CurrentUser);
    using (var doc = System.Text.Json.JsonDocument.Parse(profile))
    {
        var scores = doc.RootElement.GetProperty("Scores").EnumerateObject().ToArray();
        Expect(scores.Length > 0 && scores.All(p => p.Name.Length == 64 && p.Name.All(char.IsAsciiHexDigit) &&
            p.Value.GetByte() is >= 1 and <= 4), "only keyed identifiers and counters");
    }
    using (var learning = new LearnedWords(learnedFile, enabled: false))
    {
        word = new AutoLayoutWord(new WordDictionary(manualFile, learning));
        Check("catscope", "catscope", ru: true);
        Check("rjnjhflfh", "которадар");
        learning.Enabled = true;
        var session = learning.Session!.Value;
        learning.Observe("наклейкомат", session);
        learning.Forget();
        learning.Observe("наклейкомат", session, manual: true);
        Expect(!learning.Status.HasData, "reset cancels queued writes and prior sessions");
        Check("rjnjhflfh", null);
        Check("nu", "тг");
        Check("dr", "вк");
    }
    Expect(!File.Exists(learnedFile) && File.ReadAllText(manualFile) == "+тг", "manual dictionary remains");
    File.WriteAllText(learnedFile, "invalid");
    using (var learning = new LearnedWords(learnedFile, true))
    {
        Expect(learning.Status.Error && learning.Session is null, "invalid profile fails closed");
        word = new AutoLayoutWord(new WordDictionary(manualFile, learning));
        Check("ghbdtn", "привет");
    }
    Expect(File.ReadAllText(learnedFile) == "invalid", "damaged file not overwritten");
    var delayed = Path.Combine(dir.FullName, "retry.dat");
    using (var learning = new LearnedWords(delayed, true))
    {
        using (File.Create(delayed + ".tmp"))
        {
            learning.Observe("которадар", learning.Session!.Value, manual: true);
            Expect(SpinWait.SpinUntil(() => learning.Status.Error, 3000), "report locked temporary file");
        }
        Expect(SpinWait.SpinUntil(() => !learning.Status.Error && File.Exists(delayed), 5000),
            "retry after temporary lock without additional input");
    }
    File.Delete(delayed);
    File.Delete(delayed + ".tmp");
}
finally
{
    File.Delete(learnedFile);
    File.Delete(manualFile);
    dir.Delete();
}

WritingRulesTests.Run(Expect);
GrammarTests.Run(Expect);
ConversationTests.Run(Expect);
LiveSentenceTests.Run(standard, Expect);
SentenceTransitionTests.Run(standard, Expect);
MixedLayoutTests.Run(Expect);
AdaptiveWritingTests.Run(standard, Expect);
if (args is ["--sentence-model", var folder]) SentenceTransitionTests.CheckModel(folder, Expect);
FluencyTests.Run(Expect);
PunctuationTests.Run(standard, Expect);
TextReviewTests.Run(standard, Expect);
NeuralTests.Run(standard, Expect);
Console.WriteLine($"AutoLayout: {passed}/{passed + failed}");
return failed == 0 ? 0 : 1;
