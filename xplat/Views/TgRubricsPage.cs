using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using RadioButton = Matsubakira.Compat.RadioButton;
using Matsubakira.Services;

namespace Matsubakira.Views;

/// <summary>
/// Рубрики для канала между постами юнитов: «Слово дня», «Кандзи дня», викторина (опрос-квиз Telegram).
/// Подпись, хэштеги и формат — общие с постами юнитов.
/// </summary>
public sealed class TgRubricsPage : UserControl, IPage
{
    string _kind = "word";
    string _level = ProgressStore.P.Level is "N5" or "N4" or "N3" or "N2" or "N1" ? ProgressStore.P.Level : "N5";
    int _shift;
    static TgPostOptions O => ProgressStore.P.TgPost;

    public string Title => "Рубрики для канала";

    public void OnShown()
    {
        var root = new StackPanel { MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Center };
        root.Children.Add(U.Header("欄", "Рубрики для канала", "Короткие посты между юнитами: слово и кандзи дня, викторина-опрос. Каждый день — новые, кнопка «Другое» — ещё вариант."));

        var kinds = new WrapPanel();
        foreach (var (key, name) in new[] { ("word", "Слово дня"), ("kanji", "Кандзи дня"), ("quiz", "Викторина") })
        {
            var rb = new RadioButton { Classes = { "ChipRadio" }, Content = name, GroupName = "rkind", IsChecked = _kind == key, Margin = new Thickness(0, 0, 6, 8) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _kind != key) { _kind = key; _shift = 0; OnShown(); } };
            kinds.Children.Add(rb);
        }
        kinds.Children.Add(new Border { Width = 12 });
        foreach (var lv in new[] { "N5", "N4", "N3", "N2", "N1" })
        {
            var rb = new RadioButton { Classes = { "ChipRadio" }, Content = lv, GroupName = "rlevel", IsChecked = _level == lv, Margin = new Thickness(0, 0, 6, 8) };
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true && _level != lv) { _level = lv; _shift = 0; OnShown(); } };
            kinds.Children.Add(rb);
        }
        root.Children.Add(kinds);

        int seed = TgRubric.DaySeed + _shift * 7919;
        List<TgPost.Line>? lines = null;
        TgRubric.QuizPoll? poll = null;
        switch (_kind)
        {
            case "word": if (TgRubric.PickWord(_level, seed) is { } w) lines = TgRubric.WordPost(w, O); break;
            case "kanji": if (TgRubric.PickKanji(_level, seed) is { } k) lines = TgRubric.KanjiPost(k, O); break;
            default:
                poll = TgRubric.PickQuiz(_level, seed + _shift);
                if (poll != null) lines = TgRubric.QuizPost(poll, O, _level);
                break;
        }
        if (lines == null)
        {
            root.Children.Add(U.T("Для этого уровня пока нет материала — выбери другой.", "Muted").M(0, 12, 0, 0));
            Content = U.Page(root);
            return;
        }
        var text = TgPost.Render(lines, O.Format);

        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 12) };
        actions.Children.Add(U.Btn("Скопировать", () => TgPostPage.Copy(this, text, "Скопировано — вставь в канал"), "Primary", "").M(0, 0, 8, 8));
        if (TgBot.Configured)
            actions.Children.Add(U.Btn(poll != null ? "Опубликовать опрос" : "Опубликовать", () => Publish(lines, poll), "Outline", "").M(0, 0, 8, 8));
        actions.Children.Add(U.Btn("Другое", () => { _shift++; OnShown(); }, "Ghost", "").M(0, 0, 8, 8));
        root.Children.Add(actions);

        if (poll != null)
            root.Children.Add(U.T(TgBot.Configured
                ? "Бот опубликует настоящий опрос-квиз: подписчики выбирают ответ, Telegram показывает верный и пояснение. Ниже — текстовый вариант для копирования."
                : "Текстовый вариант с ответом под спойлером. Настрой бота на экране поста юнита — и викторина будет публиковаться настоящим опросом-квизом Telegram.",
                "Muted", 12.5).Also(t => t.TextWrapping = TextWrapping.Wrap).M(0, 0, 0, 10));
        root.Children.Add(TgPostPage.Bubble(lines));
        Content = U.Page(root);
    }

    async void Publish(List<TgPost.Line> lines, TgRubric.QuizPoll? poll)
    {
        if (TgBot.Current is not { } c) return;
        if (!await Shell.Confirm($"Опубликовать {(poll != null ? "викторину" : "пост")} в {c.Chat}?", "Опубликовать")) return;
        try
        {
            var r = poll != null ? await TgBot.SendQuizAsync(c, poll) : await TgBot.SendAsync(c, new[] { TgPost.Render(lines, "html") });
            Shell.Toast(r.Ok ? $"{r.Message} в {c.Chat}!" : "Не опубликовано: " + r.Message, r.Ok ? "送" : "!");
            if (r.Ok) { _shift++; OnShown(); } // следующий вариант наготове
        }
        catch (InvalidOperationException e) { Shell.Toast("Нельзя: " + e.Message, "!"); }
        catch (Exception e) { CrashReport.Warn("Рубрика в Telegram", e); Shell.Toast("Не опубликовано: " + e.Message, "!"); }
    }
}
