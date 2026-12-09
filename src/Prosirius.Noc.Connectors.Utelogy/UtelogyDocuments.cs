using System.Text.Json;

namespace Prosirius.Noc.Connectors.Utelogy;

/// <summary>An asset (SW AssetDocument). Attributes hold every declared asset field present in the document.</summary>
internal sealed record UtelogyAsset(string Id, string? AccountKey, string? RoomId, string DisplayName, IReadOnlyDictionary<string, string?> Attributes)
{
    public string SourceObjectId => UtelogyIds.Asset(Id);
}

/// <summary>A room (SW RoomDocument) with its CLM reporting state.</summary>
internal sealed record UtelogyRoom(string Id, string? AccountKey, string DisplayName, bool? IsReporting, string? ExecState, IReadOnlyDictionary<string, string?> Attributes)
{
    public string SourceObjectId => UtelogyIds.Room(Id);
}

/// <summary>An alert (SW AlertDocument / AlertProtocolDocument).</summary>
internal sealed record UtelogyAlert(
    string Id,
    string? AccountKey,
    string? TargetObjectId,
    string? State,
    string Severity,
    DateTime? Occurred,
    DateTime? Cleared,
    string Summary,
    bool Acknowledged,
    string? AcknowledgeUser,
    DateTime? AcknowledgeDate);

internal static class UtelogyIds
{
    public static string Asset(string id) => $"{UtelogyManifest.AssetKind}:{id}";

    public static string Room(string id) => $"{UtelogyManifest.RoomKind}:{id}";

    /// <summary>Ids used in URL paths: Utelogy ids are 24-character hex values (UG p.7); anything unusual is refused.</summary>
    public static bool IsSafePathId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 128 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static bool IsUsable(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 200;
}

/// <summary>Reads SW documents. Only documented property names are read; unknown properties are ignored.</summary>
internal static class UtelogyDocumentReader
{
    private static readonly string[] AssetFields = UtelogyManifest.Fields.Where(f => f.AppliesTo == UtelogyManifest.AssetKind).Select(f => f.Key[(UtelogyManifest.AssetKind.Length + 1)..]).ToArray();
    private static readonly string[] RoomFields = UtelogyManifest.Fields.Where(f => f.AppliesTo == UtelogyManifest.RoomKind).Select(f => f.Key[(UtelogyManifest.RoomKind.Length + 1)..]).ToArray();

    public static UtelogyAsset? Asset(JsonElement e)
    {
        var id = UtelogyJson.String(e, "_id");
        if (!UtelogyIds.IsUsable(id))
        {
            return null;
        }

        var attributes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var field in AssetFields)
        {
            attributes[$"{UtelogyManifest.AssetKind}.{field}"] = UtelogyJson.String(e, field);
        }

        var reference = UtelogyJson.String(e, "Reference");
        var model = string.Join(' ', new[] { UtelogyJson.String(e, "ManufacturerName"), UtelogyJson.String(e, "ModelName") }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var name = !string.IsNullOrWhiteSpace(reference) ? reference : model.Length > 0 ? model : id!;
        return new UtelogyAsset(id!, UtelogyJson.String(e, "AccountKey"), Blank(UtelogyJson.String(e, "RoomID")), name.Trim(), attributes);
    }

    public static UtelogyRoom? Room(JsonElement e)
    {
        var id = UtelogyJson.String(e, "_id");
        if (!UtelogyIds.IsUsable(id))
        {
            return null;
        }

        var clm = UtelogyJson.Object(e, "ClmService");
        var attributes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var field in RoomFields)
        {
            var value = field.StartsWith("ClmService.", StringComparison.Ordinal)
                ? clm is { } c ? UtelogyJson.String(c, field["ClmService.".Length..]) : null
                : UtelogyJson.String(e, field);
            attributes[$"{UtelogyManifest.RoomKind}.{field}"] = value;
        }

        var name = UtelogyJson.String(e, "Name");
        return new UtelogyRoom(
            id!,
            UtelogyJson.String(e, "AccountKey"),
            string.IsNullOrWhiteSpace(name) ? id! : name.Trim(),
            clm is { } cs ? UtelogyJson.Bool(cs, "IsReporting") : null,
            clm is { } cx ? UtelogyJson.String(cx, "ExecState") : null,
            attributes);
    }

    public static UtelogyAlert? Alert(JsonElement e)
    {
        var id = UtelogyJson.String(e, "_id");
        var severity = UtelogyJson.String(e, "Severity");
        if (!UtelogyIds.IsUsable(id) || string.IsNullOrWhiteSpace(severity))
        {
            return null;
        }

        var subject = UtelogyJson.String(e, "Subject");
        var message = UtelogyJson.String(e, "Message");
        var summary = string.Join(" — ", new[] { subject, message }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).Distinct(StringComparer.Ordinal));
        if (summary.Length == 0)
        {
            summary = UtelogyJson.String(e, "Feature") ?? "Utelogy alert";
        }

        return new UtelogyAlert(
            id!,
            UtelogyJson.String(e, "AccountKey"),
            Target(UtelogyJson.Object(e, "TargetInfo")),
            UtelogyJson.String(e, "State"),
            severity.Trim(),
            UtelogyJson.Date(e, "Occurred"),
            UtelogyJson.Date(e, "Cleared"),
            summary,
            UtelogyJson.Bool(e, "Acknowledged") == true,
            UtelogyJson.String(e, "AcknowledgeUser"),
            UtelogyJson.Date(e, "AcknowledgeDate"));
    }

    /// <summary>
    /// The object an alert belongs to: TargetInfo.AssetID, else TargetInfo.TargetID when Target is Asset, else the room
    /// (TargetInfo.RoomID, or TargetID when Target is Room). Other targets (server, location, …) are unattributed.
    /// </summary>
    private static string? Target(JsonElement? target)
    {
        if (target is not { } t)
        {
            return null;
        }

        var kind = UtelogyJson.String(t, "Target");
        var targetId = Blank(UtelogyJson.String(t, "TargetID"));
        if (Blank(UtelogyJson.String(t, "AssetID")) is { } assetId)
        {
            return UtelogyIds.Asset(assetId);
        }

        if (kind == "Asset" && targetId is not null)
        {
            return UtelogyIds.Asset(targetId);
        }

        if (Blank(UtelogyJson.String(t, "RoomID")) is { } roomId)
        {
            return UtelogyIds.Room(roomId);
        }

        return kind == "Room" && targetId is not null ? UtelogyIds.Room(targetId) : null;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
