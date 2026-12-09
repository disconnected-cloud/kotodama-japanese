using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RadioButton = Matsubakira.Compat.RadioButton;
using CheckBox = Matsubakira.Compat.CheckBox;
using ToggleButton = Matsubakira.Compat.ToggleButton;
using Matsubakira.Services;
using Matsubakira.Views;

namespace Matsubakira.Controls;

/// <summary>Командная палитра Ctrl+K: мгновенный поиск по разделам, юнитам, урокам, диалогам, словам и словарю.</summary>
public sealed class Palette : Grid
{
    sealed record Item(string Icon, string Title, string Sub, Action Go);
    readonly TextBox _box = new() { FontSize = 18, Padding = new Thickness(44, 12, 16, 12) };
    readonly StackPanel _list = new();
    List<Item> _items = new();
    int _sel;
    readonly Action _close;
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(90) };
    // разделы, уроки, юниты, статьи — один раз за запуск (список не зависит от прогресса)
    static readonly Lazy<Item[]> _all = new(() => All().ToArray());

    public Palette(Action close)
    {
        _close = close;
        Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
        PointerPressed += (_, e) => { if (e.Source == this) _close(); };
        var card = new Border
        {
            Classes = { "Card" }, Width = Shell.Compact ? double.NaN : 640, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 90, 0, 0), Padding = new Thickness(12),
            BoxShadow = BoxShadows.Parse("0 6 24 0 #59000000"),
        };
        var sp = new StackPanel();
        var search = new Grid();
        search.Children.Add(_box);
        search.Children.Add(new TextBlock { Text = "", FontFamily = U.R<FontFamily>("Icons"), FontSize = 16, Foreground = U.B("Muted"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        sp.Children.Add(search);
        sp.Children.Add(new ScrollViewer { Content = _list, MaxHeight = 440, Margin = new Thickness(0, 10, 0, 0) });
        sp.Children.Add(U.T("↑↓ — выбор · Enter — открыть · Esc — закрыть", "Muted", 12).Center().M(0, 8, 0, 0));
        card.Child = sp;
        Children.Add(card);
        // поиск — с небольшой задержкой: при быстром наборе список не перестраивается на каждую букву
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
        _box.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _box.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Loaded += (_, _) => { _box.Focus(); Anim.FadeUp(card, 0, -10, 200); };
        Refresh();
    }

    void OnKey(object? s, KeyEventArgs e)
    {
        if ((e.Key is Key.Enter or Key.Down or Key.Up) && _debounce.IsEnabled) { _debounce.Stop(); Refresh(); } // Enter сразу после набора — по свежему списку
        switch (e.Key)
        {
            case Key.Escape: _close(); e.Handled = true; break;
            case Key.Down: _sel = Math.Min(_items.Count - 1, _sel + 1); Render(); e.Handled = true; break;
            case Key.Up: _sel = Math.Max(0, _sel - 1); Render(); e.Handled = true; break;
            case Key.Enter: if (_items.Count > 0) Run(_items[_sel]); e.Handled = true; break;
        }
    }

    void Run(Item it) { _close(); it.Go(); }

    static IEnumerable<Item> All()
    {
        foreach (var (k, ic, t) in new[] { ("home", "家", "Главная"), ("path", "道", "Путь обучения"), ("kana", "あ", "Кана"), ("words", "語", "Слова"), ("kanji", "漢", "Кандзи"), ("grammar", "文", "Грамматика"), ("speech", "話", "Говорение"), ("dialogs", "対", "Диалоги"), ("dict", "辞", "Словарь"), ("reader", "読", "Чтение"), ("review", "復", "Повторение"), ("trainers", "練", "Тренажёры"), ("settings", "設", "Настройки") })
            yield return new Item(ic, t, "Раздел", () => Shell.Go(k));
        yield return new Item("学", "Учиться", "Умная сессия на сегодня", Views.StudyPage.Start);
        yield return new Item("進", "Прогресс", "Раздел · активность, память, навыки", () => Shell.Go("stats"));
        yield return new Item("日", "Япония", "Раздел", () => Shell.Go("japan"));
        yield return new Item("耳", "Проверка микрофона", "Настройка", () => Shell.Open(new MicCheckPage()));
        yield return new Item("活", "Спряжение глаголов", "Тренажёр", () => Shell.Open(Conj.Quiz()));
        yield return new Item("数", "Счётные суффиксы", "Тренажёр", () => Shell.Open(new CountersPage()));
        yield return new Item("書", "Прописи", "Тренажёр", () => Shell.Open(new WritingPage()));
        yield return new Item("新", "Что нового", "О версии", () => WhatsNew.Show());
        yield return new Item("鍵", "Горячие клавиши", "Шпаргалка · F1", () => Shell.Main.ShowHotkeys());
        yield return new Item("≡", "Свернуть / развернуть меню", "Вид · Ctrl+B", () => Shell.Main.ToggleRail());
        yield return new Item("集", "Фокус-таймер 25 минут", "Помидор: занятия, потом перерыв · Ctrl+T", () => MainView.StartFocus(25));
        yield return new Item("耳", "Аудиоплеер", "Слушать слова и фразы без экрана", () => Shell.Open(new PlayerPage()));
        yield return new Item("送", "Пост для Telegram", "Канал: следующий неопубликованный юнит", () => Shell.Open(new TgPostPage(TgAuto.NextUnit ?? Course.Current)));
        yield return new Item("欄", "Рубрики для канала", "Telegram: слово дня, кандзи дня, викторина", () => Shell.Open(new TgRubricsPage()));
        yield return new Item("似", "Похожие кандзи", "Тренажёр · 未 или 末", () => Shell.Open(SimilarKanji.Quiz()));
        yield return new Item("時", "Числа, время, цены", "Тренажёр", () => Shell.Open(new NumbersPage()));
        yield return new Item("旅", "Приключения", "Истории: отвечай по-японски", () => Shell.Go("quests"));
        yield return new Item("記", "Дневник", "Пиши по-японски каждый день", () => Shell.Go("journal"));
        yield return new Item("助", "Частицы", "Тренажёр は・が・を・に・で…", () => Shell.Open(new ParticlesPage()));
        yield return new Item("打", "Набор на японском", "Тренажёр · ромадзи → кана", () => Shell.Open(new TypingPage()));
        yield return new Item("雨", "Кана-дождь", "Игра", () => Shell.Open(new KanaRainGame(false)));
        yield return new Item("対", "Найди пару", "Игра", () => Shell.Open(new MemoryGame()));
        yield return new Item("速", "Спринт 60 секунд", "Игра", () => Shell.Open(new SprintGame()));
        yield return new Item("対", "Пары на скорость", "Игра", () => Shell.Open(new MatchRushGame()));
        yield return new Item("部", "Ключи кандзи", "Кандзи", () => Shell.Open(new RadicalsPage()));
        foreach (var a in JapanPage.All) yield return new Item("日", a.Title, "Япония", () => Shell.Open(new ArticlePage(a)));
        yield return new Item("組", "Собери слово", "Игра", () => Shell.Open(new WordBuilderGame()));
        yield return new Item("聞", "Ловец звуков", "Игра", () => Shell.Open(new ListenCatchGame()));
        foreach (var u in Db.Course) yield return new Item("道", $"Юнит {u.Num}. {u.Title}", "Путь · " + u.Level, () => Shell.Open(new UnitPage(u)));
        foreach (var g in Db.Grammar) yield return new Item("文", g.Title, "Грамматика · урок " + Views.GrammarPage.Num(g), () => Shell.Open(new GrammarLessonPage(g)));
        foreach (var l in Db.SpeechLessons) yield return new Item("話", l.Title, "Говорение", () => Shell.Open(new SpeechLessonPage(l)));
        foreach (var d in Db.Dialogs) yield return new Item("対", d.Title, "Диалог · " + d.Level, () => Shell.Open(new DialogPage(d)));
    }

    void Refresh()
    {
        var q = (_box.Text ?? "").Trim();
        var ql = q.ToLowerInvariant();
        var items = _all.Value.Where(i => q.Length == 0 || i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Sub.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(q.Length == 0 ? 14 : 8).ToList();
        if (q.Length >= 1)
        {
            var words = Db.Words.Where(w => w.Ru.Contains(ql, StringComparison.OrdinalIgnoreCase) || w.Jp.Contains(q) || w.Kana.Contains(q) || w.Romaji.StartsWith(ql))
                .OrderBy(w => w.Ru.StartsWith(ql, StringComparison.OrdinalIgnoreCase) || w.Romaji == ql || w.Jp == q ? 0 : 1).Take(6);
            foreach (var w in words)
            {
                var word = w;
                items.Add(new Item("語", $"{w.Jp}  {w.Kana}", $"{w.Ru} · {w.Romaji}", () => { Speech.Say(word.Kana); Shell.Open(new FlashSession(word.Jp, new[] { FlashSession.FromWord(word) })); }));
            }
            items.Add(new Item("辞", $"Искать «{q}» в словаре", $"Справочник JMdict · {JDict.CountLabel} статей", () => { Shell.Go("dict"); DictPage.PendingQuery = q; }));
        }
        _items = items;
        _sel = 0;
        Render();
    }

    void Render()
    {
        _list.Children.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            var g = U.Cols("36", "*");
            g.Children.Add(U.Jp(it.Icon, 18, U.B("Accent"), true).CenterV());
            g.Children.Add(U.Stack(U.T(it.Title, "H3", 14), U.T(it.Sub, "Muted", 12)).Col(1));
            var row = new Border { Child = g, Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand, Background = i == _sel ? U.B("AccentSoft") : Brushes.Transparent };
            row.OnClick(() => Run(it));
            int idx = i;
            row.PointerEntered += (_, _) => { if (_sel != idx) { _sel = idx; Render(); } };
            _list.Children.Add(row);
        }
    }
}
