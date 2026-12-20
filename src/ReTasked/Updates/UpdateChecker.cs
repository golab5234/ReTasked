using System.Net.Http;
using System.Text.Json;
using ReTasked.Storage;

namespace ReTasked.Updates;

public sealed record ReleaseNotice(Version Version, string Notes)
{
    public Uri Page => new($"https://github.com/golab5234/ReTasked/releases/tag/v{Version}");
}

/// <summary>Unsigned builds read release metadata only. Never follow URLs supplied by a release.</summary>
public static class UpdateChecker
{
    private const string Releases = "https://api.github.com/repos/golab5234/ReTasked/releases";

    public static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 2 * 1024 * 1024,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ReTasked");
        return client;
    }

    public static async Task<ReleaseNotice?> CheckAsync(HttpClient client, AppSettings settings, Version current,
        DateTimeOffset now, Func<bool> save, CancellationToken cancellationToken)
    {
        var channel = settings.UpdateChannel;
        var last = settings.LastUpdateAttempt;
        // A saved attempt in the future (the clock was wrong once) does not block checks until that date.
        if (channel is not ("stable" or "beta") || (last <= now && now - last < TimeSpan.FromDays(1)))
        {
            return null;
        }

        // Include failures and rate limits in the daily budget, even across a restart.
        settings.LastUpdateAttempt = now;
        if (!save())
        {
            settings.LastUpdateAttempt = last;
            return null;
        }

        var beta = channel == "beta";
        try
        {
            using var response = await client.GetAsync(beta ? Releases : Releases + "/latest", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            using var json = JsonDocument.Parse(bytes);
            var root = json.RootElement;
            if (!beta)
            {
                return Candidate(root, current, false);
            }

            ReleaseNotice? newest = null;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var release in root.EnumerateArray())
                {
                    newest = Candidate(release, newest?.Version ?? current, true) ?? newest;
                }
            }

            return newest;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static ReleaseNotice? Candidate(JsonElement release, Version current, bool beta)
    {
        if (release.ValueKind != JsonValueKind.Object
            || !release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False
            || !release.TryGetProperty("prerelease", out var preview) || !(preview.ValueKind == JsonValueKind.False || beta && preview.ValueKind == JsonValueKind.True)
            || !release.TryGetProperty("tag_name", out var name) || name.GetString() is not { } tag
            || !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var version)
            || version.Build < 0 || version.Revision >= 0 || tag != $"v{version}" || version <= current
            || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var expected = $"ReTasked-{version}-setup-x64.exe";
        if (!assets.EnumerateArray().Any(a => a.TryGetProperty("name", out var asset) && asset.ValueEquals(expected)))
        {
            return null;
        }

        var notes = release.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
        return new ReleaseNotice(version, notes.Length > 8192 ? notes[..8192] + "..." : notes);
    }
}
