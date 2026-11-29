using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Release discovery against fake GitHub responses: /releases (not /releases/latest, which never returns a
/// prerelease), conservative validation of every entry, pagination, conditional requests, rate limits, retries,
/// timeouts and cancellation. A failure is never reported as "no update".
/// </summary>
public class GitHubReleaseDiscoveryTests
{
    private static ReleaseCandidate? Validate(JsonObject release, out string? reason) =>
        GitHubReleaseClient.Validate(JsonDocument.Parse(release.ToJsonString()).RootElement, FakeGitHub.Owner, FakeGitHub.Repo, out reason);

    [Theory]
    [InlineData("v1.2.2", ReleaseChannel.Stable)]
    [InlineData("v1.3.0-beta.1", ReleaseChannel.Beta)]
    [InlineData("v1.3.0-experimental.10", ReleaseChannel.Experimental)]
    public void AWellFormedReleaseOfEachChannelIsAccepted(string tag, ReleaseChannel channel)
    {
        var candidate = Validate(FakeGitHub.Release(tag), out var reason);
        Assert.Null(reason);
        Assert.NotNull(candidate);
        Assert.Equal(channel, candidate!.Channel);
        Assert.Equal(tag, candidate.Tag);
        Assert.Equal(new Uri(FakeGitHub.DownloadUrl(tag, candidate.Version.InstallerFileName)), candidate.Installer.DownloadUrl);
        Assert.Equal(candidate.Version.ChecksumFileName, candidate.Checksum.Name);
        Assert.Equal(new string('a', 64), candidate.Installer.GitHubSha256);
        Assert.Equal($"https://github.com/{FakeGitHub.Owner}/{FakeGitHub.Repo}/releases/tag/{tag}", candidate.HtmlUrl?.AbsoluteUri);
    }

    [Fact]
    public void DraftsAreExcluded()
    {
        Assert.Null(Validate(FakeGitHub.Release("v1.3.0", draft: true), out var reason));
        Assert.Equal("draft release", reason);
    }

    [Theory]
    [InlineData("v1.3.0-experimental.1", false, "Experimental tag is not marked as a GitHub prerelease")]
    [InlineData("v1.3.0-beta.1", false, "Beta tag is not marked as a GitHub prerelease")]
    [InlineData("v1.3.0", true, "Stable tag is marked as a GitHub prerelease")]
    public void PrereleaseMetadataMustMatchTheTag(string tag, bool prerelease, string expected)
    {
        // An Experimental tag published as a normal (Stable-looking) release is not offered to anyone.
        Assert.Null(Validate(FakeGitHub.Release(tag, prerelease: prerelease), out var reason));
        Assert.Equal(expected, reason);
    }

    [Fact]
    public void TheHistoricalBetaOneReleaseIsExcludedBecauseItWasNotMarkedPrerelease()
    {
        // v1.2.0-beta.1 was published as a normal release (prerelease: false). It is older than v1.2.1 anyway.
        Assert.Null(Validate(FakeGitHub.Release("v1.2.0-beta.1", prerelease: false), out _));
    }

    [Theory]
    [InlineData("v1.3.0-rc.1")]
    [InlineData("v1.3.0-alpha.2")]
    [InlineData("1.3.0")]
    [InlineData("V1.3.0")]
    [InlineData("v1.3")]
    [InlineData("v1.3.0-Beta.1")]
    [InlineData(" v1.3.0")]
    [InlineData("nightly")]
    public void UnsupportedTagsNeverEnterAChannel(string tag)
    {
        var release = FakeGitHub.Release("v1.3.0");
        release["tag_name"] = tag;
        Assert.Null(Validate(release, out var reason));
        Assert.StartsWith("unsupported tag", reason);
    }

    [Fact]
    public void TheChannelComesFromTheTagNotTheTitleOrNotes()
    {
        var release = FakeGitHub.Release("v1.3.0-experimental.1");
        release["name"] = "Meta Quest Tray Tool v1.3.0 — Stable";
        release["body"] = "This is the stable release.";
        Assert.Equal(ReleaseChannel.Experimental, Validate(release, out _)?.Channel);
    }

    [Theory]
    [InlineData("missing installer")]
    [InlineData("missing checksum")]
    [InlineData("arm64 only")]
    [InlineData("zip only")]
    [InlineData("other repository")]
    [InlineData("other tag")]
    [InlineData("http")]
    [InlineData("query")]
    [InlineData("case mismatch")]
    [InlineData("duplicate")]
    [InlineData("not uploaded")]
    [InlineData("zero size")]
    [InlineData("huge")]
    [InlineData("bad digest")]
    [InlineData("checksum too large")]
    public void IncorrectOrUnsupportedAssetsAreExcluded(string problem)
    {
        const string tag = "v1.3.0";
        const string name = "MetaQuestTrayTool-Setup-1.3.0.exe";
        JsonObject release = problem switch
        {
            "missing installer" => FakeGitHub.Release(tag, installer: false),
            "missing checksum" => FakeGitHub.Release(tag, checksum: false),
            "arm64 only" => FakeGitHub.Release(tag, installer: false, editAssets: a => a.Add(FakeGitHub.Asset(tag, "MetaQuestTrayTool-Setup-1.3.0-arm64.exe", 1024, null))),
            "zip only" => FakeGitHub.Release(tag, installer: false, editAssets: a => a.Add(FakeGitHub.Asset(tag, "MetaQuestTrayTool-1.3.0-portable.zip", 1024, null))),
            "zero size" => FakeGitHub.Release(tag, installerSize: 0),
            "huge" => FakeGitHub.Release(tag, installerSize: GitHubReleaseClient.MaxInstallerBytes + 1),
            "bad digest" => FakeGitHub.Release(tag, installerDigest: "md5:abc"),
            _ => FakeGitHub.Release(tag, editAssets: assets =>
            {
                var installer = (JsonObject)assets[0]!;
                switch (problem)
                {
                    case "other repository":
                        installer["browser_download_url"] = $"https://github.com/someone/fork/releases/download/{tag}/{name}";
                        break;
                    case "other tag":
                        installer["browser_download_url"] = FakeGitHub.DownloadUrl("v1.2.2", name);
                        break;
                    case "http":
                        installer["browser_download_url"] = "http" + FakeGitHub.DownloadUrl(tag, name)[5..];
                        break;
                    case "query":
                        installer["browser_download_url"] = FakeGitHub.DownloadUrl(tag, name) + "?x=1";
                        break;
                    case "case mismatch":
                        installer["name"] = name.ToLowerInvariant();
                        installer["browser_download_url"] = FakeGitHub.DownloadUrl(tag, name.ToLowerInvariant());
                        break;
                    case "duplicate":
                        assets.Add(FakeGitHub.Asset(tag, name, 1024, null));
                        break;
                    case "not uploaded":
                        installer["state"] = "starter";
                        break;
                    case "checksum too large":
                        ((JsonObject)assets[1]!)["size"] = GitHubReleaseClient.MaxChecksumBytes + 1;
                        break;
                }
            })
        };

        Assert.Null(Validate(release, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void AMissingGitHubDigestIsAllowedBecauseTheChecksumFileIsRequired()
    {
        var release = FakeGitHub.Release("v1.3.0", editAssets: assets => ((JsonObject)assets[0]!).Remove("digest"));
        var candidate = Validate(release, out _);
        Assert.NotNull(candidate);
        Assert.Null(candidate!.Installer.GitHubSha256);
    }

    [Fact]
    public void MissingFlagsAreRefused()
    {
        var noDraft = FakeGitHub.Release("v1.3.0");
        noDraft.Remove("draft");
        Assert.Null(Validate(noDraft, out var draftReason));
        Assert.Equal("draft flag missing", draftReason);

        var noPrerelease = FakeGitHub.Release("v1.3.0");
        noPrerelease["prerelease"] = "false";
        Assert.Null(Validate(noPrerelease, out var preReason));
        Assert.Equal("prerelease flag missing", preReason);
    }

    [Fact]
    public async Task DiscoveryReadsTheReleaseListAndReportsRejections()
    {
        var handler = new FakeHandler((request, _) => FakeGitHub.Json(FakeGitHub.List(
            FakeGitHub.Release("v1.3.0-experimental.1"),
            FakeGitHub.Release("v1.3.0-beta.1"),
            FakeGitHub.Release("v1.3.0-beta.2", draft: true),
            FakeGitHub.Release("v1.2.2"),
            FakeGitHub.Release("v1.2.0-beta.1", prerelease: false))));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);

        Assert.True(result.Succeeded);
        Assert.Equal(5, result.ReleasesRead);
        Assert.Equal(["v1.3.0-experimental.1", "v1.3.0-beta.1", "v1.2.2"], result.Releases.Select(r => r.Tag));
        Assert.Equal(2, result.Rejected.Count);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"https://api.github.com/repos/{FakeGitHub.Owner}/{FakeGitHub.Repo}/releases?per_page=100&page=1", request.RequestUri!.AbsoluteUri);
        Assert.DoesNotContain("/latest", request.RequestUri.AbsolutePath, StringComparison.Ordinal);
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task EmptyListsSucceedWithNothingToOffer()
    {
        var handler = new FakeHandler((_, _) => FakeGitHub.Json("[]"));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);
        Assert.True(result.Succeeded);
        Assert.Empty(result.Releases);
        Assert.Equal(UpdateDecisionKind.NoEligibleRelease,
            UpdateSelector.Decide(InstalledBuild.FromInformationalVersion("1.2.2"), ReleaseChannel.Stable, result.Releases).Kind);
    }

    [Fact]
    public async Task PaginationFollowsGitHubsNextPageUpToTheLimit()
    {
        var handler = new FakeHandler((request, count) => count switch
        {
            1 => FakeGitHub.Json(FakeGitHub.List(FakeGitHub.Release("v1.3.0-experimental.3")), next: true),
            2 => FakeGitHub.Json(FakeGitHub.List(FakeGitHub.Release("v1.2.2")), next: true),
            _ => FakeGitHub.Json(FakeGitHub.List(FakeGitHub.Release("v1.2.1")), next: true)
        });
        var result = await FakeGitHub.Client(handler, maxPages: 3).DiscoverAsync(supportedPlatform: true);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.PagesRead);
        Assert.True(result.Truncated);
        Assert.Equal(["page=1", "page=2", "page=3"], handler.Requests.Select(r => r.RequestUri!.Query.Split('&')[1]));
        // The Link header is only a signal: the next page URL is built here, never taken from the response.
        Assert.All(handler.Requests, r => Assert.StartsWith($"https://api.github.com/repos/{FakeGitHub.Owner}/{FakeGitHub.Repo}/releases?", r.RequestUri!.AbsoluteUri));
        var stable = UpdateSelector.Decide(InstalledBuild.FromInformationalVersion("1.2.1"), ReleaseChannel.Stable, result.Releases);
        Assert.Equal("v1.2.2", stable.Offer?.Tag); // found on page 2
    }

    [Fact]
    public async Task ARepeatedCheckIsAConditionalRequestAndA304ReusesTheLastList()
    {
        var handler = new FakeHandler((request, count) =>
        {
            if (count == 1)
            {
                return FakeGitHub.Json(FakeGitHub.List(FakeGitHub.Release("v1.2.2")), etag: "\"abc\"");
            }

            Assert.Equal("\"abc\"", request.Headers.IfNoneMatch.Single().ToString());
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });
        var client = FakeGitHub.Client(handler);
        var first = await client.DiscoverAsync(supportedPlatform: true);
        var second = await client.DiscoverAsync(supportedPlatform: true);

        Assert.False(first.UsedCachedPages);
        Assert.True(second.UsedCachedPages);
        Assert.Equal("v1.2.2", Assert.Single(second.Releases).Tag);
    }

    [Theory]
    [InlineData(403, true)]
    [InlineData(429, false)]
    public async Task RateLimitsAreReportedAsAFailureWithTheResetTime(int status, bool useHeaders)
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(20);
        var handler = new FakeHandler((_, _) =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("{\"message\":\"API rate limit exceeded\"}") };
            if (useHeaders)
            {
                response.Headers.TryAddWithoutValidation("x-ratelimit-remaining", "0");
                response.Headers.TryAddWithoutValidation("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(20));
            }

            return response;
        });
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);

        Assert.False(result.Succeeded);
        Assert.Equal(ReleaseDiscoveryStatus.RateLimited, result.Status);
        Assert.Contains("rate limit", result.Error);
        Assert.NotNull(result.RateLimitResetUtc);
        Assert.InRange(result.RateLimitResetUtc!.Value, reset.AddMinutes(-2), reset.AddMinutes(2));
        Assert.Single(handler.Requests); // no retry against a rate limit
    }

    [Fact]
    public async Task AForbiddenResponseWithoutRateLimitHeadersIsAnHttpError()
    {
        var handler = new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Forbidden));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);
        Assert.Equal(ReleaseDiscoveryStatus.HttpError, result.Status);
        Assert.Contains("403", result.Error);
    }

    [Fact]
    public async Task NetworkFailuresAreRetriedAndThenReportedNotTreatedAsUpToDate()
    {
        var handler = new FakeHandler((Func<HttpRequestMessage, int, HttpResponseMessage>)((_, _) => throw new HttpRequestException("No such host is known.")));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);

        Assert.False(result.Succeeded);
        Assert.Equal(ReleaseDiscoveryStatus.NetworkError, result.Status);
        Assert.Contains("No such host", result.Error);
        Assert.Equal(GitHubReleaseClient.MaxAttempts, handler.Requests.Count);
        Assert.Empty(result.Releases);
    }

    [Fact]
    public async Task ATransientServerErrorIsRetriedOnce()
    {
        var handler = new FakeHandler((_, count) => count == 1
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : FakeGitHub.Json(FakeGitHub.List(FakeGitHub.Release("v1.2.2"))));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);
        Assert.True(result.Succeeded);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task ATimeoutIsANetworkErrorNotACancellation()
    {
        var handler = new FakeHandler(async (_, _, token) =>
        {
            // GitHub never answers; the client's own per-request timeout cancels the wait.
            await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new GitHubReleaseClient(new HttpClient(handler), FakeGitHub.Owner, FakeGitHub.Repo, TimeSpan.FromMilliseconds(50), delay: (_, _) => Task.CompletedTask);
        var result = await client.DiscoverAsync(supportedPlatform: true);

        Assert.Equal(ReleaseDiscoveryStatus.NetworkError, result.Status);
        Assert.Contains("did not answer", result.Error);
    }

    [Fact]
    public async Task CancellationByTheCallerIsPropagated()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var handler = new FakeHandler((_, _) => FakeGitHub.Json("[]"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FakeGitHub.Client(handler).DiscoverAsync(cancel.Token, supportedPlatform: true));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"message\":\"Not Found\"}")]
    [InlineData("[{\"tag_name\":")]
    public async Task MalformedResponsesAreReportedAsFailures(string body)
    {
        var handler = new FakeHandler((_, _) => FakeGitHub.Json(body));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);
        Assert.Equal(ReleaseDiscoveryStatus.MalformedResponse, result.Status);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task NonObjectEntriesAreSkippedNotFatal()
    {
        var handler = new FakeHandler((_, _) => FakeGitHub.Json("[1, \"x\", null, " + FakeGitHub.Release("v1.2.2").ToJsonString() + "]"));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);
        Assert.True(result.Succeeded);
        Assert.Single(result.Releases);
        Assert.Equal(3, result.Rejected.Count);
    }

    [Fact]
    public async Task UnsupportedPlatformsAreRefusedWithoutARequest()
    {
        var handler = new FakeHandler((_, _) => FakeGitHub.Json("[]"));
        var result = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: false);
        Assert.Equal(ReleaseDiscoveryStatus.UnsupportedPlatform, result.Status);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task DiagnosticsSummarizePollingAndKeepRejectionReasonsForSupport()
    {
        var handler = new FakeHandler((_, _) => FakeGitHub.Json(FakeGitHub.List(
            FakeGitHub.Release("v1.3.0-beta.1"),
            FakeGitHub.Release("v1.3.0-experimental.1", prerelease: false),
            FakeGitHub.Release("v1.2.2"))));
        var discovery = await FakeGitHub.Client(handler).DiscoverAsync(supportedPlatform: true);
        var installed = InstalledBuild.FromInformationalVersion("1.2.2");
        var decision = UpdateSelector.Decide(installed, ReleaseChannel.Beta, discovery.Releases);
        var diagnostics = UpdateCheckDiagnostics.From(DateTimeOffset.UtcNow, installed, ReleaseChannel.Beta, discovery, decision);

        var line = diagnostics.DescribeOneLine();
        Assert.Contains("channel Beta", line);
        Assert.Contains("3 release(s) read", line);
        Assert.Contains("UpdateAvailable → v1.3.0-beta.1 (Beta)", line);
        Assert.DoesNotContain("not marked", line); // polling logs counts, not per-release detail

        var full = diagnostics.Describe();
        Assert.Contains("Installed build: v1.2.2 Stable", full);
        Assert.Contains("Selected update channel: Beta", full);
        Assert.Contains("skipped v1.3.0-experimental.1: Experimental tag is not marked as a GitHub prerelease", full);
        Assert.Contains("newest eligible is newer than the installed build", full);
        Assert.DoesNotContain("token", full, StringComparison.OrdinalIgnoreCase);

        var failed = UpdateCheckDiagnostics.From(DateTimeOffset.UtcNow, installed, ReleaseChannel.Stable,
            ReleaseDiscoveryResult.Failed(ReleaseDiscoveryStatus.RateLimited, "GitHub's API rate limit for this network was reached", DateTimeOffset.UtcNow), null);
        Assert.Contains("CheckFailed:RateLimited", failed.DescribeOneLine());
        Assert.Contains("GitHub rate limit resets", failed.Describe());
    }
}
