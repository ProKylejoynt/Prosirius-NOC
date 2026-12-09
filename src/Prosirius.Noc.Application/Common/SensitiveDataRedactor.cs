using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Prosirius.Noc.Application.Common;

/// <summary>
/// Redacts credentials, tokens and connection-string secrets from free text and structured audit details.
/// Used for audit details, error summaries and connector diagnostics.
/// </summary>
public static partial class SensitiveDataRedactor
{
    public const string Mask = "[REDACTED]";

    private static readonly string[] SensitiveKeyFragments =
    [
        "password", "passwd", "pwd", "secret", "token", "apikey", "api_key", "api-key", "authorization",
        "credential", "connectionstring", "clientsecret", "privatekey", "cookie", "session",
    ];

    public static bool IsSensitiveKey(string key)
    {
        var normalised = key.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        return SensitiveKeyFragments.Any(f => normalised.Contains(f.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal));
    }

    public static string? Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = BearerToken().Replace(text, "Bearer " + Mask);
        result = KeyValueSecret().Replace(result, m => m.Groups["key"].Value + m.Groups["sep"].Value + Mask);
        result = Jwt().Replace(result, Mask);
        return result;
    }

    /// <summary>Serialises details to JSON with sensitive keys masked and string values redacted.</summary>
    public static string? RedactToJson(object? details)
    {
        if (details is null)
        {
            return null;
        }

        var node = JsonSerializer.SerializeToNode(details);
        RedactNode(node);
        return node?.ToJsonString();
    }

    private static void RedactNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (IsSensitiveKey(key))
                    {
                        obj[key] = Mask;
                    }
                    else
                    {
                        RedactNode(obj[key]);
                    }
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value && value.TryGetValue<string>(out var s))
                    {
                        array[i] = Redact(s);
                    }
                    else
                    {
                        RedactNode(array[i]);
                    }
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var str):
                var redacted = Redact(str);
                if (!string.Equals(redacted, str, StringComparison.Ordinal) && value.Parent is JsonObject parent)
                {
                    var key = parent.First(p => ReferenceEquals(p.Value, value)).Key;
                    parent[key] = redacted;
                }

                break;
        }
    }

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9\-\._~\+/]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"(?<key>(password|pwd|secret|token|api[_-]?key|client[_-]?secret|access[_-]?token|refresh[_-]?token))(?<sep>\s*[=:]\s*)(""[^""]*""|'[^']*'|[^;&\s,""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex KeyValueSecret();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+")]
    private static partial Regex Jwt();
}
