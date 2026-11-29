using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>Fake GitHub responses for the update tests. Nothing here touches the network.</summary>
internal static class FakeGitHub
{
    public const string Owner = UpdateService.Owner;
    public const string Repo = UpdateService.Repo;

    public static string DownloadUrl(string tag, string name) =>
        $"https://github.com/{Owner}/{Repo}/releases/download/{tag}/{name}";

    /// <summary>One entry of GET /repos/{owner}/{repo}/releases, shaped like GitHub's response.</summary>
    public static JsonObject Release(
        string tag,
        bool? prerelease = null,
        bool draft = false,
        bool installer = true,
        bool checksum = true,
        string? installerDigest = null,
        long installerSize = 1024,
        Action<JsonArray>? editAssets = null)
    {
        var version = tag.StartsWith('v') ? tag[1..] : tag;
        var isPrerelease = prerelease ?? version.Contains('-', StringComparison.Ordinal);
        var assets = new JsonArray();
        var installerName = $"MetaQuestTrayTool-Setup-{version}.exe";
        if (installer)
        {
            assets.Add(Asset(tag, installerName, installerSize, installerDigest ?? "sha256:" + new string('a', 64)));
        }

        if (checksum)
        {
            assets.Add(Asset(tag, installerName + ".sha256.txt", 101, "sha256:" + new string('b', 64)));
        }

        editAssets?.Invoke(assets);
        return new JsonObject
        {
            ["tag_name"] = tag,
            ["name"] = "Meta Quest Tray Tool " + tag,
            ["draft"] = draft,
            ["prerelease"] = isPrerelease,
            ["html_url"] = $"https://github.com/{Owner}/{Repo}/releases/tag/{tag}",
            ["published_at"] = "2026-11-29T17:45:48Z",
            ["body"] = "## Notes for " + tag,
            ["assets"] = assets
        };
    }

    public static JsonObject Asset(string tag, string name, long size, string? digest) => new()
    {
        ["name"] = name,
        ["state"] = "uploaded",
        ["size"] = size,
        ["digest"] = digest,
        ["browser_download_url"] = DownloadUrl(tag, name)
    };

    public static string List(params JsonObject[] releases)
    {
        var array = new JsonArray();
        foreach (var release in releases)
        {
            array.Add(release);
        }

        return array.ToJsonString();
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK, string? etag = null, bool next = false)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (etag is not null)
        {
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
        }

        if (next)
        {
            response.Headers.TryAddWithoutValidation("Link", $"<https://api.github.com/repositories/1/releases?per_page=100&page=2>; rel=\"next\"");
        }

        return response;
    }

    public static ReleaseCandidate Candidate(string tag) =>
        GitHubReleaseClient.Validate(JsonDocument.Parse(Release(tag).ToJsonString()).RootElement, Owner, Repo, out var reason)
        ?? throw new InvalidOperationException(reason);

    public static GitHubReleaseClient Client(FakeHandler handler, int maxPages = GitHubReleaseClient.DefaultMaxPages, Func<string>? directory = null) =>
        new(new HttpClient(handler), Owner, Repo, TimeSpan.FromSeconds(5), maxPages, (_, _) => Task.CompletedTask, directory);
}

/// <summary>Answers each request from a callback and records what was asked.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public FakeHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond)
        : this((request, count, _) => Task.FromResult(respond(request, count)))
    {
    }

    public List<HttpRequestMessage> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        cancellationToken.ThrowIfCancellationRequested();
        return await respond(request, Requests.Count, cancellationToken).ConfigureAwait(false);
    }
}
