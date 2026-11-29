using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>
/// Reads this repository's published GitHub releases and downloads a validated installer.
/// <para>
/// GitHub's <c>/releases/latest</c> endpoint only ever returns the newest non-prerelease, so it cannot find Beta or
/// Experimental builds. This client reads <c>/releases</c> (newest first, 100 per page, at most
/// <see cref="MaxPages"/> pages, continuing only while GitHub reports another page) and validates every entry with
/// <see cref="Validate"/>. It never follows a URL taken from a response header, never sends credentials, and keeps
/// an in-memory ETag per page so a repeated check is a conditional request (a 304 does not count against GitHub's
/// rate limit).
/// </para>
/// </summary>
public sealed class GitHubReleaseClient
{
    public const int PerPage = 100;
    public const int DefaultMaxPages = 3;
    public const long MaxInstallerBytes = 300_000_000;
    public const long MaxChecksumBytes = 4096;
    internal const int MaxResponseBytes = 8 * 1024 * 1024;
    internal const int MaxNotesLength = 20_000;
    internal const int MaxAttempts = 3;

    private readonly HttpClient _http;
    private readonly string _owner;
    private readonly string _repo;
    private readonly TimeSpan _apiTimeout;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<string> _createDownloadDirectory;
    private readonly ConcurrentDictionary<string, CachedPage> _pageCache = new(StringComparer.Ordinal);

    public GitHubReleaseClient(
        HttpClient http,
        string owner,
        string repo,
        TimeSpan? apiTimeout = null,
        int maxPages = DefaultMaxPages,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<string>? createDownloadDirectory = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _owner = owner;
        _repo = repo;
        _apiTimeout = apiTimeout ?? TimeSpan.FromSeconds(30);
        MaxPages = Math.Clamp(maxPages, 1, 10);
        _delay = delay ?? ((wait, token) => Task.Delay(wait, token));
        _createDownloadDirectory = createDownloadDirectory ?? InstallerIntegrity.CreatePrivateDirectory;
    }

    public int MaxPages { get; }

    /// <summary>Whether this Windows can run the x64 installer (64-bit Windows, including Arm64 with x64 emulation).</summary>
    public static bool IsSupportedPlatform => Environment.Is64BitOperatingSystem;

    internal Uri PageUri(int page) => new(string.Create(
        CultureInfo.InvariantCulture,
        $"https://api.github.com/repos/{_owner}/{_repo}/releases?per_page={PerPage}&page={page}"));

    public async Task<ReleaseDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default, bool? supportedPlatform = null)
    {
        if (!(supportedPlatform ?? IsSupportedPlatform))
        {
            return ReleaseDiscoveryResult.Failed(
                ReleaseDiscoveryStatus.UnsupportedPlatform,
                "Meta Quest Tray Tool installers are for 64-bit Windows only, so no update can be offered on this PC.");
        }

        var valid = new List<ReleaseCandidate>();
        var rejected = new List<RejectedRelease>();
        var read = 0;
        var pages = 0;
        var usedCache = false;
        var truncated = false;
        for (var page = 1; page <= MaxPages; page++)
        {
            var fetched = await GetPageAsync(PageUri(page), cancellationToken).ConfigureAwait(false);
            if (fetched.Failure is not null)
            {
                return fetched.Failure;
            }

            pages++;
            usedCache |= fetched.FromCache;
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(fetched.Body!, new JsonDocumentOptions { MaxDepth = 32 });
            }
            catch (JsonException ex)
            {
                return ReleaseDiscoveryResult.Failed(
                    ReleaseDiscoveryStatus.MalformedResponse,
                    "GitHub returned a release list that is not valid JSON (" + Shorten(ex.Message) + ").");
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return ReleaseDiscoveryResult.Failed(
                        ReleaseDiscoveryStatus.MalformedResponse,
                        "GitHub returned something other than a release list.");
                }

                foreach (var release in document.RootElement.EnumerateArray())
                {
                    read++;
                    var candidate = Validate(release, _owner, _repo, out var reason);
                    if (candidate is not null)
                    {
                        valid.Add(candidate);
                    }
                    else
                    {
                        rejected.Add(new RejectedRelease(TagOf(release), reason ?? "rejected"));
                    }
                }
            }

            if (!fetched.HasNextPage)
            {
                break;
            }

            if (page == MaxPages)
            {
                truncated = true;
            }
        }

        return new ReleaseDiscoveryResult
        {
            Status = ReleaseDiscoveryStatus.Succeeded,
            Releases = valid,
            Rejected = rejected,
            ReleasesRead = read,
            PagesRead = pages,
            Truncated = truncated,
            UsedCachedPages = usedCache
        };
    }

    /// <summary>
    /// Checks one entry of GitHub's release list. Returns null with a reason when it must not be offered to anyone.
    /// The channel comes from the tag only, never from the title or notes; the GitHub prerelease flag must agree
    /// with it (an Experimental tag published as a normal release is refused, and so is a Stable tag published as a
    /// prerelease).
    /// </summary>
    public static ReleaseCandidate? Validate(JsonElement release, string owner, string repo, out string? reason)
    {
        reason = null;
        if (release.ValueKind != JsonValueKind.Object)
        {
            reason = "entry is not an object";
            return null;
        }

        var tag = release.TryGetProperty("tag_name", out var tagElement) && tagElement.ValueKind == JsonValueKind.String
            ? tagElement.GetString()
            : null;
        if (string.IsNullOrEmpty(tag))
        {
            reason = "no tag";
            return null;
        }

        if (!ReleaseVersion.TryParseTag(tag, out var version))
        {
            reason = "unsupported tag (expected v1.2.3, v1.2.3-beta.N or v1.2.3-experimental.N)";
            return null;
        }

        if (!TryGetBoolean(release, "draft", out var draft) || draft)
        {
            reason = draft ? "draft release" : "draft flag missing";
            return null;
        }

        if (!TryGetBoolean(release, "prerelease", out var prerelease))
        {
            reason = "prerelease flag missing";
            return null;
        }

        if (prerelease != version.IsPrerelease)
        {
            reason = version.IsPrerelease
                ? $"{ReleaseChannels.DisplayName(version.Channel)} tag is not marked as a GitHub prerelease"
                : "Stable tag is marked as a GitHub prerelease";
            return null;
        }

        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            reason = "no asset list";
            return null;
        }

        var installer = FindAsset(assets, version.InstallerFileName, tag, owner, repo, 1, MaxInstallerBytes, out var installerProblem);
        if (installer is null)
        {
            reason = installerProblem;
            return null;
        }

        var checksum = FindAsset(assets, version.ChecksumFileName, tag, owner, repo, 1, MaxChecksumBytes, out var checksumProblem);
        if (checksum is null)
        {
            reason = checksumProblem;
            return null;
        }

        string? notes = null;
        if (release.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String)
        {
            notes = body.GetString();
            if (notes is { Length: > MaxNotesLength })
            {
                notes = notes[..MaxNotesLength];
            }
        }

        DateTimeOffset? published = null;
        if (release.TryGetProperty("published_at", out var publishedAt)
            && publishedAt.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(publishedAt.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
        {
            published = when;
        }

        return new ReleaseCandidate
        {
            Version = version,
            Installer = installer,
            Checksum = checksum,
            HtmlUrl = ReleasePageUri(release, tag, owner, repo),
            Notes = notes,
            PublishedAt = published
        };
    }

    /// <summary>
    /// Downloads the checksum file, then the installer, into a new private folder. The checksum file must name the
    /// installer and agree with GitHub's own asset digest when GitHub provides one; the installer must have the
    /// exact size from the release metadata and that SHA-256. Anything else deletes the partial download.
    /// This proves the file is the one attached to the release, not who attached it (installers are not signed).
    /// </summary>
    public async Task<VerifiedInstaller> DownloadAsync(
        ReleaseCandidate release,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        var expected = await ReadChecksumAsync(release, cancellationToken).ConfigureAwait(false);
        var folder = _createDownloadDirectory();
        var path = Path.Combine(folder, release.Installer.Name);
        try
        {
            using var response = await _http.GetAsync(
                release.Installer.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"The installer download failed (HTTP {(int)response.StatusCode}).");
            }

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is not null && contentLength != release.Installer.Size)
            {
                throw new InvalidOperationException("Installer size changed after the release was checked.");
            }

            long total = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int count;
                while ((count = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += count;
                    if (total > release.Installer.Size)
                    {
                        throw new InvalidOperationException("Downloaded installer is larger than the release metadata.");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    progress?.Report(total);
                }
            }

            if (total != release.Installer.Size)
            {
                throw new InvalidOperationException("Downloaded installer size does not match the release metadata.");
            }

            string actual;
            await using (var hashInput = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            {
                actual = Convert.ToHexString(await SHA256.HashDataAsync(hashInput, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
            }

            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Installer integrity check failed: its SHA-256 does not match the release checksum.");
            }

            return new VerifiedInstaller(path, actual, total, release);
        }
        catch
        {
            DeleteDownload(path);
            throw;
        }
    }

    /// <summary>Best-effort removal of a downloaded installer and its private folder.</summary>
    public static void DeleteDownload(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            var folder = Path.GetDirectoryName(path);
            if (folder is not null
                && Path.GetFileName(folder).StartsWith("MetaQuestTrayTool-", StringComparison.Ordinal)
                && Directory.Exists(folder)
                && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch
        {
            // best effort: the folder is private to this user and lives under %TEMP%
        }
    }

    /// <summary>Parses "HASH  FileName" (sha256sum format, optional '*' before the name).</summary>
    public static bool TryParseChecksumFile(string? text, string expectedFileName, out string sha256)
    {
        sha256 = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().Split('\n');
        if (lines.Length != 1)
        {
            return false;
        }

        var parts = lines[0].Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !IsSha256(parts[0]))
        {
            return false;
        }

        var name = parts[1].StartsWith('*') ? parts[1][1..] : parts[1];
        if (!string.Equals(name, expectedFileName, StringComparison.Ordinal))
        {
            return false;
        }

        sha256 = parts[0].ToLowerInvariant();
        return true;
    }

    private async Task<string> ReadChecksumAsync(ReleaseCandidate release, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_apiTimeout);
        string text;
        try
        {
            using var response = await _http.GetAsync(release.Checksum.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"The release checksum file could not be downloaded (HTTP {(int)response.StatusCode}).");
            }

            text = await ReadLimitedAsync(response.Content, (int)MaxChecksumBytes, timeout.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The release checksum file is larger than expected.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Downloading the release checksum file timed out.");
        }

        if (!TryParseChecksumFile(text, release.Installer.Name, out var sha256))
        {
            throw new InvalidOperationException("The release checksum file is malformed or names a different installer.");
        }

        if (release.Installer.GitHubSha256 is { } digest && !string.Equals(digest, sha256, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The release checksum file does not agree with GitHub's digest for the installer.");
        }

        return sha256;
    }

    private async Task<FetchedPage> GetPageAsync(Uri uri, CancellationToken cancellationToken)
    {
        var key = uri.AbsoluteUri;
        string? lastProblem = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                await _delay(TimeSpan.FromSeconds(attempt == 2 ? 1 : 3), cancellationToken).ConfigureAwait(false);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_apiTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.Clear();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            _pageCache.TryGetValue(key, out var cached);
            if (cached is not null)
            {
                request.Headers.TryAddWithoutValidation("If-None-Match", cached.ETag);
            }

            try
            {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
                {
                    return new FetchedPage(cached.Body, cached.HasNextPage, FromCache: true, Failure: null);
                }

                if (response.IsSuccessStatusCode)
                {
                    var body = await ReadLimitedAsync(response.Content, MaxResponseBytes, timeout.Token).ConfigureAwait(false);
                    if (body is null)
                    {
                        return Fail(ReleaseDiscoveryResult.Failed(
                            ReleaseDiscoveryStatus.MalformedResponse,
                            "GitHub's release list was larger than expected and was not read."));
                    }

                    var hasNext = HasNextPage(response);
                    if (response.Headers.ETag is { } etag)
                    {
                        _pageCache[key] = new CachedPage(etag.ToString(), body, hasNext);
                    }

                    return new FetchedPage(body, hasNext, FromCache: false, Failure: null);
                }

                if (IsRateLimited(response, out var resetUtc))
                {
                    var when = resetUtc is { } reset
                        ? " Try again after " + reset.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) + "."
                        : " Try again later.";
                    return Fail(ReleaseDiscoveryResult.Failed(
                        ReleaseDiscoveryStatus.RateLimited,
                        "GitHub's API rate limit for this network was reached, so updates could not be checked." + when,
                        resetUtc));
                }

                var status = (int)response.StatusCode;
                lastProblem = $"GitHub returned HTTP {status}.";
                if (status is 408 or >= 500 && attempt < MaxAttempts)
                {
                    continue;
                }

                return Fail(ReleaseDiscoveryResult.Failed(ReleaseDiscoveryStatus.HttpError, lastProblem));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastProblem = "GitHub did not answer within " + _apiTimeout.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " seconds.";
            }
            catch (HttpRequestException ex)
            {
                lastProblem = "Could not reach GitHub (" + Shorten(ex.Message) + ").";
            }
        }

        return Fail(ReleaseDiscoveryResult.Failed(ReleaseDiscoveryStatus.NetworkError, lastProblem ?? "Could not reach GitHub."));

        static FetchedPage Fail(ReleaseDiscoveryResult failure) => new(null, false, false, failure);
    }

    internal static bool IsRateLimited(HttpResponseMessage response, out DateTimeOffset? resetUtc)
    {
        resetUtc = null;
        var status = (int)response.StatusCode;
        if (status is not (403 or 429))
        {
            return false;
        }

        var remainingZero = response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining)
                            && remaining.FirstOrDefault()?.Trim() == "0";
        var retryAfter = response.Headers.RetryAfter;
        if (status == 403 && !remainingZero && retryAfter is null)
        {
            return false;
        }

        if (response.Headers.TryGetValues("x-ratelimit-reset", out var resets)
            && long.TryParse(resets.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var epoch)
            && epoch is > 0 and < 32_503_680_000)
        {
            resetUtc = DateTimeOffset.FromUnixTimeSeconds(epoch);
        }
        else if (retryAfter?.Delta is { } delta)
        {
            resetUtc = DateTimeOffset.UtcNow + delta;
        }
        else if (retryAfter?.Date is { } date)
        {
            resetUtc = date;
        }

        return true;
    }

    private static bool HasNextPage(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Link", out var links)
        && links.Any(link => link.Contains("rel=\"next\"", StringComparison.OrdinalIgnoreCase));

    private static async Task<string?> ReadLimitedAsync(HttpContent content, int limit, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is > 0 and var length && length > limit)
        {
            return null;
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int count;
        while ((count = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + count > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, count);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static ReleaseAsset? FindAsset(
        JsonElement assets,
        string expectedName,
        string tag,
        string owner,
        string repo,
        long minimumSize,
        long maximumSize,
        out string? problem)
    {
        problem = null;
        JsonElement? match = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object
                || !asset.TryGetProperty("name", out var nameElement)
                || nameElement.ValueKind != JsonValueKind.String
                || !string.Equals(nameElement.GetString(), expectedName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (match is not null)
            {
                problem = $"more than one asset named {expectedName}";
                return null;
            }

            match = asset;
        }

        if (match is not { } found)
        {
            problem = expectedName.EndsWith(ReleaseVersion.ChecksumSuffix, StringComparison.Ordinal)
                ? $"no checksum asset {expectedName}"
                : $"no x64 installer asset {expectedName}";
            return null;
        }

        var name = found.GetProperty("name").GetString()!;
        if (!string.Equals(name, expectedName, StringComparison.Ordinal))
        {
            problem = $"asset name {name} does not match the expected {expectedName} exactly";
            return null;
        }

        if (found.TryGetProperty("state", out var state)
            && state.ValueKind == JsonValueKind.String
            && !string.Equals(state.GetString(), "uploaded", StringComparison.Ordinal))
        {
            problem = $"{name} is not fully uploaded";
            return null;
        }

        var url = found.TryGetProperty("browser_download_url", out var urlElement) && urlElement.ValueKind == JsonValueKind.String
            ? urlElement.GetString()
            : null;
        var expectedUrl = $"https://github.com/{owner}/{repo}/releases/download/{tag}/{name}";
        if (url is null
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !string.Equals(url, expectedUrl, StringComparison.OrdinalIgnoreCase))
        {
            problem = $"{name} is not served from this repository's download path for {tag}";
            return null;
        }

        if (!found.TryGetProperty("size", out var sizeElement)
            || !sizeElement.TryGetInt64(out var size)
            || size < minimumSize
            || size > maximumSize)
        {
            problem = $"{name} has a missing or implausible size";
            return null;
        }

        string? digest = null;
        if (found.TryGetProperty("digest", out var digestElement) && digestElement.ValueKind != JsonValueKind.Null)
        {
            var text = digestElement.ValueKind == JsonValueKind.String ? digestElement.GetString() : null;
            if (text is null
                || !text.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                || !IsSha256(text["sha256:".Length..]))
            {
                problem = $"{name} has a digest that is not a SHA-256";
                return null;
            }

            digest = text["sha256:".Length..].ToLowerInvariant();
        }

        return new ReleaseAsset(name, uri, size, digest);
    }

    private static Uri? ReleasePageUri(JsonElement release, string tag, string owner, string repo)
    {
        if (!release.TryGetProperty("html_url", out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var expected = $"https://github.com/{owner}/{repo}/releases/tag/{tag}";
        return string.Equals(element.GetString(), expected, StringComparison.OrdinalIgnoreCase)
            ? new Uri(expected)
            : null;
    }

    /// <summary>Tag text for diagnostics only (shortened, single line); validation reads the raw value.</summary>
    private static string? TagOf(JsonElement release) =>
        release.ValueKind == JsonValueKind.Object
        && release.TryGetProperty("tag_name", out var tag)
        && tag.ValueKind == JsonValueKind.String
            ? Shorten(tag.GetString() ?? string.Empty, 80)
            : null;

    private static bool TryGetBoolean(JsonElement element, string name, out bool value)
    {
        value = false;
        if (!element.TryGetProperty(name, out var property)
            || property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        value = property.GetBoolean();
        return true;
    }

    private static bool IsSha256(string text) => text.Length == 64 && text.All(Uri.IsHexDigit);

    private static string Shorten(string text, int max = 160)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= max ? text : text[..max] + "…";
    }

    private sealed record CachedPage(string ETag, string Body, bool HasNextPage);

    private sealed record FetchedPage(string? Body, bool HasNextPage, bool FromCache, ReleaseDiscoveryResult? Failure);
}
