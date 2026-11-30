using System.Reflection;
using System.Text;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Serialization;
using MetaQuestTrayTool.Bridge.Transport;

namespace MetaQuestTrayTool.Tests;

/// <summary>SEC-010: wire format, strict parsing, allowlist and parameter constraints.</summary>
public class PrivilegedBridgeProtocolTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static string Envelope(string operation, string? payload = null, string extra = "") =>
        $"{{\"ProtocolVersion\":1,\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"{operation}\"{(payload is null ? string.Empty : ",\"Payload\":" + payload)}{extra}}}";

    [Fact]
    public void PreambleRoundTripsAndRejectsAnythingElse()
    {
        var preamble = BridgeProtocol.BuildPreamble(1);
        Assert.Equal(BridgeProtocol.PreambleLength, preamble.Length);
        Assert.True(BridgeProtocol.TryParsePreamble(preamble, out var version));
        Assert.Equal(1, version);

        Assert.False(BridgeProtocol.TryParsePreamble(Utf8("MQTX\u0001\0\0\0"), out _));
        var reserved = BridgeProtocol.BuildPreamble(1);
        reserved[7] = 1;
        Assert.False(BridgeProtocol.TryParsePreamble(reserved, out _));
        Assert.False(BridgeProtocol.TryParsePreamble(preamble.AsSpan(0, 7), out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => BridgeProtocol.BuildPreamble(70000));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(99, false)]
    public void OnlySupportedVersionsAreAccepted(int version, bool supported) =>
        Assert.Equal(supported, BridgeProtocol.IsSupported(version));

    [Fact]
    public void AValidRequestParses()
    {
        Assert.True(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(Envelope("QueryBackendStatus")), out var request, out var error), error);
        Assert.Equal(BridgeOperation.QueryBackendStatus, request!.Operation);
    }

    [Theory]
    [InlineData("ExecuteCommand")]
    [InlineData("queryBackendStatus")]
    [InlineData("1")]
    [InlineData("QueryBackendStatus, QueryCapabilities")]
    [InlineData("QueryBackendStatus,QueryCapabilities")]
    [InlineData(" QueryBackendStatus")]
    public void OperationsOutsideTheExactAllowlistNamesAreRejected(string operation) =>
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(Envelope(operation)), out _, out _));

    [Fact]
    public void IntegerEnumValuesAreRejected()
    {
        var json = $"{{\"ProtocolVersion\":1,\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":7}}";
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(json), out _, out _));
    }

    [Theory]
    [InlineData(",\"$type\":\"System.Diagnostics.Process, System\"")]
    [InlineData(",\"Command\":\"powershell -c whoami\"")]
    [InlineData(",\"ExecutablePath\":\"C:\\\\Windows\\\\System32\\\\cmd.exe\"")]
    public void UnknownMembersAreRejected(string extra) =>
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(Envelope("QueryBackendStatus", extra: extra)), out _, out _));

    [Fact]
    public void DuplicateMemberNamesAreRejected()
    {
        var json = $"{{\"ProtocolVersion\":1,\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"QueryBackendStatus\",\"Operation\":\"RestartRuntimeService\"}}";
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(json), out _, out var error));
        Assert.Contains("member name", error);
    }

    [Fact]
    public void MissingRequiredMembersAreRejected() =>
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8("{\"ProtocolVersion\":1,\"Operation\":\"QueryBackendStatus\"}"), out _, out _));

    [Theory]
    [InlineData("{\"ProtocolVersion\":1,")]
    [InlineData("[1,2,3]")]
    [InlineData("\"text\"")]
    [InlineData("{\"ProtocolVersion\":1 /* comment */}")]
    [InlineData("{} {}")]
    [InlineData("")]
    public void MalformedJsonIsRejected(string json) =>
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(json), out _, out _));

    [Fact]
    public void InvalidUtf8IsRejected()
    {
        var bytes = Utf8(Envelope("QueryBackendStatus")).Concat(new byte[] { 0xC3, 0x28 }).ToArray();
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(bytes, out _, out var error));
        Assert.Contains("UTF-8", error);
    }

    [Fact]
    public void DeepNestingIsRejected()
    {
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 40)) + "1" + new string('}', 40);
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(Envelope("QueryBackendStatus", payload: deep)), out _, out _));
    }

    [Fact]
    public void OverlongTextIsRejected()
    {
        var name = new string('x', BridgeProtocol.MaxTextLength + 1);
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(Envelope("QueryBackendStatus", extra: $",\"ClientName\":\"{name}\"")), out _, out _));
    }

    [Fact]
    public void ParseErrorsNeverEchoTheOffendingValue()
    {
        Assert.False(BridgeJson.TryDeserialize<BridgeRequest>(Utf8(Envelope("SECRET-VALUE-123")), out _, out var error));
        Assert.DoesNotContain("SECRET-VALUE-123", error);
    }

    [Fact]
    public void PayloadsDeserializeOnlyIntoTheCatalogType()
    {
        var element = BridgeJson.ToElement(new ReadSettingRequest { Setting = ApprovedSetting.ObserveOnly });
        Assert.True(BridgeJson.TryDeserializePayload(element, typeof(ReadSettingRequest), out var value, out _));
        Assert.IsType<ReadSettingRequest>(value);

        // The same JSON aimed at another request type fails on its unknown and missing members.
        Assert.False(BridgeJson.TryDeserializePayload(element, typeof(ApplySettingRequest), out _, out _));
        Assert.True(BridgeJson.TryDeserializePayload(null, typeof(EmptyRequest), out var empty, out _));
        Assert.IsType<EmptyRequest>(empty);
        Assert.False(BridgeJson.TryDeserializePayload(null, typeof(ReadSettingRequest), out _, out _));
    }

    [Fact]
    public void EverySerializedEnumIsAName()
    {
        var json = Encoding.UTF8.GetString(BridgeJson.SerializeToUtf8(new BridgeResponse
        {
            ProtocolVersion = 1,
            RequestId = Guid.NewGuid(),
            Operation = BridgeOperation.RestartRuntimeService,
            Status = BridgeStatus.BlockedActivePcvr
        }));
        Assert.Contains("\"RestartRuntimeService\"", json);
        Assert.Contains("\"BlockedActivePcvr\"", json);
    }

    [Fact]
    public void EveryOperationHasACompleteDescriptor()
    {
        foreach (var operation in Enum.GetValues<BridgeOperation>())
        {
            Assert.True(BridgeOperationCatalog.TryGet(operation, out var descriptor), operation.ToString());
            Assert.True(descriptor.ExecutionBudget > TimeSpan.Zero);
            Assert.NotEqual(descriptor.RequestType, descriptor.ResponseType);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Description));
        }
    }

    [Fact]
    public void EveryMutatingOperationIsGatedByChangesAllowedAndObserveOnly()
    {
        foreach (var descriptor in BridgeOperationCatalog.All.Values.Where(d => d.Mutates))
        {
            Assert.True(descriptor.RequiresChangesAllowed, descriptor.Operation.ToString());
            Assert.True(descriptor.BlockedByObserveOnly, descriptor.Operation.ToString());
            Assert.Equal(BridgePrivilege.Administrator, descriptor.Privilege);
        }

        Assert.True(BridgeOperationCatalog.All[BridgeOperation.RestartRuntimeService].RequiresConfirmation);
        Assert.False(BridgeOperationCatalog.All[BridgeOperation.RestartRuntimeService].Idempotent);
    }

    /// <summary>
    /// No request type can carry a command, path, key, service name, executable or type name: the only free-text
    /// request member is ApplySettingRequest.Value, which must match the setting's allowlist exactly.
    /// </summary>
    [Fact]
    public void NoRequestTypeCarriesCommandsPathsOrNames()
    {
        var requestTypes = BridgeOperationCatalog.All.Values.Select(d => d.RequestType).Distinct().ToList();
        var forbidden = new[] { "command", "path", "exe", "executable", "file", "key", "registry", "service", "type", "dll", "script", "arguments", "uri" };
        foreach (var type in requestTypes)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.DoesNotContain(forbidden, word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase));
                Assert.True(property.PropertyType != typeof(object), $"{type.Name}.{property.Name} is object-typed");
                if (property.PropertyType == typeof(string))
                {
                    Assert.Equal((typeof(ApplySettingRequest), "Value"), (type, property.Name));
                }
            }
        }
    }

    [Theory]
    [InlineData("Meta", true)]
    [InlineData("SteamVR", true)]
    [InlineData("steamvr", false)]
    [InlineData(" Meta", false)]
    [InlineData("C:\\Program Files\\Oculus\\Support\\oculus-runtime\\oculus_openxr_64.json", false)]
    [InlineData("Meta;SteamVR", false)]
    [InlineData("", false)]
    public void OnlyExactAllowlistedValuesAreValid(string value, bool valid)
    {
        var request = new ApplySettingRequest { Setting = ApprovedSetting.OpenXrActiveRuntime, Value = value, Confirmed = true };
        Assert.Equal(valid, BridgeRequestValidation.Validate(request) is null);
    }

    [Theory]
    [InlineData(ApprovedSetting.ObserveOnly)]
    [InlineData(ApprovedSetting.UpdateChannel)]
    [InlineData(ApprovedSetting.LinkStoredSettings)]
    [InlineData(ApprovedSetting.OpenXrPreferredRuntime)]
    public void ReadOnlySettingsCannotBeWritten(ApprovedSetting setting)
    {
        Assert.False(ApprovedSettingCatalog.IsWritable(setting));
        var error = BridgeRequestValidation.Validate(new ApplySettingRequest { Setting = setting, Value = "Off" });
        Assert.NotNull(error);
        Assert.Contains("cannot be changed", error);
    }

    [Fact]
    public void AnEmptyResultIdentifierIsInvalid() =>
        Assert.NotNull(BridgeRequestValidation.Validate(new OperationResultRequest { RequestId = Guid.Empty }));

    [Fact]
    public async Task FramesRoundTrip()
    {
        using var stream = new MemoryStream();
        await BridgeFraming.WriteFrameAsync(stream, Utf8("hello"), 64, TimeSpan.FromSeconds(1), CancellationToken.None);
        stream.Position = 0;
        var (error, payload) = await BridgeFraming.ReadFrameAsync(stream, 64, TimeSpan.FromSeconds(1), CancellationToken.None);
        Assert.Equal(FrameReadError.None, error);
        Assert.Equal("hello", Encoding.UTF8.GetString(payload!));
    }

    [Theory]
    [InlineData(65, FrameReadError.TooLarge)]
    [InlineData(-1, FrameReadError.TooLarge)]
    [InlineData(int.MaxValue, FrameReadError.TooLarge)]
    [InlineData(0, FrameReadError.Empty)]
    public async Task HostileLengthsAreRefusedBeforeAllocation(int length, FrameReadError expected)
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(length));
        var (error, payload) = await BridgeFraming.ReadFrameAsync(stream, 64, TimeSpan.FromSeconds(1), CancellationToken.None);
        Assert.Equal(expected, error);
        Assert.Null(payload);
    }

    [Fact]
    public async Task TruncatedFramesEndCleanly()
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(10).Concat(Utf8("abc")).ToArray());
        var (error, _) = await BridgeFraming.ReadFrameAsync(stream, 64, TimeSpan.FromSeconds(1), CancellationToken.None);
        Assert.Equal(FrameReadError.EndOfStream, error);
    }

    [Fact]
    public async Task WritingAnOversizedFrameThrows()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            BridgeFraming.WriteFrameAsync(stream, new byte[65], 64, TimeSpan.FromSeconds(1), CancellationToken.None));
    }
}
