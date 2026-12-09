namespace Matsubakira.Services;

/// <summary>
/// Рубрики для канала между постами юнитов: «Слово дня», «Кандзи дня» и викторина — настоящий опрос-квиз Telegram.
/// Выбор зависит от уровня и «зерна» (день + нажатия «Другое»): один и тот же день даёт один и тот же пост.
/// </summary>
public static class TgRubric
{
    /// <summary>Опрос-квиз Telegram: вопрос до 300 знаков, 2–10 вариантов до 100 знаков, пояснение до 200.</summary>
    public sealed record QuizPoll(string Question, string[] Options, int Correct, string Explanation);

    static TgPost.Span B(string t) => new(t, TgPost.St.Bold);
    static TgPost.Span I(string t) => new(t, TgPost.St.Italic);
    static TgPost.Span P(string t) => new(t);
    static TgPost.Span S(string t) => new(t, TgPost.St.Spoiler);

    public static int DaySeed => (int)(DateTime.Today - new DateTime(2024, 1, 1)).TotalDays;

    static T Pick<T>(IReadOnlyList<T> list, int seed) => list[(int)((uint)(seed * 2654435761u) % (uint)list.Count)];

    // ─────────── Слово дня ───────────

    /// <summary>Слово уровня — сначала те, у которых есть пример: пост без примера беднее.</summary>
    public static Word? PickWord(string level, int seed)
    {
        var all = Db.WordsOf(level).ToList();
        var withEx = all.Where(w => w.ExJp.Length > 0).ToList();
        var pool = withEx.Count >= 20 ? withEx : all;
        return pool.Count == 0 ? null : Pick(pool, seed);
    }

    public static List<TgPost.Line> WordPost(Word w, TgPostOptions o)
    {
        var l = new List<TgPost.Line>
        {
            TgPost.Line.Of(P($"🌸 Слово дня · {w.Level}")),
            TgPost.Line.Empty,
            TgPost.Line.Of(w.HasKanji ? new[] { B(w.Jp), P($"（{w.Kana}）") } : new[] { B(w.Jp) }),
        };
        if (o.Romaji) l.Add(TgPost.Line.Of(I(w.Romaji)));
        l.Add(TgPost.Line.Of(P("↳ " + w.Ru)));
        if (w.ExJp.Length > 0)
        {
            l.Add(TgPost.Line.Empty);
            l.Add(TgPost.Line.Of(P("✍️ "), B("Пример")));
            l.Add(TgPost.Line.Of(P("▫️ "), B(w.ExJp)));
            if (o.Romaji) l.Add(TgPost.Line.Of(I(Db.RomajiFor(w.ExJp, Db.KanaFor(w.ExJp) ?? w.ExJp))));
            if (w.ExRu.Length > 0) l.Add(TgPost.Line.Of(P("↳ " + w.ExRu)));
        }
        if (w.HasKanji && o.Quiz)
        {
            l.Add(TgPost.Line.Empty);
            l.Add(TgPost.Line.Of(P("🧠 Закрой чтение и проверь себя: "), B(w.Jp), P(" → "), S(w.Kana)));
        }
        Footer(l, o, "#слово_дня", w.Level);
        return l;
    }

    // ─────────── Кандзи дня ───────────

    public static KanjiInfo? PickKanji(string level, int seed)
    {
        var all = Db.KanjiOf(level).ToList();
        return all.Count == 0 ? null : Pick(all, seed);
    }

    public static List<TgPost.Line> KanjiPost(KanjiInfo k, TgPostOptions o)
    {
        var l = new List<TgPost.Line>
        {
            TgPost.Line.Of(P($"🈴 Кандзи дня · {k.Level}")),
            TgPost.Line.Empty,
            TgPost.Line.Of(B(k.Char), P(" — " + k.Ru)),
        };
        if (!string.IsNullOrWhiteSpace(k.On)) l.Add(TgPost.Line.Of(P("Онъёми (китайское): "), B(k.On)));
        if (!string.IsNullOrWhiteSpace(k.Kun)) l.Add(TgPost.Line.Of(P("Кунъёми (японское): "), B(k.Kun)));
        if (k.Strokes > 0) l.Add(TgPost.Line.Of(P($"Черт: {k.Strokes}")));
        if (k.Examples.Length > 0)
        {
            l.Add(TgPost.Line.Empty);
            l.Add(TgPost.Line.Of(P("✍️ "), B("Слова с этим знаком")));
            foreach (var e in k.Examples.Take(4))
            {
                var parts = new List<TgPost.Span> { P("▫️ "), B(e.Jp) };
                if (e.Kana.Length > 0 && e.Kana != e.Jp) parts.Add(P($"（{e.Kana}）"));
                if (o.Romaji) { parts.Add(P(" ")); parts.Add(I(Kana.ToRomaji(e.Kana.Length > 0 ? e.Kana : e.Jp))); }
                parts.Add(P(" — " + e.Ru));
                l.Add(new TgPost.Line(parts.ToArray()));
            }
        }
        Footer(l, o, "#кандзи_дня", k.Level);
        return l;
    }

    // ─────────── Викторина ───────────

    /// <summary>Чётное зерно — перевод слова, нечётное — пропуск в грамматике уровня (если уроки уровня есть).</summary>
    public static QuizPoll? PickQuiz(string level, int seed)
    {
        var lessons = Db.Grammar.Where(g => g.Level == level && g.Quiz.Length > 0).ToList();
        if (seed % 2 == 1 && lessons.Count > 0)
        {
            var g = Pick(lessons, seed);
            var q = Pick(g.Quiz, seed / 2);
            var opts = q.Options.Distinct().Take(10).ToList();
            if (!opts.Contains(q.Answer)) opts[^1] = q.Answer;
            var rnd = new Random(seed);
            opts = opts.OrderBy(_ => rnd.Next()).ToList();
            return new QuizPoll(Cut($"Вставь пропуск: {q.Question}" + (q.Ru.Length > 0 ? $" ({q.Ru})" : ""), 300),
                opts.Select(x => Cut(x, 100)).ToArray(), opts.IndexOf(q.Answer), Cut($"{q.Filled} — {g.Title}", 200));
        }
        var w = PickWord(level, seed);
        if (w == null) return null;
        var pool = Db.WordsOf(level).Where(x => x.Ru != w.Ru && x.Topic != w.Topic).Select(x => x.Ru).Distinct().ToList();
        var r = new Random(seed);
        var options = pool.OrderBy(_ => r.Next()).Take(3).Append(w.Ru).OrderBy(_ => r.Next()).ToList();
        var word = w.HasKanji ? $"{w.Jp}（{w.Kana}）" : w.Jp;
        return new QuizPoll(Cut($"Как переводится {word}?", 300), options.Select(x => Cut(x, 100)).ToArray(), options.IndexOf(w.Ru),
            Cut($"{w.Jp} — {w.Romaji} — {w.Ru}", 200));
    }

    /// <summary>Викторина текстом — для ручной публикации: варианты списком, ответ под спойлером.</summary>
    public static List<TgPost.Line> QuizPost(QuizPoll q, TgPostOptions o, string level)
    {
        var l = new List<TgPost.Line> { TgPost.Line.Of(P($"❓ Викторина · {level}")), TgPost.Line.Empty, TgPost.Line.Of(B(q.Question)), TgPost.Line.Empty };
        string[] marks = { "1️⃣", "2️⃣", "3️⃣", "4️⃣", "5️⃣", "6️⃣", "7️⃣", "8️⃣", "9️⃣", "🔟" };
        for (int i = 0; i < q.Options.Length; i++) l.Add(TgPost.Line.Of(P($"{marks[i]} {q.Options[i]}")));
        l.Add(TgPost.Line.Empty);
        l.Add(TgPost.Line.Of(P("Ответ: "), S($"{q.Correct + 1} — {q.Options[q.Correct]}. {q.Explanation}")));
        Footer(l, o, "#викторина", level);
        return l;
    }

    static void Footer(List<TgPost.Line> l, TgPostOptions o, string tag, string level)
    {
        if (o.Tags)
        {
            l.Add(TgPost.Line.Empty);
            l.Add(TgPost.Line.Of(P($"{tag} #{level} {(o.ExtraTags ?? "").Trim()}".Trim())));
        }
        if (!string.IsNullOrWhiteSpace(o.Signature))
        {
            if (!o.Tags) l.Add(TgPost.Line.Empty);
            l.Add(TgPost.Line.Of(P(o.Signature.Trim())));
        }
    }

    static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
