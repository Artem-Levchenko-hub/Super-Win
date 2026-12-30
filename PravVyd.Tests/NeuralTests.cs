using PravVyd.Infrastructure;
using PravVyd.Settings;

internal static class NeuralTests
{
    public static void Run(WordDictionary dictionary, Action<bool, string> expect)
    {
        // Эталонные логиты из исходного float32 RuBERT-tiny, без квантования.
        var bert = new TinyBert();
        var greeting = bert.Predict("Добрый", "", true, 14);
        var topic = bert.Predict("У меня есть", "", true, 40);
        expect(greeting[0].Word == "день" && Math.Abs(greeting[0].Score - 8.73f) < 0.25f, "добрый день");
        expect(topic.Any(i => i.Word == "вопрос" && Math.Abs(i.Score - 5.90f) < 0.25f), "вопрос");
        var both = bert.Predict("Я думаю,", "он прав", true, 40);
        expect(both[0].Word == "что" && Math.Abs(both[0].Score - 14.23f) < 0.25f, "two-sided prediction");
        var english = bert.Predict("I live", "London", false, 40);
        expect(english[0].Word == "in" && Math.Abs(english[0].Score - 14.56f) < 0.25f, "EN prediction");
        expect(WritingAssistant.Choose("денб", greeting, WritingMode.Economy) == "день", "context typo");
        expect(WritingAssistant.Choose("денб", topic, WritingMode.Extended) is null, "same typo, wrong context");
        expect(WritingAssistant.Choose("вапрос", topic, WritingMode.Extended) == "вопрос", "one vowel");
        expect(WritingAssistant.Choose("деннь", greeting, WritingMode.Extended) == "день", "repeat");
        expect(WritingAssistant.Choose("вопросс", topic, WritingMode.Extended) is null, "вопрос or вопросы");
        expect(WritingAssistant.Choose("вопорс", topic, WritingMode.Extended) == "вопрос", "swap");
        expect(WritingAssistant.Choose("вопос", topic, WritingMode.Extended) == "вопрос", "missing");
        expect(WritingAssistant.Choose("денб", greeting, WritingMode.Off) is null, "no neural when off");
        expect(WritingAssistant.Choose("деньг", [new("день", 8), new("деньги", 7.9f)],
            WritingMode.Extended) is null, "reject close alternatives");

        using var worker = new NeuralContext();
        var first = worker.Submit("Добрый", "", true, WritingMode.Economy);
        var last = worker.Submit("Я думаю,", "он прав", true, WritingMode.Extended);
        expect(SpinWait.SpinUntil(() => worker.TryRead(last) is not null, 5000), "worker responds");
        expect(worker.TryRead(last)?[0].Word == "что" && worker.TryRead(first) is null, "no stale response");
        worker.Clear();
        expect(worker.TryRead(last) is null, "cancelled context");
        int[] field = [7, 9];
        using var writer = new WritingAssistant(dictionary, WritingMode.Extended);
        writer.Remember("Добрый", true, field);
        expect(SpinWait.SpinUntil(() => writer.Plan("денб", true, null, field)?.After == "Добрый день", 5000),
            "semantic correction on space");
        expect(writer.Plan("денб", true, null, [9,7]) is null, "another field");
        expect(writer.Plan("Денб", true, null, field) is null, "keep proper name");
        expect(writer.Plan("день", true, null, field) is null, "keep correctly spelled word");
        expect(writer.Plan("денб2", true, null, field) is null, "keep identifier");
        writer.Clear();
        expect(writer.Plan("денб", true, null, field) is null, "no isolated guessing");
        writer.Remember("руку", true, field);
        writer.Preview("шы", true, field);
        expect(!writer.NeedsRightContext && writer.Plan("шы", true, "is", field) is null,
            "keep a real Russian word before an English one");
        writer.Clear();
        writer.Remember("бальшое", true, field);
        writer.Preview("спасибо", true, field);
        expect(SpinWait.SpinUntil(() => writer.Plan("спасибо", true, null, field)?.After == "большое спасибо", 3000),
            "right context repairs an unknown previous word");
        expect(writer.Plan("спасибом", true, null, field) is null, "right word changed");
        expect(writer.Plan("спасибо", true, null, [7,8]) is null, "another field on right");
        expect(writer.Plan("другое", true, "other", field) is null, "changed next word");
        writer.Clear();
        writer.Remember("я хочу", true, field);
        expect(writer.Plan("учится", true, null, field)?.After == "я хочу учиться", "grammar");
        expect(dictionary.UniqueRussianTypo("сдеалть") == "сделать", "internal transposition");
        expect(dictionary.UniqueRussianTypo("спасбио") == "спасибо", "internal typo");
        expect(dictionary.UniqueRussianTypo("сделать") is null, "keep known");
        expect(dictionary.UniqueRussianTypo("вопросс") is null, "ambiguous ending");
        expect(dictionary.UniqueRussianTypo("Jira") is null, "preserve identifiers");
        expect(writer.Plan("сдеалть", true, null, field)?.After == "я хочу сделать", "extended spelling");
        writer.Mode = WritingMode.Economy;
        expect(writer.Plan("сдеалть", true, null, field)?.After == "я хочу сделать", "economy spelling");
        var insert = new WritingEdit("пожалуста", "пожалуйста");
        var complex = new WritingEdit("слова", "фразам");
        expect(insert.IsSingleInsertion(insert.Start) && !complex.IsSingleInsertion(complex.Start),
            "no destructive edits when a field could be full");
        writer.Mode = WritingMode.Off;
        expect(writer.Plan("учится", true, null, field) is null, "off");
    }
}
