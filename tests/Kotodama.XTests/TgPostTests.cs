using System.Text.RegularExpressions;
using Matsubakira.Services;
using Matsubakira.Views;

namespace Kotodama.Tests;

/// <summary>4.3: пост юнита для Telegram-канала — у каждого юнита, в пределах лимита, во всех форматах.</summary>
public class TgPostTests
{
    static TgPostOptions All(string format = "tg", int max = 20) => new() { Format = format, MaxItems = max, Signature = "@kotodama_test" };

    [Theory]
    [InlineData("tg")]
    [InlineData("html")]
    [InlineData("text")]
    public void EveryUnitHasPostWithinTelegramLimit(string format)
    {
        foreach (var u in Db.Course)
        {
            var post = TgPost.Build(u, All(format));
            var msgs = TgPost.Split(post, u.Title);
            Assert.NotEmpty(msgs);
            foreach (var m in msgs)
                Assert.True(TgPost.VisibleLength(m) <= TgPost.Limit, $"юнит {u.Num}: {TgPost.VisibleLength(m)} знаков");
            var texts = TgPost.Render(u, All(format));
            Assert.Contains(u.Title, texts[0]);
            Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t)));
            Assert.All(texts, t => Assert.DoesNotContain("\n\n\n", t));
            Assert.Contains("@kotodama_test", texts[^1]);
        }
    }

    [Fact]
    public void EveryUnitHasTheoryAndSelfCheck()
    {
        foreach (var u in Db.Course)
        {
            var post = TgPost.Build(u, All());
            Assert.Contains(post.Sections, s => s.Title == "Теория");
            Assert.Contains(post.Sections, s => s.Title == "Проверь себя");
            Assert.All(post.Sections, s => Assert.NotEmpty(s.Lines));
        }
    }

    [Fact]
    public void HtmlIsEscapedAndBalanced()
    {
        foreach (var u in Db.Course)
            foreach (var t in TgPost.Render(u, All("html")))
            {
                foreach (var tag in new[] { "b", "i", "tg-spoiler", "code" })
                    Assert.Equal(Regex.Matches(t, $"<{tag}>").Count, Regex.Matches(t, $"</{tag}>").Count);
                // кроме разметки, угловых скобок в тексте нет — всё экранировано
                var bare = Regex.Replace(t, "</?(b|i|tg-spoiler|code)>", "");
                Assert.DoesNotContain("<", bare);
            }
    }

    [Fact]
    public void TelegramMarkdownPairsAreClosed()
    {
        foreach (var u in Db.Course)
            foreach (var t in TgPost.Render(u, All("tg")))
            {
                Assert.Equal(0, Regex.Matches(t, @"\*\*").Count % 2);
                Assert.Equal(0, Regex.Matches(t, @"\|\|").Count % 2);
                Assert.Equal(0, Regex.Matches(t, "__").Count % 2);
            }
    }

    [Fact]
    public void SpoilerHidesAnswerInGrammarUnits()
    {
        var u = Db.Course.First(x => x.Steps.Any(s => s.T == "grammar"));
        var tg = string.Join("\n", TgPost.Render(u, All("tg")));
        Assert.Matches(@"\|\|[^|]+\|\|", tg);
        Assert.Contains("<tg-spoiler>", string.Join("\n", TgPost.Render(u, All("html"))));
    }

    [Fact]
    public void SwitchingOffSectionsRemovesThem()
    {
        var u = Db.Course[0];
        var o = new TgPostOptions { Theory = false, Examples = false, Kana = false, Phrases = false, Quiz = false, Tags = false, Romaji = false };
        var post = TgPost.Build(u, o);
        Assert.Empty(post.Sections);
        Assert.Empty(post.Footer);
        var text = TgPost.Render(u, o)[0];
        Assert.Contains(u.Title, text);
    }

    [Fact]
    public void RomajiCanBeHidden()
    {
        var u = Db.Course[0];
        var with = string.Join("\n", TgPost.Render(u, All("text")));
        var without = string.Join("\n", TgPost.Render(u, new TgPostOptions { Format = "text", Romaji = false }));
        Assert.Contains("watashi", with);
        Assert.DoesNotContain("watashi", without);
    }

    [Fact]
    public void LongContentIsSplitIntoNumberedParts()
    {
        var u = Db.Course.OrderByDescending(x => TgPost.VisibleLength(TgPost.Split(TgPost.Build(x, All()), x.Title)[0])).First();
        var o = All();
        var post = TgPost.Build(u, o);
        // искусственно раздуваем: тот же юнит четырежды
        var big = post with { Sections = post.Sections.Concat(post.Sections).Concat(post.Sections).Concat(post.Sections).ToList() };
        var msgs = TgPost.Split(big, u.Title);
        Assert.True(msgs.Count > 1);
        Assert.All(msgs, m => Assert.True(TgPost.VisibleLength(m) <= TgPost.Limit));
        Assert.Contains($"часть 1 из {msgs.Count}", TgPost.Render(msgs[0], "text"));
    }

    [Fact]
    public void KanjiStepsTakeConsecutiveKanji()
    {
        var steps = Db.Course.SelectMany(u => u.Steps.Where(s => s.T == "kanji").Select(s => (u, s))).Where(x => (x.s.Level ?? "N5") == "N5").ToList();
        if (steps.Count < 2) return;
        var a = TgPost.KanjiOfStep(steps[0].u, steps[0].s).First();
        var b = TgPost.KanjiOfStep(steps[1].u, steps[1].s).First();
        Assert.NotEqual(a.Char, b.Char);
    }

    [Fact]
    public void ExportWritesFilePerUnit()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kotodama-tg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Equal(Db.Course.Length, TgPostExport.WriteAll(dir, All()));
            Assert.Equal(Db.Course.Length, Directory.GetFiles(dir).Length);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OptionsSurviveProgressRoundTrip()
    {
        var p = new Progress();
        p.TgPost.Signature = "@chan"; p.TgPost.Format = "html"; p.TgPublished.Add(3);
        var json = System.Text.Json.JsonSerializer.Serialize(p, ProgressJson.Default.Progress);
        var back = System.Text.Json.JsonSerializer.Deserialize(json, ProgressJson.Default.Progress)!;
        Assert.Equal("@chan", back.TgPost.Signature);
        Assert.Equal("html", back.TgPost.Format);
        Assert.Contains(3, back.TgPublished);
        var broken = System.Text.Json.JsonSerializer.Deserialize("{\"TgPost\":null,\"TgPublished\":null}", ProgressJson.Default.Progress)!;
        ProgressStore.Normalize(broken);
        Assert.NotNull(broken.TgPost);
        Assert.NotNull(broken.TgPublished);
    }

    [Fact]
    public void WordsTableCoversEveryNewWordOfUnit()
    {
        foreach (var u in Db.Course)
        {
            var words = TgWords.Of(u);
            var topics = u.Steps.Where(s => s.T == "words").Select(s => s.Topic).ToHashSet();
            Assert.Equal(topics.Count > 0, words.Count > 0);
            var pages = TgWords.Pages(u);
            Assert.All(pages, p => Assert.InRange(p.Count, 1, TgWords.PerImage));
            Assert.True(pages.Count <= 10, $"юнит {u.Num}: {pages.Count} картинок — больше альбома");
            if (words.Count <= TgWords.PerImage * 10) Assert.Equal(words.Count, pages.Sum(p => p.Count));
            // страницы поровну: соседние отличаются не больше чем на строку
            if (pages.Count > 1) Assert.True(pages.Max(p => p.Count) - pages.Min(p => p.Count) <= 1, $"юнит {u.Num}: страницы неровные");
        }
    }

    [Theory]
    [InlineData("сумка, портфель", "сумка, портфель")]
    [InlineData("я; мой", "я")]
    [InlineData("постоянно, всегда (～に)", "постоянно, всегда")]
    [InlineData("(разг.) очень", "очень")]
    public void WordsTableShortTranslation(string ru, string expected) => Assert.Equal(expected, TgWords.Short(ru));

    [Fact]
    public void WordsTableUsesCorrectedDictionary()
    {
        // ошибки старого автоматического словаря: значение другого слова, чужое чтение
        var w = Db.Words.ToDictionary(x => x.Jp + "|" + x.Kana, x => x);
        Assert.DoesNotContain("служить", w["詰める|つめる"].Ru);
        Assert.True(w.ContainsKey("着く|つく"));
        Assert.False(w.ContainsKey("着く|はく"));
        Assert.Contains("солнце", w["太陽|たいよう"].Ru);
        Assert.Contains("太陽", w["太陽|たいよう"].ExJp);
        Assert.Contains("議長", w["議長|ぎちょう"].ExJp);
        Assert.Contains("勤め", w["勤める|つとめる"].ExJp);
    }

    [Fact]
    public void TheoryJapaneseGetsRomaji()
    {
        var t = Reading.WithRomaji("Числа: 11 = 十一 (じゅういち). Особые чтения: 4 — よん, 7 — なな. Четыре часа — よじ. Вежливая форма: 食べます (ем). Частица は (читается «ва»!).");
        Assert.Contains("十一 (じゅういち · juuichi)", t);
        Assert.Contains("よん (yon)", t);
        Assert.Contains("よじ (yoji)", t);
        Assert.Contains("食べます (tabemasu; ем)", t);
        Assert.Contains("は (wa; читается", t);
        Assert.Equal("Уже с латиницей: です (desu).", Reading.WithRomaji("Уже с латиницей: です (desu)."));
        // почти каждая японская вставка теории получает латиницу
        int runs = 0, missing = 0;
        foreach (var u in Db.Course)
            foreach (var p in u.Theory)
            {
                var a = Reading.WithRomaji(p);
                foreach (System.Text.RegularExpressions.Match m in Regex.Matches(p, @"[\u3040-\u30ff\u4e00-\u9fff々]+"))
                {
                    runs++;
                    int i = a.IndexOf(m.Value, StringComparison.Ordinal);
                    if (i < 0 || !Regex.IsMatch(a[(i + m.Length)..], @"^\s*\(?[^)]{0,40}?[a-z]")) missing++;
                }
            }
        Assert.True(missing <= runs / 20, $"без латиницы {missing} из {runs}");
    }
}
