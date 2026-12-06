using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Services.VrDesktop;

internal sealed record DesktopSavedMonitor(Guid Identity, string Name);

internal sealed record DesktopWorkspaceSlot(DesktopQuality Quality, DesktopPlacement Placement,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DesktopSavedMonitor? Monitor = null);

internal sealed record DesktopWorkspacePreference(Guid Id, string Name, DesktopWorkspaceOptions Options, DesktopWorkspaceSlot[] Slots)
{
    public DesktopWorkspacePreference Copy() => this with { Slots = (DesktopWorkspaceSlot[])Slots.Clone() };
}

internal sealed record DesktopWorkspaceDocument(int Version, Guid Active, DesktopWorkspacePreference[] Layouts);

/// <summary>Layouts store presentation preferences and opaque monitor identities. Live handles and consent stay in memory.</summary>
internal sealed class DesktopWorkspaceStore(string path)
{
    private const int SchemaVersion = 1;
    private const int MaximumBytes = 65536;
    public const int MaximumLayouts = 16;
    private static readonly JsonSerializerOptions Json = new()
    {
        IgnoreReadOnlyProperties = true,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 10
    };

    public DesktopWorkspaceDocument Read()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is > 0 and <= MaximumBytes)
            {
                var content = new byte[(int)stream.Length];
                stream.ReadExactly(content);
                if (JsonSerializer.Deserialize<DesktopWorkspaceDocument>(content, Json) is { } value && IsValid(value))
                    return value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Other workspace actions can still use clean defaults when local data is missing or corrupt.
        }
        return Defaults();
    }

    public bool TryWrite(DesktopWorkspaceDocument document)
    {
        if (!IsValid(document))
            return false;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, Json);
        if (bytes.Length > MaximumBytes)
            return false;

        var full = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(full)!;
        var temporary = Path.Combine(folder, $".vr-workspace-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            Directory.CreateDirectory(folder);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, full, overwrite: true);
            created = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static bool IsValid(DesktopWorkspaceDocument value) =>
        value.Version == SchemaVersion && value.Active != Guid.Empty && value.Layouts is { Length: >= 1 and <= MaximumLayouts }
        && value.Layouts.All(IsValidLayout)
        && value.Layouts.Select(item => item.Id).Distinct().Count() == value.Layouts.Length
        && value.Layouts.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == value.Layouts.Length
        && value.Layouts.Any(item => item.Id == value.Active);

    private static bool IsValidLayout(DesktopWorkspacePreference? layout) => layout is not null && layout.Id != Guid.Empty
        && layout.Options?.IsValid == true && layout.Slots is { Length: >= 1 and <= 4 }
        && new DesktopWorkspaceCommand(DesktopWorkspaceOperation.Create, Value: layout.Slots.Length, Name: layout.Name).IsValid
        && layout.Slots.All(slot => slot is not null && Enum.IsDefined(slot.Quality) && slot.Placement?.IsValid == true
            && (slot.Monitor is null || slot.Monitor.Identity != Guid.Empty && IsValidMonitorName(slot.Monitor.Name)))
        && layout.Slots.Where(slot => slot.Monitor is not null).Select(slot => slot.Monitor!.Identity).Distinct().Count()
            == layout.Slots.Count(slot => slot.Monitor is not null);

    private static bool IsValidMonitorName(string? name) => name is { Length: > 0 and <= 48 } && !string.IsNullOrWhiteSpace(name)
        && !name.Any(c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    private static DesktopWorkspaceDocument Defaults()
    {
        DesktopWorkspacePreference[] layouts =
        [
            MakeLayout(new("8a84049f-61c8-465f-b1bc-9bc96bbf4e01"), "Single application", 1),
            MakeLayout(new("8a84049f-61c8-465f-b1bc-9bc96bbf4e02"), "Dual application", 2),
            MakeLayout(new("8a84049f-61c8-465f-b1bc-9bc96bbf4e03"), "Triple application", 3),
            MakeLayout(new("8a84049f-61c8-465f-b1bc-9bc96bbf4e04"), "Quad application", 4)
        ];
        return new(SchemaVersion, layouts[0].Id, layouts);
    }

    public static DesktopWorkspacePreference MakeLayout(Guid id, string name, int count) =>
        new(id, name, new(), Enumerable.Range(0, count)
            .Select(slot => new DesktopWorkspaceSlot(DesktopQuality.Balanced, Placement(count, slot))).ToArray());

    public static DesktopPlacement Placement(int count, int slot) => count switch
    {
        1 => SideBySide(95),
        2 => SideBySide(slot == 0 ? -95 : 95),
        3 => slot == 1 ? new(Y: 65, Distance: 185, Width: 74, Height: 42) : SideBySide(slot == 0 ? -95 : 95),
        _ => SideBySide(slot % 2 == 0 ? -98 : 98) with { Y = slot < 2 ? 30 : -30, Width = 72, Height = 42 }
    };

    private static DesktopPlacement SideBySide(int x) =>
        new(X: x, Distance: 175, Width: 78, Height: 45, Yaw: -Math.Sign(x) * 12);
}
