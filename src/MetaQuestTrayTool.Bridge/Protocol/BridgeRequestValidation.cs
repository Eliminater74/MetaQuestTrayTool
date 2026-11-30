namespace MetaQuestTrayTool.Bridge.Protocol;

/// <summary>
/// Parameter constraints, checked by the backend after parsing and before any policy, journal or handler, so an
/// invalid value is always an invalid request (never "not allowed now", which would suggest it could be allowed later).
/// </summary>
public static class BridgeRequestValidation
{
    /// <summary>Null when the request is valid; otherwise a short reason that does not echo the value.</summary>
    public static string? Validate(object request) => request switch
    {
        EmptyRequest => null,
        ReadSettingRequest read => Enum.IsDefined(read.Setting) ? null : "unknown setting",
        ApplySettingRequest apply when !Enum.IsDefined(apply.Setting) => "unknown setting",
        ApplySettingRequest apply when !ApprovedSettingCatalog.IsWritable(apply.Setting) => $"{apply.Setting} cannot be changed through the bridge",
        ApplySettingRequest apply when !ApprovedSettingCatalog.IsAllowedValue(apply.Setting, apply.Value) =>
            $"{apply.Setting} accepts only: {string.Join(", ", ApprovedSettingCatalog.AllowedValues(apply.Setting))}",
        ApplySettingRequest => null,
        RestartRuntimeServiceRequest => null,
        StopRuntimeServiceRequest => null,
        OperationResultRequest result => result.RequestId == Guid.Empty ? "the request identifier is empty" : null,
        _ => "unexpected request type"
    };
}
