using System.Text;

namespace Matsubakira.Services;

/// <summary>Настройки поста для Telegram: какие разделы включать и чем подписать. Хранятся в прогрессе.</summary>
public sealed class TgPostOptions
{
    public bool Theory { get; set; } = true;
    public bool Examples { get; set; } = true;
    public bool Kana { get; set; } = true;
    public bool Grammar { get; set; } = true;
    public bool Words { get; set; } = true;
    public bool Kanji { get; set; } = true;
    public bool Phrases { get; set; } = true;
    public bool Dialog { get; set; } = true;
    public bool Quiz { get; set; } = true;
    public bool Romaji { get; set; } = true;
    public bool Tags { get; set; } = true;
    public bool Cover { get; set; } = true;               // бот публикует обложку юнита перед текстом
    public bool WordsTable { get; set; } = true;          // и таблицу новых слов картинкой (кандзи · кана · латиница · перевод)
    public int MaxItems { get; set; } = 8;                 // слов, фраз, реплик, кандзи в разделе
    public string Format { get; set; } = "tg";             // tg — разметка Telegram, html — для ботов, text — без разметки
    public string ExtraTags { get; set; } = "#японский #kotodama";
    public string Signature { get; set; } = "";            // подпись канала: «@my_channel» или «Японский каждый день»
}

/// <summary>
/// Пост о юните для Telegram-канала: заголовок, разделы, проверка себя со спойлером, хэштеги.
/// Строится как модель (разделы → строки → куски с начертанием) и выводится в трёх форматах.
/// Длинный юнит делится на несколько сообщений по границам разделов — у Telegram предел 4096 знаков.
/// </summary>
public static class TgPost
{
    public const int Limit = 4096;
    const int Budget = 3900; // запас: Telegram считает длину после разбора разметки, эмодзи бывают из двух UTF-16

    public enum St { Plain, Bold, Italic, Spoiler, Code }
    public sealed record Span(string Text, St Style = St.Plain);
    public sealed record Line(Span[] Spans)
    {
        public static Line Of(params Span[] s) => new(s);
        public static readonly Line Empty = new(Array.Empty<Span>());
        public int Length => Spans.Sum(s => s.Text.Length);
    }
    public sealed record Section(string Emoji, string Title, List<Line> Lines);
    public sealed record Post(string Unit, List<Section> Sections, List<Line> Footer);

    static Span B(string t) => new(t, St.Bold);
    static Span I(string t) => new(t, St.Italic);
    static Span P(string t) => new(t);

    // ─────────── Сборка ───────────

    public static Post Build(CourseUnit u, TgPostOptions o)
    {
        var secs = new List<Section>();
        if (o.Theory && u.Theory.Length > 0)
        {
            var l = new List<Line>();
            foreach (var p in u.Theory) { if (l.Count > 0) l.Add(Line.Empty); l.Add(Line.Of(P(o.Romaji ? Reading.WithRomaji(p) : p))); }
            secs.Add(new("📖", "Теория", l));
        }
        if (o.Examples && u.Examples.Length > 0)
            secs.Add(new("✍️", "Примеры", Examples(u.Examples.Select(e => (e.Jp, e.Kana, e.Ru)), o)));

        foreach (var s in u.Steps)
        {
            switch (s.T)
            {
                case "kana" when o.Kana:
                    secs.Add(KanaSection(s)); break;
                case "grammar" when o.Grammar && s.Id >= 1 && s.Id <= Db.Grammar.Length:
                    secs.Add(GrammarSection(Db.Grammar[s.Id - 1], o)); break;
                case "words" when o.Words && s.Topic != null:
                {
                    var ws = Db.Words.Where(w => w.Topic == s.Topic).Take(o.MaxItems).ToList();
                    if (ws.Count == 0) break;
                    var l = ws.Select(w => Line.Of(new[] { P("▫️ "), B(w.Jp) }
                        .Concat(w.HasKanji ? new[] { P($"（{w.Kana}）") } : Array.Empty<Span>())
                        .Concat(o.Romaji ? new[] { P(" "), I(w.Romaji) } : Array.Empty<Span>())
                        .Append(P(" — " + w.Ru)).ToArray())).ToList();
                    var all = Db.Words.Count(w => w.Topic == s.Topic);
                    if (o.WordsTable && all > ws.Count) l.Add(Line.Of(I($"…и ещё {all - ws.Count} — все слова в таблице на картинке")));
                    secs.Add(new("🗂", "Слова: " + s.Topic, l));
                    break;
                }
                case "kanji" when o.Kanji:
                {
                    var ks = KanjiOfStep(u, s).Take(Math.Min(o.MaxItems, Math.Max(1, s.Count))).ToList();
                    if (ks.Count == 0) break;
                    var l = ks.Select(k => Line.Of(B(k.Char), P(" — " + k.Ru), P(Readings(k)))).ToList();
                    // у юнита бывает несколько шагов кандзи — заголовок с диапазоном знаков различает их
                    secs.Add(new("🈴", ks.Count > 1 ? $"Кандзи {s.Level ?? "N5"}: {ks[0].Char}…{ks[^1].Char}" : $"Кандзи {s.Level ?? "N5"}", l));
                    break;
                }
                case "speech" when o.Phrases && s.Id >= 1 && s.Id <= Db.SpeechLessons.Length:
                {
                    var sl = Db.SpeechLessons[s.Id - 1];
                    var l = Examples(sl.Items.Take(o.MaxItems).Select(i => (i.Jp, i.Kana, i.Ru)), o);
                    secs.Add(new("🗣", "Скажи вслух: " + sl.Title, l));
                    break;
                }
                case "dialog" when o.Dialog && s.Id >= 1 && s.Id <= Db.Dialogs.Length:
                {
                    var d = Db.Dialogs[s.Id - 1];
                    var l = new List<Line>();
                    foreach (var ln in d.Lines.Take(o.MaxItems))
                    {
                        var role = ln.Speaker >= 0 && ln.Speaker < d.Roles.Length ? d.Roles[ln.Speaker] : "";
                        if (l.Count > 0) l.Add(Line.Empty);
                        l.Add(Line.Of(B(role.Length > 0 ? role + ": " : "— "), P(ln.Jp)));
                        if (o.Romaji) l.Add(Line.Of(I(ln.Romaji)));
                        l.Add(Line.Of(P("↳ " + ln.Ru)));
                    }
                    secs.Add(new("💬", "Диалог: " + d.Title, l));
                    break;
                }
            }
        }
        if (o.Quiz && QuizSection(u) is { } q) secs.Add(q);

        var footer = new List<Line>();
        if (o.Tags)
        {
            var tags = $"#{u.Level} #юнит{u.Num} " + (o.ExtraTags ?? "").Trim();
            footer.Add(Line.Of(P(tags.Trim())));
        }
        if (!string.IsNullOrWhiteSpace(o.Signature)) footer.Add(Line.Of(P(o.Signature.Trim())));
        return new Post($"Юнит {u.Num} · {u.Level}", secs, footer);
    }

    static List<Line> Examples(IEnumerable<(string Jp, string Kana, string Ru)> items, TgPostOptions o)
    {
        var l = new List<Line>();
        foreach (var (jp, kana, ru) in items)
        {
            if (l.Count > 0) l.Add(Line.Empty);
            l.Add(Line.Of(P("▫️ "), B(jp)));
            if (o.Romaji) l.Add(Line.Of(I(Db.RomajiFor(jp, kana.Length > 0 ? kana : Db.KanaFor(jp) ?? jp))));
            l.Add(Line.Of(P("↳ " + ru)));
        }
        return l;
    }

    static Section KanaSection(CourseStep s)
    {
        bool kata = s.Script == "k";
        IEnumerable<KanaCell?[]> rows = s.Rows != null
            ? s.Rows.Where(r => r >= 0 && r < Services.Kana.BasicGrid.Count).Select(r => Services.Kana.BasicGrid[r])
            : (s.Group ?? Services.Kana.Basic) switch
            {
                Services.Kana.Dakuten => Services.Kana.DakutenGrid,
                Services.Kana.Combo => Services.Kana.ComboGrid,
                _ => Services.Kana.BasicGrid,
            };
        var l = rows.Select(r => r.OfType<KanaCell>().ToArray()).Where(r => r.Length > 0)
            .Select(r => Line.Of(r.SelectMany((c, i) => new[] { B(c.Get(kata)), P(" " + c.Romaji + (i < r.Length - 1 ? " · " : "")) }).ToArray()))
            .ToList();
        return new(kata ? "🔠" : "🔤", (kata ? "Катакана" : "Хирагана") + ": знаки урока", l);
    }

    static Section GrammarSection(GrammarLesson g, TgPostOptions o)
    {
        var l = new List<Line>();
        if (g.Intro.Length > 0) l.Add(Line.Of(P(g.Intro)));
        foreach (var pt in g.Points)
        {
            l.Add(Line.Empty);
            l.Add(Line.Of(P("📌 "), B(pt.Pattern)));
            if (pt.Explain.Length > 0) l.Add(Line.Of(P(pt.Explain)));
            foreach (var ex in pt.Examples.Take(1))
            {
                l.Add(Line.Of(P("▫️ "), B(ex.Jp)));
                if (o.Romaji) l.Add(Line.Of(I(ex.Romaji)));
                l.Add(Line.Of(P("↳ " + ex.Ru)));
            }
        }
        return new("📐", "Грамматика: " + g.Title, l);
    }

    /// <summary>Какие кандзи учит этот шаг: шаги одного уровня идут по порядку пути, каждый берёт следующие Count знаков.</summary>
    public static IEnumerable<KanjiInfo> KanjiOfStep(CourseUnit u, CourseStep step)
    {
        var level = step.Level ?? "N5";
        int skip = 0;
        foreach (var cu in Db.Course)
            foreach (var s in cu.Steps)
            {
                if (ReferenceEquals(s, step)) return Db.KanjiOf(level).Skip(skip);
                if (s.T == "kanji" && (s.Level ?? "N5") == level) skip += s.Count;
            }
        return Db.KanjiOf(level);
    }

    static string Readings(KanjiInfo k)
    {
        var parts = new[] { k.On, k.Kun }.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        return parts.Length == 0 ? "" : " (" + string.Join("; ", parts) + ")";
    }

    /// <summary>Проверь себя: два вопроса из грамматики юнита, иначе — перевод слов или фраз. Ответ — под спойлером.</summary>
    static Section? QuizSection(CourseUnit u)
    {
        var l = new List<Line>();
        var rnd = new Random(u.Id * 31);
        var gq = u.Steps.Where(s => s.T == "grammar" && s.Id >= 1 && s.Id <= Db.Grammar.Length)
            .SelectMany(s => Db.Grammar[s.Id - 1].Quiz.Take(1)).Take(2);
        foreach (var q in gq)
            {
                if (l.Count > 0) l.Add(Line.Empty);
                l.Add(Line.Of(P("❓ "), B(q.Question), P(q.Ru.Length > 0 ? $" ({q.Ru})" : "")));
                l.Add(Line.Of(P("Варианты: " + string.Join(" / ", q.Options))));
                l.Add(Line.Of(P("Ответ: "), new Span(q.Answer, St.Spoiler)));
            }
        if (l.Count == 0)
        {
            var pairs = u.Steps.SelectMany(s => s.T switch
            {
                "words" when s.Topic != null => Db.Words.Where(w => w.Topic == s.Topic).Take(8).Select(w => (w.Jp, w.Ru)),
                "speech" when s.Id >= 1 && s.Id <= Db.SpeechLessons.Length => Db.SpeechLessons[s.Id - 1].Items.Select(i => (i.Jp, i.Ru)),
                "dialog" when s.Id >= 1 && s.Id <= Db.Dialogs.Length => Db.Dialogs[s.Id - 1].Lines.Select(x => (x.Jp, x.Ru)),
                _ => Enumerable.Empty<(string, string)>(),
            }).Concat(u.Examples.Select(e => (e.Jp, e.Ru))).Distinct().OrderBy(_ => rnd.Next()).Take(3).ToList();
            foreach (var (jp, ru) in pairs)
                l.Add(Line.Of(P("❓ Как перевести "), B(jp), P("? → "), new Span(Answer(ru), St.Spoiler)));
        }
        if (l.Count == 0) return null;
        l.Add(Line.Empty);
        l.Add(Line.Of(I("Нажми на скрытый текст, чтобы увидеть ответ 👆")));
        return new("🧠", "Проверь себя", l);
    }

    /// <summary>Ответ без учебной пометки в скобках и точки: «Синий (только хирагана).» → «Синий».</summary>
    public static string Answer(string ru)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(ru.Trim(), @"\s*\([^()]*\)\s*\.?$", "").TrimEnd('.', ' ');
        return t.Length > 0 ? t : ru.Trim();
    }

    // ─────────── Деление на сообщения ───────────

    /// <summary>Сообщения поста: каждое — заголовок, разделы и (в последнем) подвал; каждое не длиннее предела Telegram.</summary>
    public static List<List<Line>> Split(Post p, string title)
    {
        var head = new List<Line> { Line.Of(P("⛩ " + p.Unit)), Line.Of(B(title)) };
        var chunks = new List<List<Line>>();
        foreach (var s in p.Sections)
        {
            var lines = new List<Line> { Line.Of(P(s.Emoji + " "), B(s.Title)) };
            lines.AddRange(s.Lines);
            // раздел длиннее одного сообщения режем по пустым строкам (абзацам)
            var cur = new List<Line>();
            foreach (var ln in lines)
            {
                if (Len(cur) + ln.Length + 1 > Budget - 200 && cur.Count > 1) { chunks.Add(cur); cur = new List<Line> { Line.Of(P(s.Emoji + " "), B(s.Title + " (продолжение)")) }; }
                cur.Add(ln);
            }
            chunks.Add(cur);
        }

        var posts = new List<List<Line>>();
        var post = new List<Line>(head);
        foreach (var c in chunks)
        {
            if (post.Count > 0 && Len(post) + 2 + Len(c) > Budget && post.Count > head.Count)
            {
                posts.Add(post);
                post = new List<Line> { Line.Of(P("⛩ " + p.Unit + " · продолжение")), Line.Of(B(title)) };
            }
            post.Add(Line.Empty);
            post.AddRange(c);
        }
        if (p.Footer.Count > 0)
        {
            if (Len(post) + 2 + Len(p.Footer) > Budget) { posts.Add(post); post = new List<Line> { Line.Of(P("⛩ " + p.Unit)), Line.Of(B(title)) }; }
            post.Add(Line.Empty);
            post.AddRange(p.Footer);
        }
        posts.Add(post);
        if (posts.Count > 1)
            for (int i = 0; i < posts.Count; i++)
                posts[i][0] = Line.Of(P($"⛩ {p.Unit} · часть {i + 1} из {posts.Count}"));
        return posts;
    }

    static int Len(List<Line> ls) => ls.Sum(l => l.Length + 1);

    /// <summary>Готовые тексты сообщений юнита в выбранном формате.</summary>
    public static List<string> Render(CourseUnit u, TgPostOptions o) =>
        Split(Build(u, o), u.Title).Select(m => Render(m, o.Format)).ToList();

    // ─────────── Форматы ───────────

    public static string Render(List<Line> lines, string format)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            foreach (var s in lines[i].Spans) sb.Append(format switch { "html" => Html(s), "text" => Text(s), _ => Markdown(s) });
        }
        // пустых строк подряд не бывает больше одной
        var t = sb.ToString();
        while (t.Contains("\n\n\n")) t = t.Replace("\n\n\n", "\n\n");
        return t.Trim('\n');
    }

    /// <summary>Разметка, которую Telegram (компьютер и телефон) сам превращает в оформление при отправке.</summary>
    static string Markdown(Span s) => s.Style switch
    {
        St.Bold => $"**{s.Text}**",
        St.Italic => $"__{s.Text}__",
        St.Spoiler => $"||{s.Text}||",
        St.Code => $"`{s.Text}`",
        _ => s.Text,
    };

    /// <summary>HTML для Bot API (parse_mode=HTML) и сервисов отложенного постинга.</summary>
    static string Html(Span s)
    {
        var t = s.Text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        return s.Style switch
        {
            St.Bold => $"<b>{t}</b>",
            St.Italic => $"<i>{t}</i>",
            St.Spoiler => $"<tg-spoiler>{t}</tg-spoiler>",
            St.Code => $"<code>{t}</code>",
            _ => t,
        };
    }

    static string Text(Span s) => s.Style == St.Spoiler ? $"[{s.Text}]" : s.Text;

    /// <summary>Длина сообщения так, как её считает Telegram: текст без разметки, в символах UTF-16.</summary>
    public static int VisibleLength(List<Line> lines) => Render(lines, "text").Length;
}
