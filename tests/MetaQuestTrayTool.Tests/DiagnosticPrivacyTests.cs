using System.IO;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Embedded identifier redaction in logs, the session trace and support exports (Phase 3, LOG-001 / LOG-002).
/// Every serial here is invented and unique to this class so registrations cannot affect other tests.
/// </summary>
public class DiagnosticPrivacyTests
{
    private const string Serial = "PFTESTQ3SERIAL91";
    private const string SecondSerial = "PFTESTQ2SERIAL47";

    private static string Registered(string serial)
    {
        SensitiveIdentifiers.RegisterHeadsetSerial(serial);
        return SensitiveIdentifiers.TokenFor(serial);
    }

    [Fact]
    public void SerialEmbeddedInAFingerprint_IsReplacedByAToken()
    {
        var token = Registered(Serial);
        var status = new VrConnectionStatus
        {
            Kind = VrConnectionKind.SteamLinkOrSteamVr,
            Summary = "SteamVR session",
            SessionActive = true,
            SteamVrRunning = true,
            HeadsetSerial = Serial,
            DeviceCacheConnectionState = "connected",
            IsUsingAirLink = false
        };

        var redacted = LogService.RedactSensitiveData("from=(none) to=" + LinkSessionWatchService.BuildFingerprint(status));

        Assert.DoesNotContain(Serial, redacted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"active:SteamLinkOrSteamVr:{token}:connected:False", redacted, StringComparison.Ordinal);
        Assert.Matches("^<headset-[0-9a-f]{6}>$", token);
    }

    [Fact]
    public void SerialInABannerAndInExceptionText_IsReplaced()
    {
        Registered(Serial);
        var banner = new VrConnectionStatus
        {
            Kind = VrConnectionKind.MetaAirLink,
            Summary = "Meta Air Link",
            SessionActive = true,
            HeadsetSerial = Serial
        }.InfoBanner;

        var line = LogService.RedactSensitiveData($"Link connected — {banner}. InvalidOperationException: device {Serial.ToLowerInvariant()} offline");

        Assert.DoesNotContain(Serial, line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Meta Air Link — connected (wireless) · <headset-", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Tokens_AreConsistentPerSerialAndDistinctBetweenSerials()
    {
        var first = Registered(Serial);
        var second = Registered(SecondSerial);

        var line = LogService.RedactSensitiveData($"{Serial} then {SecondSerial} then {Serial}");

        Assert.NotEqual(first, second);
        Assert.Equal($"{first} then {second} then {first}", line);
        Assert.Equal(first, SensitiveIdentifiers.TokenFor(Serial.ToLowerInvariant()));
    }

    [Fact]
    public void LabeledToken_StaysCorrelatable_UnregisteredLabeledSerialIsStillRedacted()
    {
        var token = Registered(Serial);

        var known = LogService.RedactSensitiveData($"Link session — serial {Serial}; ADB tweaks allowed.");
        var unknown = LogService.RedactSensitiveData("serial=PFUNSEEN0000X1 fingerprint: build/x");

        Assert.Equal($"Link session — serial {token}; ADB tweaks allowed.", known);
        Assert.Equal("serial=<redacted> fingerprint: <redacted>", unknown);
    }

    [Fact]
    public void PartialMatchesInsideLongerTokens_AreLeftAlone()
    {
        Registered(Serial);

        var line = LogService.RedactSensitiveData($"X{Serial}Y {Serial}");

        Assert.StartsWith($"X{Serial}Y <headset-", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ABC")]
    [InlineData("192.168.1.20:5555")]
    [InlineData("ONLYLETTERS")]
    [InlineData("1234567890")]
    [InlineData("")]
    [InlineData(null)]
    public void NonSerialValues_AreNotRegistered(string? value)
    {
        Assert.False(SensitiveIdentifiers.IsCandidate(value));
    }

    [Fact]
    public void SessionTraceFile_NeverReceivesTheRawSerial()
    {
        var token = Registered(Serial);
        var path = Path.Combine(AppPaths.AppDataDirectory, $"trace-{Guid.NewGuid():N}.log");
        var recorder = new SessionFlightRecorder(log: null, filePath: path);
        var status = new VrConnectionStatus
        {
            Kind = VrConnectionKind.MetaAirLink,
            Summary = "Meta Air Link",
            SessionActive = true,
            MetaLinkStreaming = true,
            HeadsetSerial = Serial,
            DeviceCacheConnectionState = "connected",
            IsUsingAirLink = true
        };

        recorder.ObserveLinkCore(status, caller: "test");
        recorder.Record(SessionTraceKind.State, "link-session", "started", $"current={LinkSessionWatchService.BuildFingerprint(status)}", "test");

        var text = File.ReadAllText(path) + recorder.FormatSnapshot();
        Assert.DoesNotContain(Serial, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(token, text, StringComparison.Ordinal);
        File.Delete(path);
    }

    [Fact]
    public void SupportExport_KeepsTheTokenAndRedactsAddresses()
    {
        var token = Registered(Serial);

        var export = SupportBundleService.SanitizeForSupport($"headset {Serial} at 192.168.1.44:5555, owner someone@example.com");

        Assert.DoesNotContain(Serial, export, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(token, export, StringComparison.Ordinal);
        Assert.Contains("<ip>", export, StringComparison.Ordinal);
        Assert.Contains("<email>", export, StringComparison.Ordinal);
    }
}
