using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Matsubakira.Services;

namespace Matsubakira.Views;

/// <summary>
/// Обложка поста юнита — картинка 1280×720 для канала: уровень и номер, название, темы шагов, крупный иероглиф юнита.
/// Цвета свои (не темы приложения): картинка живёт в Telegram, где у каждого своя тема.
/// </summary>
public static class TgCover
{
    public const int W = 1280, H = 720;

    /// <summary>Цвет уровня: N5 — сакура, N4 — янтарь, N3 — мята, N2 — индиго, N1 — фиолетовый.</summary>
    public static Color LevelColor(string level) => Color.Parse(level switch
    {
        "N4" => "#F5A524",
        "N3" => "#2EC4A6",
        "N2" => "#6C7CFF",
        "N1" => "#B06CFF",
        _ => "#F07AA0",
    });

    /// <summary>Иероглиф-символ юнита: первый кандзи названия, иначе из примеров, иначе — кана из шагов, иначе 語.</summary>
    public static string Glyph(CourseUnit u)
    {
        foreach (var src in new[] { u.Title }.Concat(u.Examples.Select(e => e.Jp)))
            foreach (var ch in src)
                if (Reading.IsKanji(ch)) return ch.ToString();
        foreach (var src in new[] { u.Title }.Concat(u.Examples.Select(e => e.Jp)))
            foreach (var ch in src)
                if (ch is >= 'ぁ' and <= 'ヿ') return ch.ToString();
        return "語";
    }

    /// <summary>Темы юнита для обложки: названия шагов без служебных приставок, без повторов, до четырёх.</summary>
    public static List<string> Topics(CourseUnit u)
    {
        // шаги «Слова» с техническими названиями наборов («N3 · Прилаг. 1») — одной строкой «Новые слова — 26»
        int words = TgWords.Of(u).Count;
        var list = u.Steps.Where(s => s.T != "words" || !(s.Topic ?? "").Contains('·'))
            .Select(s => Course.StepTitle(s) switch
            {
                var t when t.StartsWith("Диалог: ") => $"Диалог «{t[8..]}»",
                var t => t.Replace("Говорение: ", "").Replace("Грамматика: ", ""),
            })
            .Distinct().Take(4).ToList();
        if (words > 0 && u.Steps.Any(s => s.T == "words" && (s.Topic ?? "").Contains('·')))
            list.Insert(Math.Min(list.Count, 2), $"Новые слова — {words}");
        return list.Take(4).ToList();
    }

    /// <summary>Название без приставки уровня: «N3: кэйго» → «кэйго» (уровень и так на значке).</summary>
    public static string ShortTitle(CourseUnit u) =>
        System.Text.RegularExpressions.Regex.Replace(u.Title, @"^N[1-5]:\s*", "") is { Length: > 0 } t ? char.ToUpper(t[0]) + t[1..] : u.Title;

    /// <summary>Подпись к иероглифу юнита: чтение и значение из кандзи курса (или из слова, если знак — кана).</summary>
    public static (string Reading, string Romaji, string Meaning) GlyphInfo(string glyph)
    {
        if (Db.Kanji.FirstOrDefault(k => k.Char == glyph) is { } k)
        {
            var kun = k.Kun.Split('、', ',')[0].Trim();
            var reading = (kun.Length > 0 ? kun : k.On.Split('、', ',')[0].Trim()).Split('.')[0];
            return (reading, Kana.ToRomaji(reading), TgWords.Short(k.Ru));
        }
        return (glyph, Kana.ToRomaji(glyph), "");
    }

    /// <summary>Слова для строки внизу обложки: новые слова юнита, иначе короткие примеры теории.</summary>
    public static List<(string Jp, string Romaji)> Chips(CourseUnit u)
    {
        var w = TgWords.Of(u).Where(x => x.Jp.Length <= 5).Take(4).Select(x => (x.Jp, x.Romaji)).ToList();
        if (w.Count >= 2) return w;
        return u.Examples.Where(e => e.Jp.Length <= 8).Take(3).Select(e => (e.Jp.TrimEnd('。'), e.Romaji.TrimEnd('.'))).ToList();
    }

    public static Control Build(CourseUnit u)
    {
        var c = LevelColor(u.Level);
        SolidColorBrush A(byte a) => new(Color.FromArgb(a, c.R, c.G, c.B));
        IBrush muted = new SolidColorBrush(Color.Parse("#9C99A8"));
        var ui = U.R<FontFamily>("UiFont");
        var serif = U.R<FontFamily>("JpSerif");
        var jp = U.R<FontFamily>("JpFont");

        var bg = new Border
        {
            Width = W, Height = H, ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse("#121016"), 0),
                    new GradientStop(Color.Parse("#17141D"), 0.6),
                    new GradientStop(Color.FromArgb(255, (byte)(0x17 + c.R / 5), (byte)(0x14 + c.G / 5), (byte)(0x1D + c.B / 5)), 1),
                },
            },
        };
        var layers = new Grid();

        // узор сэйгайха (волны из полукругов) — едва заметный, тает к левому краю
        var waves = new Canvas { Width = W, Height = H, IsHitTestVisible = false };
        for (int row = 0; row < 18; row++)
            for (int col = 0; col < 10; col++)
                for (int ring = 0; ring < 3; ring++)
                {
                    double r = 46 - ring * 14, x = 470 + col * 92 + (row % 2) * 46, y = row * 46;
                    var e = new Ellipse { Width = r * 2, Height = r * 2, Stroke = A(0x18), StrokeThickness = 2 };
                    Canvas.SetLeft(e, x - r); Canvas.SetTop(e, y - r);
                    waves.Children.Add(e);
                }
        waves.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.35, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.9, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 1) },
        };
        layers.Children.Add(waves);
        layers.Children.Add(new Ellipse
        {
            Width = 900, Height = 900, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -440, -320, 0),
            Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(0x50, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) } },
        });
        layers.Children.Add(new Border { Width = 10, Background = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Left });

        // карточка иероглифа справа: знак, чтение, латиница, значение
        var glyph = Glyph(u);
        var (reading, romaji, meaning) = GlyphInfo(glyph);
        var cs = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        cs.Children.Add(new TextBlock { Text = glyph, FontFamily = serif, FontSize = 190, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        if (reading != glyph)
            cs.Children.Add(new TextBlock { Text = reading, FontFamily = jp, FontSize = 30, Foreground = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
        cs.Children.Add(new TextBlock
        {
            Text = romaji + (meaning.Length > 0 ? " · " + meaning : ""), FontFamily = ui, FontSize = 22, FontStyle = FontStyle.Italic,
            Foreground = new SolidColorBrush(Color.Parse("#B9B6C4")), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
            MaxWidth = 290, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        layers.Children.Add(new Border
        {
            Width = 330, Height = 390, CornerRadius = new CornerRadius(36), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 70, 80, 0), Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1B, 0x18, 0x21)),
            BorderBrush = A(0x70), BorderThickness = new Thickness(2), BoxShadow = BoxShadows.Parse("0 24 60 0 #70000000"),
            Child = cs,
        });

        // текст слева: уровень и номер, название, темы
        var text = new StackPanel { Margin = new Thickness(90, 70, 470, 0), VerticalAlignment = VerticalAlignment.Top };
        var badge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        badge.Children.Add(new Border
        {
            Background = new SolidColorBrush(c), CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 6),
            Child = new TextBlock { Text = u.Level, FontFamily = ui, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#141217")) },
        });
        badge.Children.Add(new TextBlock { Text = $"ЮНИТ {u.Num}", FontFamily = ui, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(c), LetterSpacing = 2, VerticalAlignment = VerticalAlignment.Center });
        text.Children.Add(badge);
        var title = ShortTitle(u);
        bool longTitle = title.Length > 26;
        text.Children.Add(new TextBlock
        {
            Text = title, FontFamily = ui, FontSize = longTitle ? 52 : 62, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap, LineHeight = longTitle ? 66 : 76, Margin = new Thickness(0, 20, 0, 22), MaxLines = 3,
        });
        foreach (var t in Topics(u).Take(3))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            row.Children.Add(new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 14, 0) });
            row.Children.Add(new TextBlock { Text = t, FontFamily = ui, FontSize = 26, Foreground = new SolidColorBrush(Color.Parse("#D4D2DC")), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 680 });
            text.Children.Add(row);
        }
        layers.Children.Add(text);

        // низ: слова юнита плашками, затем знак приложения и место юнита на пути
        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(90, 0, 80, 42) };
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 0, 24) };
        foreach (var (wjp, wr) in Chips(u))
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            chip.Children.Add(new TextBlock { Text = wjp, FontFamily = jp, FontSize = 26, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
            chip.Children.Add(new TextBlock { Text = wr, FontFamily = ui, FontSize = 20, FontStyle = FontStyle.Italic, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
            chips.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 8), Child = chip,
            });
        }
        bottom.Children.Add(chips);
        int idx = Array.IndexOf(Db.Course, u) + 1;
        var foot = U.Cols("auto", "*", "auto");
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new TextBlock { Text = "言霊", FontFamily = serif, FontSize = 32, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
        brand.Children.Add(new TextBlock { Text = "Kotodama · японский с нуля", FontFamily = ui, FontSize = 22, Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) });
        foot.Children.Add(brand);
        var track = new Grid { Height = 6, Margin = new Thickness(36, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)) });
        double share = Db.Course.Length == 0 ? 0 : (double)idx / Db.Course.Length;
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(6, share * 560) });
        foot.Children.Add(track.Col(1));
        foot.Children.Add(new TextBlock { Text = $"{idx} / {Db.Course.Length}", FontFamily = ui, FontSize = 22, Foreground = muted, VerticalAlignment = VerticalAlignment.Center }.Col(2));
        bottom.Children.Add(foot);
        layers.Children.Add(bottom);

        bg.Child = layers;
        return bg;
    }

    /// <summary>Обложка в PNG (вне окна: измеряем и раскладываем сами, рисуем в растр 1280×720).</summary>
    public static byte[] Png(CourseUnit u)
    {
        var c = Build(u);
        c.Measure(new Size(W, H));
        c.Arrange(new Rect(0, 0, W, H));
        c.UpdateLayout();
        using var rtb = new RenderTargetBitmap(new PixelSize(W, H), new Vector(96, 96));
        rtb.Render(c);
        using var ms = new MemoryStream();
        rtb.Save(ms);
        return ms.ToArray();
    }
}
