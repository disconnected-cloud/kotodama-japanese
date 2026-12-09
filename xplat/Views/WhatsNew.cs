using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Matsubakira.Controls;
using Matsubakira.Services;

namespace Matsubakira.Views;

/// <summary>«Что нового» — один раз после обновления до новой версии (не новичкам: им хватает знакомства).</summary>
public static class WhatsNew
{
    const string Flag = "whatsnew-4.3";

    /// <summary>Телефон: прошлый APK был 2.1 — рассказываем обо всём, что пришло с тех пор, без функций компьютера.</summary>
    static readonly (string icon, string title, string text, Func<Control>? open)[] PhoneItems =
    {
        ("kana", "Кана больше не квадратики", "Японский шрифт теперь внутри приложения: хирагана и катакана видны на любом телефоне.", null),
        ("crown", "Уровень N1", "10 уроков грамматики, 591 слово, 100 кандзи с порядком черт и 5 новых юнитов пути — всего 41.", () => new PathPage()),
        ("headphones", "Аудиоплеер", "Японский — пауза — перевод голосом. Играет и при выключенном экране: остановить можно из уведомления.", () => new PlayerPage()),
        ("flame", "Быстрее на любом телефоне", "Длинные экраны открываются сразу, на слабом телефоне анимации выключаются сами (Оформление → «Плавность»).", null),
        ("clock", "Числа и набор", "Тренажёры «Числа, время, цены» (さんびゃく, はっせん) и «Набор на японском» — латиница превращается в кану.", () => new NumbersPage()),
        ("dialogs", "Новые диалоги и тексты", "12 диалогов (конбини, вокзал, аптека, онсэн), 8 уроков разговорника, статьи о Японии, новые книги.", null),
        ("check", "Выверенный словарь", "Исправлены ~300 переводов и латиница; на странице слова — таблица спряжения и личные заметки.", null),
    };

    static readonly (string icon, string title, string text, Func<Control>? open)[] Items =
    {
        ("telegram", "Посты для Telegram-канала", "У каждого юнита — кнопка с самолётиком: теория, примеры, слова и «Проверь себя» со спойлером — готовым постом с обложкой. Скопируй или опубликуй одной кнопкой через своего бота.", () => new TgPostPage(Course.Current)),
        ("chat", "Рубрики для канала", "Слово дня, кандзи дня и викторина — бот публикует её настоящим опросом-квизом Telegram.", () => new TgRubricsPage()),
        ("path", "Юнит в две колонки", "На широком экране теория слева, практика и итоговый тест — справа, всё на виду.", () => new UnitPage(Course.Current)),
        ("reader", "Читалка под тебя", "Размер текста, книжный шрифт минтё и межстрочный интервал — для всех книг сразу.", null),
        ("palette", "Mica в Windows 11", "Боковое меню на материале Windows 11: Настройки → Оформление → «Материал Mica».", null),
        ("check", "Аккуратнее", "На главной одна главная кнопка, ровные переключатели в «Учиться», длинные названия юнитов больше не заезжают под кнопки.", null),
    };

    /// <summary>true — окно показано (тогда другие всплывающие окна в этот запуск не нужны).</summary>
    public static bool MaybeShow()
    {
        var p = ProgressStore.P;
        if (!p.Flags.Contains("onboarded") || !p.Flags.Add(Flag)) return false;
        ProgressStore.Notify();
        Show();
        return true;
    }

    public static void Show()
    {
        var sp = new StackPanel { MaxWidth = 640 };
        var head = U.Cols("auto", "*");
        bool phone = Shell.Compact;
        head.Children.Add(Art.Mascot(phone ? 64 : 96, Mood.Joy));
        head.Children.Add(U.Stack(U.Jp("新しくなりました！", phone ? 12 : 15, U.B("Accent")), U.T($"Что нового в Kotodama {Updater.Current.ToString(2)}", "H2", phone ? 19 : 22).Also(t => t.TextWrapping = TextWrapping.Wrap),
            U.T("Коротко о главном — всё уже внутри.", "Muted")).CenterV().M(phone ? 12 : 16, 0, 30, 0).Col(1));
        sp.Children.Add(head.M(0, 0, 0, 14));
        foreach (var (icon, title, text, open) in Shell.Compact ? PhoneItems : Items)
        {
            var g = U.Cols("auto", "*", "auto");
            g.Children.Add(Art.Icon(icon, 36).Also(i => i.VerticalAlignment = VerticalAlignment.Top));
            var body = U.Stack(U.T(title, "H3", 14.5), U.T(text, "Muted", 12.5).Also(t => t.TextWrapping = TextWrapping.Wrap));
            g.Children.Add(body.M(12, 0, 8, 0).Col(1));
            // на узком экране кнопка под текстом, иначе текст сжимается в столбик
            var btn = open == null ? null : U.Btn("Открыть", () => { Shell.Main.CloseOverlay(); Shell.Open(open()); }, "Ghost");
            if (btn != null && Shell.Compact) body.Children.Add(btn.Also(b => b.HorizontalAlignment = HorizontalAlignment.Left).M(-12, 2, 0, 0));
            else if (btn != null) g.Children.Add(btn.CenterV().Col(2));
            sp.Children.Add(g.M(0, 0, 0, 10));
        }
        sp.Children.Add(U.Btn("Отлично!", Shell.Main.CloseOverlay, "Primary").Also(b => b.HorizontalAlignment = HorizontalAlignment.Right).M(0, 8, 0, 0));
        Shell.Main.ShowOverlay(sp, 700);
    }
}
