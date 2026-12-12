using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RadioButton = Matsubakira.Compat.RadioButton;
using Matsubakira.Controls;
using Matsubakira.Services;

namespace Matsubakira.Views;

/// <summary>
/// Пост юнита для Telegram-канала: слева — что включить и как подписать, справа — сообщения так, как они будут
/// выглядеть в канале, у каждого кнопка «Скопировать». Стрелками — к соседним юнитам, чтобы публиковать подряд.
/// </summary>
public sealed class TgPostPage : UserControl, IPage
{
    CourseUnit _u;
    StackPanel _preview = new();
    DispatcherTimer? _debounce;
    static TgPostOptions O => ProgressStore.P.TgPost;

    public string Title => "Пост для Telegram";
    public TgPostPage(CourseUnit u) => _u = u;

    public void OnShown()
    {
        // страница перестраивается целиком (настройка бота, соседний юнит, возврат назад): предпросмотр — новый,
        // старый ещё сидит в прошлом дереве, и Avalonia не даёт вставить его второй раз (падало в 4.3)
        _debounce?.Stop();
        _preview = new StackPanel();
        var u = _u;
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        nav.Children.Add(U.Btn("Рубрики", () => Shell.Open(new TgRubricsPage()), "Outline").Tip("Слово дня, кандзи дня и викторина-опрос — короткие посты между юнитами"));
        var prev = Course.Prev(u); var next = Course.Next(u);
        nav.Children.Add(U.Btn("", () => Go(prev), "", "").Also(b => { b.IsEnabled = prev != null; b.Tip(prev == null ? null : $"Юнит {prev.Num}: {prev.Title}"); Avalonia.Automation.AutomationProperties.SetName(b, "Предыдущий юнит"); }));
        nav.Children.Add(U.Btn("", () => Go(next), "", "").Also(b => { b.IsEnabled = next != null; b.Tip(next == null ? null : $"Юнит {next.Num}: {next.Title}"); Avalonia.Automation.AutomationProperties.SetName(b, "Следующий юнит"); }));

        var root = new StackPanel();
        root.Children.Add(U.Header("送", "Пост для Telegram", $"Юнит {u.Num} · {u.Level} — {u.Title}", nav));

        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions(Shell.Compact ? "*" : "340,*") };
        var settings = Settings();
        var right = new StackPanel();
        // сверху то, что публикуется: обложка, таблица слов, текст; карта «что уже в канале» — внизу
        right.Children.Add(BotCard());
        right.Children.Add(CoverCard());
        if (TgWords.Of(u).Count > 0) right.Children.Add(WordsCard());
        right.Children.Add(_preview);
        right.Children.Add(PublishedRow().M(0, 18, 0, 0));
        if (Shell.Compact)
        {
            cols.RowDefinitions = new RowDefinitions("auto,auto");
            cols.Children.Add(right);
            cols.Children.Add(settings.M(0, 16, 0, 0).RowAt(1));
        }
        else
        {
            cols.Children.Add(settings);
            cols.Children.Add(right.M(24, 0, 0, 0).Col(1));
        }
        root.Children.Add(cols);
        Refresh();
        Content = U.Page(root);
    }

    void Go(CourseUnit? u)
    {
        if (u == null) return;
        _u = u;
        OnShown();
    }

    // ─────────── Публикация через бота ───────────

    bool _botSetup;

    Control BotCard()
    {
        var sp = new StackPanel();
        if (TgBot.Configured && !_botSetup)
        {
            var c = TgBot.Current!;
            var g = U.Cols("auto", "*", "auto");
            g.Children.Add(Art.Icon("telegram", 40).CenterV());
            g.Children.Add(U.Stack(U.T("Публикация в канал", "H3", 15),
                U.T($"Канал {c.Chat}{(c.Silent ? " · без звука" : "")} · через бота", "Muted", 12.5).Also(t => t.TextWrapping = TextWrapping.Wrap)).CenterV().M(14, 0, 10, 0).Col(1));
            var send = U.Btn("Опубликовать", Publish, "Primary", "");
            var gear = U.Btn("", () => { _botSetup = true; OnShown(); }, "", "").Tip("Настройки бота").Also(b => Avalonia.Automation.AutomationProperties.SetName(b, "Настройки бота"));
            g.Children.Add(U.Row(6, send, gear).CenterV().Col(2));
            sp.Children.Add(g);
            sp.Children.Add(AutoRow(c));
            return U.Card(sp, new Thickness(16, 14, 16, 14)).M(0, 0, 0, 14);
        }

        if (!_botSetup)
        {
            // не настроен — одна строка-приглашение, без лишнего шума
            var g = U.Cols("*", "auto");
            g.Children.Add(U.Stack(U.T("Публиковать сразу в канал", "H3", 14.5),
                U.T("Одной кнопкой, через своего бота — без копирования. Настройка — минута.", "Muted", 12.5).Also(t => t.TextWrapping = TextWrapping.Wrap)).CenterV());
            g.Children.Add(U.Btn("Настроить", () => { _botSetup = true; OnShown(); }, "", "").CenterV().M(10, 0, 0, 0).Col(1));
            return U.Card(g, new Thickness(18, 12, 14, 12)).M(0, 0, 0, 14);
        }

        // настройка: три шага, поля и проверка
        sp.Children.Add(U.T("Бот для канала", "H3", 15.5).M(0, 0, 0, 8));
        string[] steps =
        {
            "1. В Telegram открой @BotFather → /newbot → придумай имя. Он пришлёт токен вида 123456789:AA…",
            "2. В канале: Управление каналом → Администраторы → Добавить → найди своего бота, разреши «Публикация сообщений».",
            "3. Вставь токен и адрес канала ниже и нажми «Проверить».",
        };
        foreach (var s in steps) sp.Children.Add(U.T(s, "Body", 13).Also(t => t.TextWrapping = TextWrapping.Wrap).M(0, 0, 0, 6));
        var cur = TgBot.Current;
        var token = new TextBox { Text = cur?.Token ?? "", Watermark = "Токен бота", PasswordChar = '•', FontSize = 14, MinHeight = 38, Margin = new Thickness(0, 8, 0, 0) };
        var chat = new TextBox { Text = cur?.Chat ?? "", Watermark = "@канал или ссылка t.me/…", FontSize = 14, MinHeight = 38, Margin = new Thickness(0, 8, 0, 0) };
        bool silent = cur?.Silent ?? false;
        sp.Children.Add(token);
        sp.Children.Add(chat);
        sp.Children.Add(U.Switch("Публиковать без звука", silent, v => silent = v, "Подписчики не получат звуковое уведомление").M(0, 6, 0, 0));
        var status = U.T("Токен хранится только на этом компьютере, зашифрованным; в экспорт и синхронизацию не попадает.", "Muted", 12)
            .Also(t => t.TextWrapping = TextWrapping.Wrap).M(0, 6, 0, 0);
        sp.Children.Add(status);

        var check = U.Btn("Проверить и сохранить", () => { }, "Primary", "");
        check.Click += async (_, _) =>
        {
            var tok = token.Text?.Trim() ?? "";
            if (!TgBot.ValidToken(tok)) { status.Text = "Токен не похож на токен бота: цифры, двоеточие и длинная строка — скопируй целиком у @BotFather."; return; }
            if (TgBot.NormalizeChat(chat.Text ?? "") is not { } ch) { status.Text = "Адрес канала: @имя (латиница, от 5 знаков) или ссылка t.me/имя."; return; }
            var cfg = new TgBot.Config(tok, ch, silent, cur?.AutoTime ?? "", cur?.AutoLast ?? "");
            check.IsEnabled = false; status.Text = "Проверяю…";
            try
            {
                var r = await TgBot.CheckAsync(cfg);
                if (r.Ok) { TgBot.Save(cfg); _botSetup = false; Shell.Toast("Бот настроен: " + r.Message, "送"); OnShown(); }
                else status.Text = r.Message;
            }
            catch (InvalidOperationException e) { status.Text = "Нельзя: " + e.Message; }
            finally { check.IsEnabled = true; }
        };
        var row = U.Row(8, check, U.Btn("Отмена", () => { _botSetup = false; OnShown(); }, "Ghost"));
        if (TgBot.Configured)
            ((Panel)row).Children.Add(U.Btn("Забыть бота", () => { TgBot.Forget(); _botSetup = false; OnShown(); }, "Ghost").M(8, 0, 0, 0));
        sp.Children.Add(row.M(0, 12, 0, 0));
        return U.Card(sp, new Thickness(20, 16, 20, 16)).M(0, 0, 0, 14);
    }

    /// <summary>Автопубликация: каждый день в выбранное время — следующий неопубликованный юнит.</summary>
    Control AutoRow(TgBot.Config c)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        bool on = c.AutoTime.Length > 0;
        var next = TgAuto.NextUnit;
        var sub = next == null ? "Все юниты уже в канале"
            : on ? $"Каждый день в {c.AutoTime}, пока Kotodama открыта или в трее. Следующий — юнит {next.Num}: {next.Title}"
            : $"Следующий неопубликованный — юнит {next.Num}: {next.Title}";
        sp.Children.Add(U.Switch("Публиковать по юниту в день", on, v =>
        {
            var cur = TgBot.Current!;
            // включили после сегодняшнего времени — первый пост завтра, а не сразу
            var at = v ? (cur.AutoTime.Length > 0 ? cur.AutoTime : "10:00") : "";
            bool late = v && TimeSpan.TryParse(at, out var t) && DateTime.Now.TimeOfDay >= t;
            TgBot.Save(cur with { AutoTime = at, AutoLast = late ? DateTime.Now.ToString("yyyy-MM-dd") : cur.AutoLast });
            Shell.Toast(v ? $"Автопубликация включена: каждый день в {at}{(late ? ", начиная с завтра" : "")}" : "Автопубликация выключена", "送");
            OnShown();
        }, sub));
        if (on)
        {
            var times = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var t in new[] { "08:00", "10:00", "12:00", "15:00", "18:00", "20:00" })
            {
                var rb = new RadioButton { Classes = { "ChipRadio" }, Content = t, GroupName = "tgauto", IsChecked = c.AutoTime == t, Margin = new Thickness(0, 0, 6, 6) };
                rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && TgBot.Current is { } cur && cur.AutoTime != t) { TgBot.Save(cur with { AutoTime = t }); OnShown(); } };
                times.Children.Add(rb);
            }
            sp.Children.Add(times);
        }
        return sp;
    }

    async void Publish()
    {
        if (TgBot.Current is not { } c) return;
        List<string> parts;
        try { parts = TgPost.Split(TgPost.Build(_u, O), _u.Title).Select(m => TgPost.Render(m, "html")).ToList(); }
        catch (Exception e) { CrashReport.Warn("Пост для Telegram", e); Shell.Toast("Не удалось собрать пост", "!"); return; }
        var again = ProgressStore.P.TgPublished.Contains(_u.Id) ? " Этот юнит уже отмечен опубликованным." : "";
        var what = parts.Count > 1 ? $"{parts.Count} сообщения" : "пост";
        if (!await Shell.Confirm($"Опубликовать {what} юнита {_u.Num} «{_u.Title}» в {c.Chat}?{again}", "Опубликовать")) return;
        Shell.Toast("Публикую…", "送");
        try
        {
            byte[]? cover = null;
            if (O.Cover) try { cover = TgCover.Png(_u); } catch (Exception e) { CrashReport.Warn("Обложка поста", e); }
            List<byte[]>? table = null;
            if (O.WordsTable) try { table = TgWords.Pngs(_u); } catch (Exception e) { CrashReport.Warn("Таблица слов", e); }
            var r = await TgBot.SendAsync(c, parts, default, cover, table);
            if (!r.Ok) { Shell.Toast("Не опубликовано: " + r.Message, "!"); return; }
            ProgressStore.P.TgPublished.Add(_u.Id);
            ProgressStore.Notify();
            Shell.Toast(Course.Next(_u) is { } n ? $"{r.Message} в {c.Chat}! Следующий — юнит {n.Num}" : $"{r.Message} в {c.Chat}!", "送");
            OnShown();
        }
        catch (InvalidOperationException e) { Shell.Toast("Нельзя: " + e.Message, "!"); }
        catch (Exception e) { CrashReport.Warn("Публикация в Telegram", e); Shell.Toast("Не опубликовано: " + e.Message, "!"); }
    }

    // ─────────── Обложка ───────────

    Control CoverCard()
    {
        var sp = new StackPanel();
        var head = U.Cols("*", "auto");
        head.Children.Add(U.Stack(U.T("Обложка", "H3", 14.5), U.T("Картинка 1280×720 для поста — цвет уровня, название и темы юнита", "Muted", 12.5).Also(t => t.TextWrapping = TextWrapping.Wrap)).CenterV());
        head.Children.Add(U.Btn("Сохранить PNG", SaveCover, "", "").CenterV().M(10, 0, 0, 0).Col(1));
        sp.Children.Add(head);
        try
        {
            using var ms = new System.IO.MemoryStream(TgCover.Png(_u));
            var img = new Image { Source = new Avalonia.Media.Imaging.Bitmap(ms), Stretch = Stretch.Uniform, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
            sp.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = img, Margin = new Thickness(0, 12, 0, 4), HorizontalAlignment = HorizontalAlignment.Left });
        }
        catch (Exception e) { CrashReport.Warn("Обложка поста", e); }
        if (TgBot.Configured)
            sp.Children.Add(U.Switch("Публиковать с обложкой", O.Cover, v => { O.Cover = v; ProgressStore.Notify(); }, "Бот отправит картинку перед текстом поста"));
        return U.Card(sp, new Thickness(18, 14, 18, 12)).M(0, 0, 0, 14);
    }

    // ─────────── Таблица новых слов ───────────

    /// <summary>Новые слова юнита картинкой: кандзи, кана, латиница, перевод — скопировать, сохранить или сразу в канал.</summary>
    Control WordsCard()
    {
        var pages = TgWords.Pages(_u);
        int n = pages.Sum(p => p.Count);
        var sp = new StackPanel();
        var head = U.Cols("*", "auto");
        head.Children.Add(U.Stack(U.T("Таблица новых слов", "H3", 14.5),
            U.T($"{n} {MainView.Plural(n, "слово", "слова", "слов")} юнита: кандзи, кана, латиница, перевод{(pages.Count > 1 ? $" — {pages.Count} {MainView.Plural(pages.Count, "картинка", "картинки", "картинок")}, до {TgWords.PerImage} строк на каждой" : "")}", "Muted", 12.5)
                .Also(t => t.TextWrapping = TextWrapping.Wrap)).CenterV());
        var btns = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (!OperatingSystem.IsAndroid())
            btns.Children.Add(U.Btn("Скопировать картинку", CopyTable, "", "").Tip("Вставь в Telegram (Ctrl+V) — отправится фото").M(0, 0, 6, 6));
        btns.Children.Add(U.Btn("Сохранить PNG", SaveTable, "", "").M(0, 0, 6, 6));
        if (TgBot.Configured)
            btns.Children.Add(U.Btn("В канал", SendTable, "Primary", "").Tip("Опубликовать только таблицу, без текста поста").M(0, 0, 0, 6));
        head.Children.Add(btns.CenterV().M(10, 0, 0, 0).Col(1));
        sp.Children.Add(head);
        try
        {
            var imgs = new WrapPanel { Margin = new Thickness(0, 12, 0, 4) };
            foreach (var png in TgWords.Pngs(_u))
            {
                using var ms = new System.IO.MemoryStream(png);
                var img = new Image { Source = new Avalonia.Media.Imaging.Bitmap(ms), Stretch = Stretch.Uniform, MaxWidth = pages.Count > 1 ? 300 : 620 };
                imgs.Children.Add(new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = img, Margin = new Thickness(0, 0, 10, 10), VerticalAlignment = VerticalAlignment.Top });
            }
            sp.Children.Add(imgs);
        }
        catch (Exception e) { CrashReport.Warn("Таблица слов", e); }
        if (TgBot.Configured)
            sp.Children.Add(U.Switch("Публиковать с таблицей слов", O.WordsTable, v => { O.WordsTable = v; ProgressStore.Notify(); }, "Бот приложит картинки к посту — вместе с обложкой, одним альбомом"));
        return U.Card(sp, new Thickness(18, 14, 18, 12)).M(0, 0, 0, 14);
    }

    /// <summary>Картинки таблицы во временную папку и в буфер обмена как файлы — Telegram на компьютере вставит их фото.</summary>
    async void CopyTable()
    {
        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard is not { } clip) { Shell.Toast("Буфер обмена недоступен", "!"); return; }
            var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Kotodama");
            System.IO.Directory.CreateDirectory(dir);
            var files = new List<Avalonia.Platform.Storage.IStorageItem>();
            var pngs = TgWords.Pngs(_u);
            for (int i = 0; i < pngs.Count; i++)
            {
                var path = System.IO.Path.Combine(dir, $"Юнит {_u.Num:00} — слова{(pngs.Count > 1 ? $" {i + 1}" : "")}.png");
                await System.IO.File.WriteAllBytesAsync(path, pngs[i]);
                if (await top.StorageProvider.TryGetFileFromPathAsync(new Uri(path)) is { } f) files.Add(f);
            }
            var data = new Avalonia.Input.DataObject();
            data.Set(Avalonia.Input.DataFormats.Files, files);
            await clip.SetDataObjectAsync(data);
            Shell.Toast(pngs.Count > 1 ? $"Картинок скопировано: {pngs.Count} — вставь в Telegram" : "Таблица скопирована — вставь в Telegram", "送");
        }
        catch (Exception e) { CrashReport.Warn("Копирование таблицы", e); Shell.Toast("Не удалось скопировать: " + e.Message, "!"); }
    }

    async void SaveTable()
    {
        var sp = TopLevel.GetTopLevel(Shell.Main)?.StorageProvider;
        if (sp == null) return;
        var pngs = TgWords.Pngs(_u);
        var file = await sp.SaveFilePickerAsync(new()
        {
            SuggestedFileName = $"{_u.Num:00} {TgPostExport.Safe(_u.Title)} — слова.png", DefaultExtension = "png",
            FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Картинка PNG") { Patterns = new[] { "*.png" } } },
        });
        if (file == null) return;
        try
        {
            // несколько картинок — рядом с выбранной, с номером: «… — слова 2.png»
            for (int i = 0; i < pngs.Count; i++)
            {
                if (i == 0) { await using var dst = await file.OpenWriteAsync(); await dst.WriteAsync(pngs[0]); continue; }
                if (Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(file) is { } p0)
                    await System.IO.File.WriteAllBytesAsync(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p0)!, System.IO.Path.GetFileNameWithoutExtension(p0) + $" {i + 1}.png"), pngs[i]);
            }
            Shell.Toast(pngs.Count > 1 ? $"Сохранено картинок: {pngs.Count}" : "Таблица сохранена", "送");
        }
        catch (Exception e) { CrashReport.Warn("Сохранение таблицы", e); Shell.Toast("Не удалось сохранить: " + e.Message, "!"); }
    }

    async void SendTable()
    {
        if (TgBot.Current is not { } c) return;
        if (!await Shell.Confirm($"Опубликовать таблицу слов юнита {_u.Num} в {c.Chat}?", "Опубликовать")) return;
        Shell.Toast("Публикую…", "送");
        try
        {
            var r = await TgBot.SendPhotosAsync(c, TgWords.Pngs(_u));
            Shell.Toast(r.Ok ? $"Таблица опубликована в {c.Chat}" : "Не опубликовано: " + r.Message, r.Ok ? "送" : "!");
        }
        catch (InvalidOperationException e) { Shell.Toast("Нельзя: " + e.Message, "!"); }
        catch (Exception e) { CrashReport.Warn("Публикация таблицы", e); Shell.Toast("Не опубликовано: " + e.Message, "!"); }
    }

    async void SaveCover()
    {
        var sp = TopLevel.GetTopLevel(Shell.Main)?.StorageProvider;
        if (sp == null) return;
        var file = await sp.SaveFilePickerAsync(new()
        {
            SuggestedFileName = $"{_u.Num:00} {TgPostExport.Safe(_u.Title)}.png", DefaultExtension = "png",
            FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Картинка PNG") { Patterns = new[] { "*.png" } } },
        });
        if (file == null) return;
        try
        {
            var png = TgCover.Png(_u);
            await using var dst = await file.OpenWriteAsync();
            await dst.WriteAsync(png);
            Shell.Toast("Обложка сохранена", "送");
        }
        catch (Exception e) { CrashReport.Warn("Сохранение обложки", e); Shell.Toast("Не удалось сохранить: " + e.Message, "!"); }
    }

    // ─────────── Отметка «опубликовано» ───────────

    Control PublishedRow()
    {
        bool on = ProgressStore.P.TgPublished.Contains(_u.Id);
        int done = ProgressStore.P.TgPublished.Count, total = Db.Course.Length;
        var sw = U.Switch("Опубликовано в канале", on, v =>
        {
            if (v) ProgressStore.P.TgPublished.Add(_u.Id); else ProgressStore.P.TgPublished.Remove(_u.Id);
            ProgressStore.Notify();
            if (v && Course.Next(_u) is { } n && !ProgressStore.P.TgPublished.Contains(n.Id))
                Shell.Toast($"Отмечено! Следующий — юнит {n.Num}: стрелка «→» вверху", "送");
            OnShown(); // обновить карту публикаций
        }, $"Отмечено {done} из {total} юнитов · отметка видна на «Пути»");
        return U.Card(U.Stack(sw, PublishMap()), new Thickness(18, 8, 18, 12)).M(0, 0, 0, 14);
    }

    /// <summary>Карта публикаций: квадрат на каждый юнит — опубликованные закрашены, этот обведён, нажатие — к посту юнита.</summary>
    Control PublishMap()
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var pub = ProgressStore.P.TgPublished;
        IBrush accent = U.B("Accent"), soft = U.B("Surface3"), onAccent = U.B("OnAccent"), muted = U.B("Muted");
        foreach (var cu in Db.Course)
        {
            var unit = cu;
            bool done = pub.Contains(cu.Id), me = cu == _u;
            var cell = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 5, 5),
                Background = done ? accent : soft, BorderBrush = me ? U.B("Text") : null, BorderThickness = new Thickness(me ? 2 : 0),
                Child = new TextBlock { Text = cu.Num.ToString(), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = done ? onAccent : muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            }.Tip($"Юнит {cu.Num} · {cu.Level}: {cu.Title}{(done ? " — в канале" : "")}");
            if (!me) cell.OnClick(() => Go(unit), $"Пост юнита {cu.Num}");
            wrap.Children.Add(cell);
        }
        return wrap;
    }

    // ─────────── Настройки поста ───────────

    Control Settings()
    {
        var sp = new StackPanel();
        sp.Children.Add(U.T("ФОРМАТ", "Overline").M(0, 0, 0, 8));
        var fmt = new WrapPanel();
        var help = U.T(FormatHelp(O.Format), "Muted", 12).Also(t => t.TextWrapping = TextWrapping.Wrap).M(0, 2, 0, 0);
        foreach (var (key, name) in new[] { ("tg", "Telegram"), ("html", "HTML"), ("text", "Текст") })
        {
            var rb = new RadioButton { Classes = { "ChipRadio" }, Content = name, GroupName = "tgfmt", IsChecked = O.Format == key, Margin = new Thickness(0, 0, 6, 6) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) { O.Format = key; help.Text = FormatHelp(key); Changed(); } };
            fmt.Children.Add(rb);
        }
        sp.Children.Add(fmt);
        sp.Children.Add(help);

        sp.Children.Add(U.T("РАЗДЕЛЫ", "Overline").M(0, 18, 0, 2));
        // в списке только разделы, которые в этом юните есть: пустые переключатели только путают
        var kinds = _u.Steps.Select(s => s.T).ToHashSet();
        void Sw(string text, bool on, Action<bool> set, bool show = true) { if (show) sp.Children.Add(U.Switch(text, on, v => { set(v); Changed(); })); }
        Sw("Теория", O.Theory, v => O.Theory = v, _u.Theory.Length > 0);
        Sw("Примеры", O.Examples, v => O.Examples = v, _u.Examples.Length > 0);
        Sw("Знаки каны", O.Kana, v => O.Kana = v, kinds.Contains("kana"));
        Sw("Грамматика", O.Grammar, v => O.Grammar = v, kinds.Contains("grammar"));
        Sw("Слова темы", O.Words, v => O.Words = v, kinds.Contains("words"));
        Sw("Кандзи", O.Kanji, v => O.Kanji = v, kinds.Contains("kanji"));
        Sw("Фразы для говорения", O.Phrases, v => O.Phrases = v, kinds.Contains("speech"));
        Sw("Диалог", O.Dialog, v => O.Dialog = v, kinds.Contains("dialog"));
        Sw("«Проверь себя» со спойлером", O.Quiz, v => O.Quiz = v);
        Sw("Латиница под японским", O.Romaji, v => O.Romaji = v);
        Sw("Хэштеги", O.Tags, v => O.Tags = v);

        sp.Children.Add(U.T("СЛОВ, ФРАЗ И РЕПЛИК В РАЗДЕЛЕ", "Overline").M(0, 18, 0, 8));
        var cnt = new WrapPanel();
        foreach (var n in new[] { 5, 8, 12, 20 })
        {
            var rb = new RadioButton { Classes = { "ChipRadio" }, Content = n.ToString(), GroupName = "tgmax", IsChecked = O.MaxItems == n, Margin = new Thickness(0, 0, 6, 6) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) { O.MaxItems = n; Changed(); } };
            cnt.Children.Add(rb);
        }
        sp.Children.Add(cnt);

        sp.Children.Add(U.T("ХЭШТЕГИ", "Overline").M(0, 14, 0, 6));
        sp.Children.Add(Box(O.ExtraTags, "#японский #kotodama", v => O.ExtraTags = v));
        sp.Children.Add(U.T("Уровень и номер юнита (#N5 #юнит1) добавляются сами", "Muted", 12).Also(t => t.TextWrapping = TextWrapping.Wrap).M(0, 4, 0, 0));
        sp.Children.Add(U.T("ПОДПИСЬ КАНАЛА", "Overline").M(0, 14, 0, 6));
        sp.Children.Add(Box(O.Signature, "@my_channel · Японский каждый день", v => O.Signature = v));

        // Android отдаёт папку как content://, а не путь — экспорт папкой только на компьютере
        if (!OperatingSystem.IsAndroid())
        {
            sp.Children.Add(U.T("ВСЕ ЮНИТЫ СРАЗУ", "Overline").M(0, 18, 0, 6));
            sp.Children.Add(U.T($"Посты всех {Db.Course.Length} юнитов — текст и обложка на каждый юнит, в выбранном формате. Удобно готовить публикации заранее.", "Muted", 12).Also(t => t.TextWrapping = TextWrapping.Wrap).M(0, 0, 0, 8));
            sp.Children.Add(U.Btn("Сохранить в папку", ExportAll, "", "").Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        }
        return U.Card(sp, new Thickness(20, 18, 20, 18)).Also(c => c.VerticalAlignment = VerticalAlignment.Top);
    }

    TextBox Box(string text, string watermark, Action<string> set)
    {
        var tb = new TextBox { Text = text, Watermark = watermark, FontSize = 14, MinHeight = 38 };
        tb.TextChanged += (_, _) => { set(tb.Text ?? ""); Changed(); };
        return tb;
    }

    static string FormatHelp(string f) => f switch
    {
        "html" => "Для ботов (parse_mode=HTML) и сервисов отложенного постинга: <b>, <i>, <tg-spoiler>.",
        "text" => "Без разметки — для любого места, где оформление не нужно. Ответы — в [скобках].",
        _ => "Вставь в поле сообщения Telegram и отправь: **жирный**, __курсив__ и ||спойлер|| Telegram оформит сам — на компьютере и на телефоне.",
    };

    /// <summary>Изменили настройку: сохраняем и перестраиваем предпросмотр (набор в поле — с паузой, чтобы не на каждую букву).</summary>
    void Changed()
    {
        ProgressStore.Notify();
        _debounce?.Stop();
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _debounce.Tick += (_, _) => { _debounce?.Stop(); Refresh(); };
        _debounce.Start();
    }

    // ─────────── Предпросмотр ───────────

    void Refresh()
    {
        _preview.Children.Clear();
        List<List<TgPost.Line>> msgs;
        try { msgs = TgPost.Split(TgPost.Build(_u, O), _u.Title); }
        catch (Exception e)
        {
            CrashReport.Warn("Пост для Telegram", e);
            _preview.Children.Add(U.T("Не удалось собрать пост: " + e.Message, "Muted"));
            return;
        }
        var texts = msgs.Select(m => TgPost.Render(m, O.Format)).ToList();

        var bar = U.Cols("*", "auto");
        bar.Children.Add(U.T(msgs.Count == 1 ? "Одно сообщение — помещается целиком" : $"{msgs.Count} сообщения подряд: у Telegram предел {TgPost.Limit} знаков", "Muted", 12.5)
            .Also(t => t.TextWrapping = TextWrapping.Wrap).CenterV());
        if (msgs.Count > 1)
            bar.Children.Add(U.Btn("Всё одним текстом", () => Copy(this, string.Join("\n\n", texts), "Все части скопированы"), "", "").Col(1));
        _preview.Children.Add(bar.M(0, 0, 0, 10));

        for (int i = 0; i < msgs.Count; i++)
        {
            int k = i;
            int len = TgPost.VisibleLength(msgs[i]);
            var head = U.Cols("*", "auto");
            head.Children.Add(U.T(msgs.Count > 1 ? $"СООБЩЕНИЕ {i + 1} ИЗ {msgs.Count} · {len:N0} / {TgPost.Limit:N0}" : $"{len:N0} / {TgPost.Limit:N0} ЗНАКОВ", "Overline").CenterV());
            head.Children.Add(U.Btn("Скопировать", () => Copy(this, texts[k], msgs.Count > 1 ? $"Сообщение {k + 1} скопировано — вставь в канал" : "Пост скопирован — вставь в канал"), "Primary", "").Col(1));
            _preview.Children.Add(head.M(0, i == 0 ? 0 : 18, 0, 8));
            _preview.Children.Add(Bubble(msgs[i]));
        }
    }

    /// <summary>Сообщение в стиле канала: «пузырь» с жирным, курсивом и закрытым спойлером (нажми — откроется).</summary>
    internal static Control Bubble(List<TgPost.Line> lines)
    {
        var tb = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14.5, LineHeight = 22, Foreground = U.B("Text") };
        var spoilers = new List<Run>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) tb.Inlines!.Add(new LineBreak());
            foreach (var s in lines[i].Spans)
            {
                var r = new Run(s.Text);
                switch (s.Style)
                {
                    case TgPost.St.Bold: r.FontWeight = FontWeight.SemiBold; break;
                    case TgPost.St.Italic: r.FontStyle = FontStyle.Italic; r.Foreground = U.B("Muted"); break;
                    case TgPost.St.Code: r.FontFamily = new FontFamily("Consolas, monospace"); break;
                    case TgPost.St.Spoiler: r.Background = U.B("Surface3"); r.Foreground = Brushes.Transparent; spoilers.Add(r); break;
                }
                tb.Inlines!.Add(r);
            }
        }
        if (spoilers.Count > 0)
            tb.PointerReleased += (_, _) => { foreach (var r in spoilers) { r.Foreground = U.B("Accent"); r.Background = null; } };

        return new Border
        {
            Background = U.B("Surface2"), BorderBrush = U.B("Stroke"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18, 18, 18, 6), Padding = new Thickness(18, 14, 18, 12), Child = tb, MaxWidth = 620,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }

    internal static async void Copy(Control from, string text, string done)
    {
        try
        {
            var clip = TopLevel.GetTopLevel(from)?.Clipboard;
            if (clip == null) { Shell.Toast("Буфер обмена недоступен", "!"); return; }
            await clip.SetTextAsync(text);
            Shell.Toast(done, "送");
        }
        catch (Exception e)
        {
            CrashReport.Warn("Копирование поста", e);
            Shell.Toast("Не удалось скопировать: " + e.Message, "!");
        }
    }

    async void ExportAll()
    {
        var sp = TopLevel.GetTopLevel(Shell.Main)?.StorageProvider;
        if (sp == null) return;
        var dirs = await sp.OpenFolderPickerAsync(new() { Title = "Папка для постов" });
        if (dirs.Count == 0 || Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(dirs[0]) is not { } path) return;
        try
        {
            int n = TgPostExport.WriteAll(path, O);
            foreach (var cu in Db.Course) // обложки — рядом с текстами, с тем же именем
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(path, $"{cu.Num:00} {TgPostExport.Safe(cu.Title)}.png"), TgCover.Png(cu));
            Shell.Toast($"Сохранено постов: {n} — в папке «{System.IO.Path.GetFileName(path)}»", "送");
        }
        catch (Exception e)
        {
            CrashReport.Warn("Экспорт постов", e);
            Shell.Toast("Не удалось сохранить: " + e.Message, "!");
        }
    }
}

/// <summary>Посты всех юнитов в папку: «01 Как устроен японский.txt», части разделены строкой «———».</summary>
public static class TgPostExport
{
    public static int WriteAll(string dir, TgPostOptions o)
    {
        var ext = o.Format == "html" ? "html.txt" : "txt";
        int n = 0;
        foreach (var u in Db.Course)
        {
            var parts = TgPost.Render(u, o);
            var name = $"{u.Num:00} {Safe(u.Title)}.{ext}";
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, name), string.Join("\n\n———\n\n", parts), new System.Text.UTF8Encoding(false));
            n++;
        }
        return n;
    }

    public static string Safe(string s)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var t = System.Text.RegularExpressions.Regex.Replace(new string(s.Select(c => bad.Contains(c) ? ' ' : c).ToArray()), @"\s+", " ").Trim();
        return t.Length > 60 ? t[..60].Trim() : t;
    }
}
