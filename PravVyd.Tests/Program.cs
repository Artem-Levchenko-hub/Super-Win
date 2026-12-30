using PravVyd.Infrastructure;

// Локальный прогон без установки глобальных хуков и без отправки клавиш в активное окно.
// Вход тестов — позиции клавиш на US-клавиатуре, включая Shift, а не готовый текст.
var word = new AutoLayoutWord(new WordDictionary());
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

Console.WriteLine($"AutoLayout: {passed}/{passed + failed}");
return failed == 0 ? 0 : 1;
