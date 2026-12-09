using System.Text.Json;

namespace Prosirius.Noc.Connectors.Utelogy;

/// <summary>
/// Non-secret settings of one Utelogy instance, stored as JSON:
/// <c>{"baseUrl":"https://portal.utelogy.com","selectedFields":["asset.ModelName"]}</c>.
/// The API key is never part of settings; it is a separate encrypted secret.
/// </summary>
public sealed record UtelogySettings(Uri BaseUrl, IReadOnlyList<string> SelectedFields)
{
    public const int MaxSelectedFields = 50;

    public static UtelogySettings Parse(string? json, bool allowLoopbackHttp, out Dictionary<string, string[]> errors)
    {
        errors = [];
        var baseUrl = UtelogyManifest.DefaultBaseUrl;
        var fields = new List<string>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return new UtelogySettings(baseUrl, fields);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            errors["settings"] = ["Settings must be a JSON object."];
            return new UtelogySettings(baseUrl, fields);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors["settings"] = ["Settings must be a JSON object."];
                return new UtelogySettings(baseUrl, fields);
            }

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "baseUrl":
                        if (property.Value.ValueKind == JsonValueKind.Null)
                        {
                            break;
                        }

                        if (property.Value.ValueKind != JsonValueKind.String)
                        {
                            errors["baseUrl"] = ["Must be a URL string."];
                            break;
                        }

                        if (!TryValidateBaseUrl(property.Value.GetString(), allowLoopbackHttp, out var parsed, out var urlError))
                        {
                            errors["baseUrl"] = [urlError!];
                            break;
                        }

                        baseUrl = parsed!;
                        break;
                    case "selectedFields":
                        if (property.Value.ValueKind != JsonValueKind.Array)
                        {
                            errors["selectedFields"] = ["Must be a list of field keys."];
                            break;
                        }

                        foreach (var item in property.Value.EnumerateArray())
                        {
                            var key = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                            if (key is null || !UtelogyManifest.Fields.Any(f => string.Equals(f.Key, key, StringComparison.Ordinal)))
                            {
                                errors["selectedFields"] = [$"Unknown or unverified field '{key}'. Only documented Utelogy fields can be selected."];
                                break;
                            }

                            if (!fields.Contains(key, StringComparer.Ordinal))
                            {
                                fields.Add(key);
                            }
                        }

                        if (fields.Count > MaxSelectedFields)
                        {
                            errors["selectedFields"] = [$"Select at most {MaxSelectedFields} fields."];
                        }

                        break;
                    default:
                        errors[property.Name] = ["Unknown setting."];
                        break;
                }
            }
        }

        return new UtelogySettings(baseUrl, fields);
    }

    /// <summary>
    /// Base URL rules: absolute https URL with host only (no credentials, path, query or fragment). Plain http is
    /// allowed only for loopback hosts and only when the host explicitly enables it (test harness).
    /// </summary>
    public static bool TryValidateBaseUrl(string? value, bool allowLoopbackHttp, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var candidate))
        {
            error = "Must be an absolute URL such as https://portal.utelogy.com.";
            return false;
        }

        var secure = candidate.Scheme == Uri.UriSchemeHttps;
        var loopbackHttp = allowLoopbackHttp && candidate.Scheme == Uri.UriSchemeHttp && candidate.IsLoopback;
        if (!secure && !loopbackHttp)
        {
            error = "Must use https.";
            return false;
        }

        if (!string.IsNullOrEmpty(candidate.UserInfo) || !string.IsNullOrEmpty(candidate.Query) || !string.IsNullOrEmpty(candidate.Fragment) || candidate.AbsolutePath != "/")
        {
            error = "Must be the portal address only, with no path, query, fragment or credentials.";
            return false;
        }

        uri = new Uri(candidate.GetLeftPart(UriPartial.Authority) + "/");
        return true;
    }
}
