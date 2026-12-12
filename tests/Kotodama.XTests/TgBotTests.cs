using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Matsubakira.Services;

namespace Kotodama.Tests;

/// <summary>4.3: публикация через бота — проверка ввода, понятные ошибки, запросы к Bot API (локальный поддельный сервер).</summary>
[Collection("TgBot")] // общий ApiBase и файл настроек — тесты по очереди
public class TgBotTests
{
    const string Token = "123456789:AAH-abcdefghijklmnopqrstuvwxyz_0123456";

    [Theory]
    [InlineData("123456789:AAH-abcdefghijklmnopqrstuvwxyz_0123456", true)]
    [InlineData(" 123456789:AAH-abcdefghijklmnopqrstuvwxyz_0123456 ", true)]
    [InlineData("123:short", false)]
    [InlineData("bot123456789:AAH-abcdefghijklmnopqrstuvwxyz", false)]
    [InlineData("", false)]
    public void TokenFormat(string t, bool ok) => Assert.Equal(ok, TgBot.ValidToken(t));

    [Theory]
    [InlineData("@my_channel", "@my_channel")]
    [InlineData("my_channel", "@my_channel")]
    [InlineData("https://t.me/my_channel", "@my_channel")]
    [InlineData("t.me/my_channel/", "@my_channel")]
    [InlineData("-1001234567890", "-1001234567890")]
    [InlineData("@abc", null)]
    [InlineData("канал", null)]
    [InlineData("https://t.me/+invite", null)]
    public void ChatFormat(string c, string? expected) => Assert.Equal(expected, TgBot.NormalizeChat(c));

    [Fact]
    public void ErrorsAreExplained()
    {
        Assert.Contains("BotFather", TgBot.Explain(401, "Unauthorized"));
        Assert.Contains("администратор", TgBot.Explain(403, "Forbidden: bot is not a member"));
        Assert.Contains("не найден", TgBot.Explain(400, "Bad Request: chat not found"));
        Assert.Contains("подождать", TgBot.Explain(429, "Too Many Requests"));
    }

    [Fact]
    public void ConfigRoundTripKeepsTokenOutOfProgress()
    {
        try
        {
            TgBot.Save(new TgBot.Config(Token, "@my_channel", true));
            var file = File.ReadAllText(Path.Combine(ProgressStore.Folder, "telegram.json"));
            if (OperatingSystem.IsWindows()) Assert.DoesNotContain(Token, file); // зашифрован DPAPI
            Assert.DoesNotContain(Token, Encoding.UTF8.GetString(ProgressStore.Serialize()));
            Assert.True(TgBot.Configured);
            Assert.Equal(Token, TgBot.Current!.Token);
            Assert.True(TgBot.Current!.Silent);
        }
        finally { TgBot.Forget(); }
        Assert.False(TgBot.Configured);
    }

    /// <summary>Поддельный Bot API: отвечает по методу, запоминает тела запросов.</summary>
    sealed class FakeApi : IDisposable
    {
        readonly HttpListener _l = new();
        public readonly List<(string method, JsonElement body)> Calls = new();
        public string LastForm = "";
        public Func<string, (int code, string json)> Reply = _ => (200, "{\"ok\":true,\"result\":{}}");
        public string Base { get; }

        public FakeApi()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            Base = $"http://127.0.0.1:{port}";
            _l.Prefixes.Add(Base + "/");
            _l.Start();
            _ = Loop();
        }

        async Task Loop()
        {
            while (_l.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _l.GetContextAsync(); } catch { return; }
                var method = ctx.Request.Url!.AbsolutePath.Split('/').Last();
                using (var sr = new StreamReader(ctx.Request.InputStream))
                {
                    var raw = sr.ReadToEnd();
                    // sendPhoto приходит формой multipart, остальное — JSON
                    var body = ctx.Request.ContentType?.StartsWith("application/json") == true ? JsonDocument.Parse(raw).RootElement.Clone() : default;
                    lock (Calls) Calls.Add((method, body));
                    if (method is "sendPhoto" or "sendMediaGroup") LastForm = raw;
                }
                var (code, json) = Reply(method);
                ctx.Response.StatusCode = code;
                var b = Encoding.UTF8.GetBytes(json);
                await ctx.Response.OutputStream.WriteAsync(b);
                ctx.Response.Close();
            }
        }

        public void Dispose() { _l.Stop(); _l.Close(); }
    }

    static async Task<T> WithApi<T>(FakeApi api, Func<Task<T>> f)
    {
        var old = TgBot.ApiBase;
        TgBot.ApiBase = api.Base;
        try { return await f(); } finally { TgBot.ApiBase = old; }
    }

    [Fact]
    public async Task SendsHtmlToChannelInOrder()
    {
        using var api = new FakeApi();
        var cfg = new TgBot.Config(Token, "@my_channel", true);
        var r = await WithApi(api, () => TgBot.SendAsync(cfg, new[] { "<b>один</b>", "два" }));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(2, api.Calls.Count);
        Assert.All(api.Calls, c => Assert.Equal("sendMessage", c.method));
        Assert.Equal("@my_channel", api.Calls[0].body.GetProperty("chat_id").GetString());
        Assert.Equal("HTML", api.Calls[0].body.GetProperty("parse_mode").GetString());
        Assert.Equal("<b>один</b>", api.Calls[0].body.GetProperty("text").GetString());
        Assert.Equal("два", api.Calls[1].body.GetProperty("text").GetString());
        Assert.True(api.Calls[0].body.GetProperty("disable_notification").GetBoolean());
    }

    [Fact]
    public async Task CoverGoesFirstAsPhoto()
    {
        using var api = new FakeApi();
        var r = await WithApi(api, () => TgBot.SendAsync(new TgBot.Config(Token, "@my_channel", false), new[] { "текст" }, default, new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(new[] { "sendPhoto", "sendMessage" }, api.Calls.Select(c => c.method));
        Assert.Contains("@my_channel", api.LastForm);
        Assert.Contains("cover.png", api.LastForm);
    }

    [Fact]
    public async Task CoverAndWordsTableGoAsOneAlbum()
    {
        using var api = new FakeApi();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var r = await WithApi(api, () => TgBot.SendAsync(new TgBot.Config(Token, "@my_channel", false), new[] { "текст" }, default, png, new[] { png, png }));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(new[] { "sendMediaGroup", "sendMessage" }, api.Calls.Select(c => c.method));
        Assert.Contains("attach://p0", api.LastForm);
        Assert.Contains("attach://p2", api.LastForm);
    }

    [Fact]
    public async Task WordsTableAloneIsPublishedWithoutText()
    {
        using var api = new FakeApi();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var r = await WithApi(api, () => TgBot.SendPhotosAsync(new TgBot.Config(Token, "@my_channel", false), new[] { png }));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(new[] { "sendPhoto" }, api.Calls.Select(c => c.method));
    }

    [Fact]
    public async Task QuizIsSentAsTelegramQuizPoll()
    {
        using var api = new FakeApi();
        var q = new TgRubric.QuizPoll("Как переводится 水?", new[] { "огонь", "вода", "дерево" }, 1, "水 — mizu — вода");
        var r = await WithApi(api, () => TgBot.SendQuizAsync(new TgBot.Config(Token, "@my_channel", false), q));
        Assert.True(r.Ok, r.Message);
        var b = api.Calls.Single().body;
        Assert.Equal("sendPoll", api.Calls.Single().method);
        Assert.Equal("quiz", b.GetProperty("type").GetString());
        Assert.Equal(1, b.GetProperty("correct_option_id").GetInt32());
        Assert.True(b.GetProperty("is_anonymous").GetBoolean());
        Assert.Equal("вода", b.GetProperty("options")[1].GetProperty("text").GetString());
    }

    [Fact]
    public void AutoPostIsDueOncePerDayAfterTime()
    {
        var c = new TgBot.Config(Token, "@my_channel", false, "10:00", "");
        Assert.False(Matsubakira.Views.TgAuto.Due(c, new DateTime(2026, 12, 10, 9, 59, 0)));
        Assert.True(Matsubakira.Views.TgAuto.Due(c, new DateTime(2026, 12, 10, 10, 0, 0)));
        Assert.False(Matsubakira.Views.TgAuto.Due(c with { AutoLast = "2026-12-10" }, new DateTime(2026, 12, 10, 18, 0, 0)));
        Assert.True(Matsubakira.Views.TgAuto.Due(c with { AutoLast = "2026-12-09" }, new DateTime(2026, 12, 10, 18, 0, 0)));
        Assert.False(Matsubakira.Views.TgAuto.Due(c with { AutoTime = "" }, new DateTime(2026, 12, 10, 18, 0, 0)));
    }

    [Fact]
    public void AutoSettingsSurviveSaveAndNextUnitSkipsPublished()
    {
        try
        {
            TgBot.Save(new TgBot.Config(Token, "@my_channel", false, "18:00", "2026-12-09"));
            TgBot.Reload(); // из файла, а не из памяти
            Assert.Equal(Token, TgBot.Current!.Token);
            Assert.Equal("18:00", TgBot.Current!.AutoTime);
            Assert.Equal("2026-12-09", TgBot.Current!.AutoLast);
        }
        finally { TgBot.Forget(); }
        var saved = ProgressStore.P.TgPublished.ToList();
        try
        {
            ProgressStore.P.TgPublished.Clear();
            Assert.Equal(Db.Course[0], Matsubakira.Views.TgAuto.NextUnit);
            ProgressStore.P.TgPublished.Add(Db.Course[0].Id);
            Assert.Equal(Db.Course[1], Matsubakira.Views.TgAuto.NextUnit);
        }
        finally { ProgressStore.P.TgPublished.Clear(); foreach (var id in saved) ProgressStore.P.TgPublished.Add(id); }
    }

    [Fact]
    public void CoverGlyphAndTopicsForEveryUnit()
    {
        foreach (var u in Db.Course)
        {
            var g = Matsubakira.Views.TgCover.Glyph(u);
            Assert.Single(g);
            var topics = Matsubakira.Views.TgCover.Topics(u);
            Assert.InRange(topics.Count, 1, 4);
            Assert.All(topics, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        }
        Assert.NotEqual(Matsubakira.Views.TgCover.LevelColor("N5"), Matsubakira.Views.TgCover.LevelColor("N1"));
    }

    [Fact]
    public async Task ForbiddenIsReportedAndStopsSending()
    {
        using var api = new FakeApi { Reply = _ => (403, "{\"ok\":false,\"error_code\":403,\"description\":\"Forbidden: bot is not a member of the channel chat\"}") };
        var r = await WithApi(api, () => TgBot.SendAsync(new TgBot.Config(Token, "@my_channel", false), new[] { "a", "b" }));
        Assert.False(r.Ok);
        Assert.Contains("администратор", r.Message);
        Assert.Single(api.Calls);
    }

    [Fact]
    public async Task CheckNamesBotAndChannel()
    {
        using var api = new FakeApi
        {
            Reply = m => m == "getMe" ? (200, "{\"ok\":true,\"result\":{\"username\":\"kotodama_bot\"}}")
                                      : (200, "{\"ok\":true,\"result\":{\"title\":\"Японский каждый день\"}}"),
        };
        var r = await WithApi(api, () => TgBot.CheckAsync(new TgBot.Config(Token, "@my_channel", false)));
        Assert.True(r.Ok);
        Assert.Contains("@kotodama_bot", r.Message);
        Assert.Contains("Японский каждый день", r.Message);
    }

    [Fact]
    public async Task NoNetworkBlocksPublishing()
    {
        var saved = ProgressStore.P.NoNetwork;
        try
        {
            ProgressStore.P.NoNetwork = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => TgBot.SendAsync(new TgBot.Config(Token, "@my_channel", false), new[] { "x" }));
        }
        finally { ProgressStore.P.NoNetwork = saved; }
    }

    [Fact]
    public void EveryUnitRendersValidHtmlForBot()
    {
        // в HTML-режиме Bot API падает на незакрытых и неизвестных тегах — проверяем то, что реально уйдёт
        foreach (var u in Db.Course)
            foreach (var part in TgPost.Render(u, new TgPostOptions { Format = "html", MaxItems = 20 }))
            {
                var tags = System.Text.RegularExpressions.Regex.Matches(part, "</?([a-z-]+)>").Select(m => m.Groups[1].Value).Distinct();
                Assert.All(tags, t => Assert.Contains(t, new[] { "b", "i", "tg-spoiler", "code" }));
            }
    }
}
