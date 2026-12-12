using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Matsubakira.Services;

/// <summary>
/// Публикация поста в канал через своего Telegram-бота (Bot API, sendMessage с parse_mode=HTML).
/// Токен — секрет: лежит отдельно от прогресса (не попадает в экспорт и папку синхронизации),
/// в Windows зашифрован DPAPI — прочитать его может только этот пользователь на этом компьютере.
/// </summary>
public static class TgBot
{
    /// <summary>AutoTime — время ежедневной автопубликации («10:00», "" — выключена), AutoLast — дата последней (yyyy-MM-dd).
    /// Хранятся вместе с токеном, только на этом компьютере: при синхронизации двух компьютеров юнит не уйдёт в канал дважды.</summary>
    public sealed record Config(string Token, string Chat, bool Silent, string AutoTime = "", string AutoLast = "");
    public sealed record Result(bool Ok, string Message);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly string FilePath = Path.Combine(ProgressStore.Folder, "telegram.json");
    static Config? _cfg;
    static bool _loaded;

    /// <summary>Базовый адрес API — для тестов подменяется на локальный сервер.</summary>
    public static string ApiBase { get; set; } = "https://api.telegram.org";

    public static Config? Current
    {
        get { if (!_loaded) { _cfg = Load(); _loaded = true; } return _cfg; }
    }
    public static bool Configured => Current is { Token.Length: > 0, Chat.Length: > 0 };

    // ─────────── Проверка ввода ───────────

    /// <summary>Токен от @BotFather: «123456789:AA…» (цифры, двоеточие, 30+ знаков).</summary>
    public static bool ValidToken(string t) => Regex.IsMatch(t.Trim(), @"^\d{5,}:[A-Za-z0-9_-]{30,}$");

    /// <summary>Канал: «@имя» (5–32 знака), ссылка t.me/имя или числовой id «-100…».</summary>
    public static string? NormalizeChat(string c)
    {
        c = c.Trim();
        var m = Regex.Match(c, @"^(?:https?://)?t(?:elegram)?\.me/([A-Za-z0-9_]{5,32})/?$");
        if (m.Success) return "@" + m.Groups[1].Value;
        if (Regex.IsMatch(c, @"^@[A-Za-z0-9_]{5,32}$")) return c;
        if (Regex.IsMatch(c, @"^[A-Za-z][A-Za-z0-9_]{4,31}$")) return "@" + c;
        if (Regex.IsMatch(c, @"^-?\d{5,}$")) return c;
        return null;
    }

    // ─────────── Хранение ───────────

    public static void Save(Config c)
    {
        Directory.CreateDirectory(ProgressStore.Folder);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("token", Protect(c.Token.Trim()));
            w.WriteBoolean("protected", OperatingSystem.IsWindows());
            w.WriteString("chat", c.Chat.Trim());
            w.WriteBoolean("silent", c.Silent);
            w.WriteString("autoTime", c.AutoTime);
            w.WriteString("autoLast", c.AutoLast);
            w.WriteEndObject();
        }
        File.WriteAllBytes(FilePath, ms.ToArray());
        _cfg = c; _loaded = true;
    }

    /// <summary>Перечитать настройки из файла при следующем обращении.</summary>
    public static void Reload() => _loaded = false;

    public static void Forget()
    {
        try { File.Delete(FilePath); } catch (IOException e) { CrashReport.Warn("Удаление настроек бота", e); }
        _cfg = null; _loaded = true;
    }

    static Config? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(FilePath));
            var r = doc.RootElement;
            var tok = r.GetProperty("token").GetString() ?? "";
            bool prot = r.TryGetProperty("protected", out var p) && p.GetBoolean();
            if (prot) tok = Unprotect(tok) ?? "";
            string Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            return new Config(tok, r.GetProperty("chat").GetString() ?? "", r.TryGetProperty("silent", out var s) && s.GetBoolean(), Str("autoTime"), Str("autoLast"));
        }
        catch (Exception e) { CrashReport.Warn("Настройки бота", e); return null; }
    }

    static string Protect(string s) => OperatingSystem.IsWindows() ? Convert.ToBase64String(Dpapi(Encoding.UTF8.GetBytes(s), true) ?? Array.Empty<byte>()) : s;
    static string? Unprotect(string b64)
    {
        if (!OperatingSystem.IsWindows()) return b64;
        try { return Dpapi(Convert.FromBase64String(b64), false) is { } b ? Encoding.UTF8.GetString(b) : null; }
        catch (FormatException) { return null; }
    }

    // ─────────── Запросы ───────────

    /// <summary>Проверка настройки: токен верный (getMe) и бот видит канал (getChat). Возвращает имя бота и канала.</summary>
    public static async Task<Result> CheckAsync(Config c, CancellationToken ct = default)
    {
        var me = await CallAsync(c.Token, "getMe", null, ct);
        if (!me.ok) return new(false, me.error);
        var bot = me.result.TryGetProperty("username", out var u) ? "@" + u.GetString() : "бот";
        var chat = await CallAsync(c.Token, "getChat", w => w.WriteString("chat_id", c.Chat), ct);
        if (!chat.ok) return new(false, $"{bot} не видит канал {c.Chat}: {chat.error}");
        var title = chat.result.TryGetProperty("title", out var t) ? t.GetString() : c.Chat;
        return new(true, $"{bot} → «{title}»");
    }

    /// <summary>Отправка сообщений по порядку (части длинного поста — с паузой, чтобы не упереться в ограничение частоты).
    /// Картинки (обложка, таблица слов) идут перед текстом: одна — фото, несколько — альбомом.</summary>
    public static async Task<Result> SendAsync(Config c, IReadOnlyList<string> htmlParts, CancellationToken ct = default, byte[]? coverPng = null, IReadOnlyList<byte[]>? tablePngs = null)
    {
        var photos = new List<byte[]>();
        if (coverPng != null) photos.Add(coverPng);
        if (tablePngs != null) photos.AddRange(tablePngs);
        if (photos.Count > 0)
        {
            var r = await PhotosAsync(c, photos.Take(AlbumMax).ToList(), ct);
            if (!r.ok) return new(false, (coverPng != null ? "Обложка: " : "Таблица слов: ") + r.error);
            await Task.Delay(800, ct);
        }
        for (int i = 0; i < htmlParts.Count; i++)
        {
            if (i > 0) await Task.Delay(1200, ct);
            var part = htmlParts[i];
            var r = await CallAsync(c.Token, "sendMessage", w =>
            {
                w.WriteString("chat_id", c.Chat);
                w.WriteString("text", part);
                w.WriteString("parse_mode", "HTML");
                w.WriteBoolean("disable_notification", c.Silent);
                w.WriteStartObject("link_preview_options"); w.WriteBoolean("is_disabled", true); w.WriteEndObject();
            }, ct);
            if (!r.ok) return new(false, htmlParts.Count > 1 ? $"Часть {i + 1} из {htmlParts.Count}: {r.error}" : r.error);
        }
        return new(true, htmlParts.Count > 1 ? $"Опубликовано: {htmlParts.Count} сообщения" : "Опубликовано");
    }

    /// <summary>Викторина — опрос-квиз Telegram: подписчики отвечают, Telegram показывает верный ответ и пояснение.</summary>
    public static async Task<Result> SendQuizAsync(Config c, TgRubric.QuizPoll q, CancellationToken ct = default)
    {
        var r = await CallAsync(c.Token, "sendPoll", w =>
        {
            w.WriteString("chat_id", c.Chat);
            w.WriteString("question", q.Question);
            w.WriteStartArray("options");
            foreach (var o in q.Options) { w.WriteStartObject(); w.WriteString("text", o); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteString("type", "quiz");
            w.WriteBoolean("is_anonymous", true); // в каналах опросы только анонимные
            w.WriteNumber("correct_option_id", q.Correct);
            w.WriteString("explanation", q.Explanation);
            w.WriteBoolean("disable_notification", c.Silent);
        }, ct);
        return r.ok ? new(true, "Викторина опубликована") : new(false, r.error);
    }

    /// <summary>Сколько картинок Telegram принимает в один альбом.</summary>
    public const int AlbumMax = 10;

    /// <summary>Только картинки — таблица слов отдельно от поста (кнопка «В канал» у таблицы).</summary>
    public static async Task<Result> SendPhotosAsync(Config c, IReadOnlyList<byte[]> pngs, CancellationToken ct = default)
    {
        var r = await PhotosAsync(c, pngs.Take(AlbumMax).ToList(), ct);
        return r.ok ? new(true, "Опубликовано") : new(false, r.error);
    }

    /// <summary>Картинки отдельным сообщением перед текстом поста: одна — sendPhoto, несколько — альбомом sendMediaGroup (multipart).</summary>
    static async Task<(bool ok, string error)> PhotosAsync(Config c, IReadOnlyList<byte[]> pngs, CancellationToken ct)
    {
        ProgressStore.EnsureNetworkAllowed();
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(c.Chat), "chat_id");
        form.Add(new StringContent(c.Silent ? "true" : "false"), "disable_notification");
        if (pngs.Count == 1)
            form.Add(Png(pngs[0]), "photo", "cover.png");
        else
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartArray();
                for (int i = 0; i < pngs.Count; i++) { w.WriteStartObject(); w.WriteString("type", "photo"); w.WriteString("media", $"attach://p{i}"); w.WriteEndObject(); }
                w.WriteEndArray();
            }
            form.Add(new StringContent(Encoding.UTF8.GetString(ms.ToArray())), "media");
            for (int i = 0; i < pngs.Count; i++) form.Add(Png(pngs[i]), $"p{i}", $"p{i}.png");
        }
        static ByteArrayContent Png(byte[] b)
        {
            var img = new ByteArrayContent(b);
            img.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return img;
        }
        try
        {
            using var resp = await Http.PostAsync($"{ApiBase}/bot{c.Token.Trim()}/{(pngs.Count == 1 ? "sendPhoto" : "sendMediaGroup")}", form, ct);
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var r = doc.RootElement;
                if (r.TryGetProperty("ok", out var ok) && ok.GetBoolean()) return (true, "");
                return (false, Explain((int)resp.StatusCode, r.TryGetProperty("description", out var d) ? d.GetString() ?? "" : ""));
            }
            catch (JsonException) { return (false, $"Telegram ответил кодом {(int)resp.StatusCode}"); }
        }
        catch (HttpRequestException e) { return (false, "нет связи с Telegram (" + e.Message + ")"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return (false, "Telegram не ответил за 20 секунд"); }
    }

    static async Task<(bool ok, JsonElement result, string error)> CallAsync(string token, string method, Action<Utf8JsonWriter>? body, CancellationToken ct)
    {
        ProgressStore.EnsureNetworkAllowed();
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) { w.WriteStartObject(); body?.Invoke(w); w.WriteEndObject(); }
        using var content = new ByteArrayContent(ms.ToArray());
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        HttpResponseMessage resp;
        try { resp = await Http.PostAsync($"{ApiBase}/bot{token.Trim()}/{method}", content, ct); }
        catch (HttpRequestException e) { return (false, default, "нет связи с Telegram (" + e.Message + ")"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return (false, default, "Telegram не ответил за 20 секунд"); }
        using (resp)
        {
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var r = doc.RootElement;
                if (r.TryGetProperty("ok", out var ok) && ok.GetBoolean())
                    return (true, r.TryGetProperty("result", out var res) ? res.Clone() : default, "");
                var desc = r.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                return (false, default, Explain((int)resp.StatusCode, desc));
            }
            catch (JsonException) { return (false, default, $"Telegram ответил кодом {(int)resp.StatusCode}"); }
        }
    }

    /// <summary>Ошибки Bot API — понятным языком и с подсказкой, что сделать.</summary>
    public static string Explain(int code, string desc) => code switch
    {
        401 or 404 => "токен не подходит — скопируй его заново у @BotFather",
        403 => "бот не может писать в канал — добавь его в администраторы с правом «Публикация сообщений»",
        429 => "Telegram просит подождать — попробуй через минуту",
        400 when desc.Contains("chat not found", StringComparison.OrdinalIgnoreCase) => "канал не найден — проверь @имя и что бот добавлен в канал",
        400 when desc.Contains("too long", StringComparison.OrdinalIgnoreCase) => "сообщение длиннее 4096 знаков — включи меньше разделов",
        400 when desc.Contains("parse entities", StringComparison.OrdinalIgnoreCase) => "Telegram не разобрал оформление: " + desc,
        _ => desc.Length > 0 ? desc : $"ошибка {code}",
    };

    // ─────────── DPAPI (Windows) ───────────

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr mem);

    static byte[]? Dpapi(byte[] data, bool protect)
    {
        var inBlob = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
        var outBlob = new Blob();
        try
        {
            Marshal.Copy(data, 0, inBlob.Data, data.Length);
            const int UiForbidden = 0x1;
            bool ok = protect
                ? CryptProtectData(ref inBlob, "Kotodama Telegram", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref outBlob);
            if (!ok) return null;
            var res = new byte[outBlob.Size];
            Marshal.Copy(outBlob.Data, res, 0, outBlob.Size);
            return res;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.Data);
            if (outBlob.Data != IntPtr.Zero) LocalFree(outBlob.Data);
        }
    }
}
