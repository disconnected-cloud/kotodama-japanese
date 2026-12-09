using Matsubakira.Services;

namespace Kotodama.Tests;

/// <summary>4.3: рубрики для канала — слово, кандзи, викторина в пределах ограничений опросов Telegram.</summary>
public class TgRubricTests
{
    static readonly string[] Levels = { "N5", "N4", "N3", "N2", "N1" };
    static TgPostOptions O => new() { Signature = "@chan" };

    [Fact]
    public void WordAndKanjiPostsForEveryLevel()
    {
        foreach (var lv in Levels)
            for (int seed = 0; seed < 30; seed++)
            {
                var w = TgRubric.PickWord(lv, seed);
                Assert.NotNull(w);
                var wt = TgPost.Render(TgRubric.WordPost(w!, O), "tg");
                Assert.Contains(w!.Jp, wt);
                Assert.Contains("#слово_дня", wt);
                Assert.EndsWith("@chan", wt);
                var k = TgRubric.PickKanji(lv, seed);
                Assert.NotNull(k);
                Assert.Contains(k!.Char, TgPost.Render(TgRubric.KanjiPost(k, O), "html"));
            }
    }

    [Fact]
    public void SameDaySamePost() =>
        Assert.Equal(TgRubric.PickWord("N5", 123)!.Id, TgRubric.PickWord("N5", 123)!.Id);

    [Fact]
    public void QuizFitsTelegramPollLimits()
    {
        foreach (var lv in Levels)
            for (int seed = 0; seed < 60; seed++)
            {
                var q = TgRubric.PickQuiz(lv, seed);
                Assert.NotNull(q);
                Assert.InRange(q!.Question.Length, 1, 300);
                Assert.InRange(q.Options.Length, 2, 10);
                Assert.All(q.Options, o => Assert.InRange(o.Length, 1, 100));
                Assert.Equal(q.Options.Length, q.Options.Distinct().Count());
                Assert.InRange(q.Correct, 0, q.Options.Length - 1);
                Assert.InRange(q.Explanation.Length, 0, 200);
                var text = TgPost.Render(TgRubric.QuizPost(q, O, lv), "tg");
                Assert.Contains("||", text); // ответ под спойлером
            }
    }

    [Fact]
    public void QuizAlternatesWordsAndGrammar()
    {
        Assert.StartsWith("Как переводится", TgRubric.PickQuiz("N5", 2)!.Question);
        Assert.StartsWith("Вставь пропуск", TgRubric.PickQuiz("N5", 3)!.Question);
    }
}
