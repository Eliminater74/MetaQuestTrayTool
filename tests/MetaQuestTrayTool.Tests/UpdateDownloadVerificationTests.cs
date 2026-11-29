using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Download safety for every channel: the release checksum file must name the installer and agree with GitHub's
/// digest, the installer must have the exact size and SHA-256, and anything else leaves no file behind. Beta and
/// Experimental builds get exactly the same checks as Stable.
/// </summary>
public sealed class UpdateDownloadVerificationTests : IDisposable
{
    private readonly string _root = Path.Combine(TestIsolation.DataDirectory, "update-downloads-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _folders = [];

    public UpdateDownloadVerificationTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // isolated test folder
        }
    }

    private string NewFolder()
    {
        var folder = Path.Combine(_root, "MetaQuestTrayTool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        _folders.Add(folder);
        return folder;
    }

    private static readonly byte[] Installer = Encoding.ASCII.GetBytes(new string('x', 4096));
    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static ReleaseCandidate Candidate(string tag, byte[] installer, string? digest)
    {
        var release = FakeGitHub.Release(tag, installerSize: installer.Length, installerDigest: digest);
        if (digest is null)
        {
            ((JsonObject)release["assets"]![0]!).Remove("digest");
        }

        return GitHubReleaseClient.Validate(JsonDocument.Parse(release.ToJsonString()).RootElement, FakeGitHub.Owner, FakeGitHub.Repo, out var reason)
               ?? throw new InvalidOperationException(reason);
    }

    private FakeHandler Serve(ReleaseCandidate release, string checksumText, byte[] installer, long? contentLength = null, bool streamed = false) =>
        new((request, _) =>
        {
            if (request.RequestUri == release.Checksum.DownloadUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(checksumText, Encoding.ASCII) };
            }

            Assert.Equal(release.Installer.DownloadUrl, request.RequestUri);
            // A streamed body has no Content-Length, so only the byte count read can catch a wrong size.
            HttpContent content = streamed ? new StreamContent(new ForwardOnlyStream(installer)) : new ByteArrayContent(installer);
            if (contentLength is not null)
            {
                content.Headers.ContentLength = contentLength;
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

    private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    [Theory]
    [InlineData("v1.3.0")]
    [InlineData("v1.3.0-beta.1")]
    [InlineData("v1.3.0-experimental.2")]
    public async Task AMatchingInstallerIsKeptForEveryChannel(string tag)
    {
        var release = Candidate(tag, Installer, "sha256:" + Sha(Installer));
        var checksum = $"{Sha(Installer).ToUpperInvariant()}  {release.Installer.Name}\r\n";
        var handler = Serve(release, checksum, Installer);
        var verified = await FakeGitHub.Client(handler, directory: NewFolder).DownloadAsync(release);

        Assert.True(File.Exists(verified.Path));
        Assert.Equal(release.Installer.Name, Path.GetFileName(verified.Path));
        Assert.Equal(Sha(Installer), verified.Sha256);
        Assert.Equal(Installer.Length, verified.Size);
        Assert.Equal(2, handler.Requests.Count); // checksum first, then the installer
        Assert.Equal(release.Checksum.DownloadUrl, handler.Requests[0].RequestUri);
    }

    [Fact]
    public async Task ChecksumMismatchDeletesTheDownload()
    {
        var release = Candidate("v1.3.0-beta.1", Installer, digest: null);
        var wrong = Sha(Encoding.ASCII.GetBytes("something else"));
        var folder = NewFolder();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FakeGitHub.Client(Serve(release, $"{wrong}  {release.Installer.Name}", Installer), directory: () => folder).DownloadAsync(release));

        Assert.Contains("does not match the release checksum", error.Message);
        Assert.False(Directory.Exists(folder), "the empty private folder is removed too");
    }

    [Fact]
    public async Task AChecksumFileThatDisagreesWithGitHubsDigestStopsBeforeTheInstallerIsFetched()
    {
        var release = Candidate("v1.3.0", Installer, "sha256:" + new string('c', 64));
        var handler = Serve(release, $"{Sha(Installer)}  {release.Installer.Name}", Installer);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeGitHub.Client(handler, directory: NewFolder).DownloadAsync(release));
        Assert.Contains("does not agree with GitHub's digest", error.Message);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a checksum")]
    [InlineData("abc  MetaQuestTrayTool-Setup-1.3.0.exe")]
    [InlineData("{0}  MetaQuestTrayTool-Setup-1.2.2.exe")]
    [InlineData("{0}  MetaQuestTrayTool-Setup-1.3.0.exe\n{0}  other.exe")]
    [InlineData("{0}")]
    public async Task AMalformedChecksumFileIsRefused(string template)
    {
        var release = Candidate("v1.3.0", Installer, digest: null);
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, Sha(Installer));
        var handler = Serve(release, text, Installer);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeGitHub.Client(handler, directory: NewFolder).DownloadAsync(release));
        Assert.Contains("checksum file is malformed", error.Message);
    }

    [Fact]
    public async Task AMissingChecksumAssetIsAnError()
    {
        var release = Candidate("v1.3.0", Installer, digest: null);
        var handler = new FakeHandler((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeGitHub.Client(handler, directory: NewFolder).DownloadAsync(release));
        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task ATruncatedOrOversizedDownloadIsDeleted()
    {
        var release = Candidate("v1.3.0", Installer, digest: null);
        var checksum = $"{Sha(Installer)}  {release.Installer.Name}";
        var shortFolder = NewFolder();
        var truncated = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FakeGitHub.Client(Serve(release, checksum, Installer[..100], streamed: true), directory: () => shortFolder).DownloadAsync(release));
        Assert.Contains("does not match the release metadata", truncated.Message);
        Assert.False(Directory.Exists(shortFolder));

        var longFolder = NewFolder();
        var oversized = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FakeGitHub.Client(Serve(release, checksum, [.. Installer, .. Installer], streamed: true), directory: () => longFolder).DownloadAsync(release));
        Assert.Contains("larger than the release metadata", oversized.Message);
        Assert.False(Directory.Exists(longFolder));

        var lengthFolder = NewFolder();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FakeGitHub.Client(Serve(release, checksum, Installer, contentLength: Installer.Length + 1), directory: () => lengthFolder).DownloadAsync(release));
        Assert.Contains("size changed", error.Message);
    }

    [Fact]
    public async Task CancellingADownloadRemovesThePartialFile()
    {
        var release = Candidate("v1.3.0-experimental.1", Installer, digest: null);
        using var cancel = new CancellationTokenSource();
        var handler = new FakeHandler((request, _) =>
        {
            if (request.RequestUri == release.Checksum.DownloadUrl)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{Sha(Installer)}  {release.Installer.Name}") };
            }

            cancel.Cancel();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Installer) };
        });
        var folder = NewFolder();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FakeGitHub.Client(handler, directory: () => folder).DownloadAsync(release, cancellationToken: cancel.Token));
        Assert.False(Directory.Exists(folder));
    }

    [Theory]
    [InlineData("{0}  {1}", true)]
    [InlineData("{0} *{1}", true)]
    [InlineData("{0}\t{1}\r\n", true)]
    [InlineData("  {0}  {1}  ", true)]
    [InlineData("{0}  {1} extra", false)]
    [InlineData("{0}  ../{1}", false)]
    [InlineData("{0}  metaquesttraytool-setup-1.3.0.exe", false)]
    public void ChecksumFileFormat(string template, bool valid)
    {
        const string name = "MetaQuestTrayTool-Setup-1.3.0.exe";
        var hash = Sha(Installer).ToUpperInvariant();
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, hash, name);
        Assert.Equal(valid, GitHubReleaseClient.TryParseChecksumFile(text, name, out var parsed));
        if (valid)
        {
            Assert.Equal(hash.ToLowerInvariant(), parsed);
        }
    }

    [Fact]
    public void SwitchingChannelDiscardsDownloadsThatAreNoLongerEligible()
    {
        var deleted = new List<string>();
        var registry = new VerifiedDownloadRegistry(deleted.Add);
        var beta = new VerifiedInstaller(Path.Combine(_root, "beta.exe"), "a", 1, FakeGitHub.Candidate("v1.3.0-beta.1"));
        var experimental = new VerifiedInstaller(Path.Combine(_root, "exp.exe"), "a", 1, FakeGitHub.Candidate("v1.3.0-experimental.3"));
        var stable = new VerifiedInstaller(Path.Combine(_root, "stable.exe"), "a", 1, FakeGitHub.Candidate("v1.2.3"));
        registry.Add(beta);
        registry.Add(experimental);
        registry.Add(stable);

        // Experimental → Beta keeps Beta and Stable downloads.
        Assert.Equal([experimental], registry.DiscardIneligible(ReleaseChannel.Beta));
        // Beta → Stable keeps only the Stable download.
        Assert.Equal([beta], registry.DiscardIneligible(ReleaseChannel.Stable));
        Assert.Equal(1, registry.Count);
        Assert.True(registry.TryGet(stable.Path, out _));
        Assert.False(registry.TryGet(beta.Path, out _));
        Assert.Equal([Path.GetFullPath(experimental.Path), Path.GetFullPath(beta.Path)], deleted);

        registry.Discard(stable.Path);
        Assert.Equal(0, registry.Count);
    }

    [Fact]
    public void OnlyRegisteredDownloadsCanBeFound()
    {
        var registry = new VerifiedDownloadRegistry(_ => { });
        Assert.False(registry.TryGet(Path.Combine(_root, "never-downloaded.exe"), out _));
    }
}
