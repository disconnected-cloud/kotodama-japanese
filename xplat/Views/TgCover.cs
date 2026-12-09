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
    public static List<string> Topics(CourseUnit u) => u.Steps
        .Select(s => Course.StepTitle(s) switch
        {
            var t when t.StartsWith("Диалог: ") => $"Диалог «{t[8..]}»",
            var t => t.Replace("Говорение: ", "").Replace("Грамматика: ", ""),
        })
        .Distinct().Take(4).ToList();

    public static Control Build(CourseUnit u)
    {
        var c = LevelColor(u.Level);
        var bg = new Border
        {
            Width = W, Height = H, ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse("#131118"), 0),
                    new GradientStop(Color.Parse("#17141D"), 0.55),
                    new GradientStop(Color.FromArgb(255, (byte)(0x17 + c.R / 6), (byte)(0x14 + c.G / 6), (byte)(0x1D + c.B / 6)), 1),
                },
            },
        };
        var layers = new Grid();
        // мягкое свечение цвета уровня в правом верхнем углу
        layers.Children.Add(new Ellipse
        {
            Width = 900, Height = 900, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -420, -300, 0),
            Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(0x55, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) } },
        });
        // крупный иероглиф юнита — водяной знак справа
        layers.Children.Add(new TextBlock
        {
            Text = Glyph(u), FontFamily = U.R<FontFamily>("JpSerif"), FontSize = 520, FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -40, 40, 0),
        });
        // полоса цвета уровня слева
        layers.Children.Add(new Border { Width = 10, Background = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Left });

        var ui = U.R<FontFamily>("UiFont");
        var text = new StackPanel { Margin = new Thickness(90, 80, 420, 0), VerticalAlignment = VerticalAlignment.Top };
        text.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B)), CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = $"{u.Level} · ЮНИТ {u.Num}", FontFamily = ui, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(c), LetterSpacing = 1.5 },
        });
        text.Children.Add(new TextBlock
        {
            Text = u.Title, FontFamily = ui, FontSize = u.Title.Length > 28 ? 58 : 70, FontWeight = FontWeight.Bold, Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap, LineHeight = u.Title.Length > 28 ? 68 : 80, Margin = new Thickness(0, 26, 0, 30), MaxLines = 3,
        });
        foreach (var t in Topics(u))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            row.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 2, 16, 0) });
            row.Children.Add(new TextBlock { Text = t, FontFamily = ui, FontSize = 28, Foreground = new SolidColorBrush(Color.Parse("#D4D2DC")), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 720 });
            text.Children.Add(row);
        }
        layers.Children.Add(text);

        // подпись внизу: знак и название приложения
        var brand = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(90, 0, 0, 56) };
        brand.Children.Add(new TextBlock { Text = "言霊", FontFamily = U.R<FontFamily>("JpSerif"), FontSize = 34, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
        brand.Children.Add(new TextBlock { Text = "Kotodama · японский с нуля", FontFamily = ui, FontSize = 24, Foreground = new SolidColorBrush(Color.Parse("#9C99A8")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) });
        layers.Children.Add(brand);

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
