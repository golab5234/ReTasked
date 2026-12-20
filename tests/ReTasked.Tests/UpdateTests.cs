using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using ReTasked.Storage;
using ReTasked.Updates;
using Xunit;

namespace ReTasked.Tests;

public sealed class UpdateTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(10);
    private static readonly Version Current = new(0, 2, 0, 0);

    private sealed class Channel(string body, int status = 200) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) });
        }
    }

    private static string Release(string tag, bool preview = false, string? asset = null, bool draft = false) =>
        JsonSerializer.Serialize(new
        {
            tag_name = tag, prerelease = preview, draft, body = "Changes", html_url = "https://example.invalid/",
            assets = new[] { new { name = asset ?? $"ReTasked-{tag[1..]}-setup-x64.exe", browser_download_url = "https://example.invalid/file" } },
        });

    [Theory]
    [InlineData("v0.1.9", null)]
    [InlineData("v0.2.0", null)]
    [InlineData("v1.0.0/../other", null)]
    [InlineData("v1.0.0", "ReTasked-1.0.0-portable-x64.zip")]
    [InlineData("v1.0.0", "ReTasked-0.1.2-setup-x64.exe")]
    public async Task M2_004_Invalid_or_older_release_is_not_offered(string tag, string? asset)
    {
        using var client = new HttpClient(new Channel(Release(tag, asset: asset)));
        Assert.Null(await Check(client, new AppSettings { UpdateChannel = "stable" }));
    }

    [Theory]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(302)]
    [InlineData(200)]
    public async Task M2_004_Rate_limit_redirect_and_invalid_json_fail_quietly(int status)
    {
        var channel = new Channel("invalid", status);
        using var client = new HttpClient(channel);
        var settings = new AppSettings { UpdateChannel = "stable" };
        Assert.Null(await Check(client, settings));
        Assert.Null(await Check(client, settings));
        Assert.Single(channel.Requests);
    }

    [Fact]
    public async Task M2_004_Unsigned_client_only_offers_the_project_page_and_never_fetches_an_installer()
    {
        var channel = new Channel(Release("v1.2.3"));
        using var client = new HttpClient(channel);
        var notice = await Check(client, new AppSettings { UpdateChannel = "stable" });
        Assert.NotNull(notice);
        Assert.Equal("Changes", notice.Notes);
        Assert.Equal("https://github.com/golab5234/ReTasked/releases/tag/v1.2.3", notice.Page.AbsoluteUri);
        Assert.Equal("https://api.github.com/repos/golab5234/ReTasked/releases/latest", Assert.Single(channel.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task M2_009_Stable_skips_previews_beta_takes_the_newest_published_version()
    {
        var preview = Release("v1.10.0", true);
        using var stable = new HttpClient(new Channel(preview));
        Assert.Null(await Check(stable, new AppSettings { UpdateChannel = "stable" }));
        var channel = new Channel($"[{Release("v2.0.0", draft: true)},{preview},{Release("v1.9.9")}]");
        using var beta = new HttpClient(channel);
        var notice = await Check(beta, new AppSettings { UpdateChannel = "beta" });
        Assert.Equal("1.10.0", notice?.Version.ToString());
        Assert.Equal("https://api.github.com/repos/golab5234/ReTasked/releases", Assert.Single(channel.Requests).AbsoluteUri);
    }

    [Fact]
    public void M2_009_Installer_choice_only_seeds_the_initial_setting()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{}");
            var settings = AppSettings.Load(path, installerOptIn: true);
            Assert.Equal("stable", settings.UpdateChannel);
            settings.UpdateChannel = "off";
            settings.Save(path);
            Assert.Equal("off", AppSettings.Load(path, installerOptIn: true).UpdateChannel);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task M2_009_Off_by_default_and_one_attempt_per_day_across_restarts_and_channel_changes()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"schemaVersion":1,"barLabels":true}""");
            var settings = AppSettings.Load(path);
            Assert.True(settings.BarLabels);
            var channel = new Channel(Release("v1.0.0"));
            using var client = new HttpClient(channel);
            Assert.Null(await Check(client, settings));
            settings.UpdateChannel = "stable";
            Assert.Null(await UpdateChecker.CheckAsync(client, settings, Current, Now, () => false, TestContext.Current.CancellationToken));
            Assert.Empty(channel.Requests);
            Assert.NotNull(await Check(client, settings));
            settings.Save(path);
            var again = AppSettings.Load(path);
            Assert.Equal("stable", again.UpdateChannel);
            again.UpdateChannel = "beta";
            Assert.Null(await Check(client, again, 23));
            Assert.Single(channel.Requests);
            await Check(client, again, 24);
            Assert.Equal(2, channel.Requests.Count);
            again.UpdateChannel = "off";
            await Check(client, again, 48);
            Assert.Equal(2, channel.Requests.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task M2_039_A_last_check_date_in_the_future_does_not_stop_update_checks()
    {
        // The clock was wrong once (or the settings came from another PC): the saved attempt is a month ahead.
        var settings = new AppSettings { UpdateChannel = "stable", LastUpdateAttempt = Now.AddDays(30) };
        var channel = new Channel(Release("v1.0.0"));
        using var client = new HttpClient(channel);
        await Check(client, settings);
        Assert.Single(channel.Requests);
        Assert.Equal(Now, settings.LastUpdateAttempt);
    }

    private static Task<ReleaseNotice?> Check(HttpClient client, AppSettings settings, int hours = 0) =>
        UpdateChecker.CheckAsync(client, settings, Current, Now.AddHours(hours), () => true, TestContext.Current.CancellationToken);
}
