using Matsubakira.Services;

namespace Matsubakira.Views;

/// <summary>
/// Автопубликация: раз в день в выбранное время бот публикует следующий ещё не опубликованный юнит (с обложкой,
/// если она включена). Работает, пока Kotodama открыта или свёрнута в трей. Неудача не повторяется весь день —
/// иначе канал получил бы серию попыток; о ней приходит уведомление.
/// </summary>
public static class TgAuto
{
    static bool _busy;

    /// <summary>Следующий к публикации: первый по порядку «Пути» юнит без отметки «в канале».</summary>
    public static CourseUnit? NextUnit => Db.Course.FirstOrDefault(u => !ProgressStore.P.TgPublished.Contains(u.Id));

    /// <summary>Пора ли публиковать: время задано, наступило, и сегодня ещё не публиковали.</summary>
    public static bool Due(TgBot.Config c, DateTime now) =>
        c.AutoTime.Length > 0 && TimeSpan.TryParse(c.AutoTime, out var at) && now.TimeOfDay >= at && c.AutoLast != now.ToString("yyyy-MM-dd");

    public static async void Tick()
    {
        if (_busy || ProgressStore.P.NoNetwork || TgBot.Current is not { } c || !Due(c, DateTime.Now)) return;
        var u = NextUnit;
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        TgBot.Save(c with { AutoLast = today, AutoTime = u == null ? "" : c.AutoTime });
        if (u == null) { Tray.Notify("Канал: все юниты опубликованы", "Автопубликация выключена — можно продолжить рубриками.", force: true); return; }
        _busy = true;
        try
        {
            var o = ProgressStore.P.TgPost;
            var parts = TgPost.Split(TgPost.Build(u, o), u.Title).Select(m => TgPost.Render(m, "html")).ToList();
            byte[]? cover = null;
            if (o.Cover) try { cover = TgCover.Png(u); } catch (Exception e) { CrashReport.Warn("Обложка поста", e); }
            List<byte[]>? table = null;
            if (o.WordsTable) try { table = TgWords.Pngs(u); } catch (Exception e) { CrashReport.Warn("Таблица слов", e); }
            var r = await TgBot.SendAsync(c, parts, default, cover, table);
            if (r.Ok)
            {
                ProgressStore.P.TgPublished.Add(u.Id);
                ProgressStore.Notify();
                Tray.Notify($"Опубликовано в {c.Chat}", $"Юнит {u.Num}: {u.Title}", force: true);
            }
            else Tray.Notify("Автопубликация не удалась", $"Юнит {u.Num}: {r.Message}. Попробуй вручную на экране поста.", force: true);
        }
        catch (Exception e)
        {
            CrashReport.Warn("Автопубликация", e);
            Tray.Notify("Автопубликация не удалась", e.Message, force: true);
        }
        finally { _busy = false; }
    }
}
