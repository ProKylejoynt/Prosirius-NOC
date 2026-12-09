using System.Text.RegularExpressions;
using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.Domain.Settings;

/// <summary>Application branding. Prosirius is the default; validated to prevent markup or CSS injection.</summary>
public sealed partial class BrandingSettings : Entity
{
    public const string DefaultProductName = "Prosirius NOC";
    public const string DefaultOrganisationName = "Prosirius";
    public const string DefaultPrimaryColour = "#0B4F8A";
    public const string DefaultAccentColour = "#F28C28";

    public string ProductName { get; set; } = DefaultProductName;
    public string OrganisationName { get; set; } = DefaultOrganisationName;
    public string PrimaryColour { get; set; } = DefaultPrimaryColour;
    public string AccentColour { get; set; } = DefaultAccentColour;

    public static void Validate(string productName, string organisationName, string primaryColour, string accentColour)
    {
        var errors = new Dictionary<string, string[]>();
        CheckText(errors, nameof(ProductName), productName, 60);
        CheckText(errors, nameof(OrganisationName), organisationName, 100);
        if (!HexColour().IsMatch(primaryColour ?? string.Empty))
        {
            errors[nameof(PrimaryColour)] = ["Use a hex colour such as #0B4F8A."];
        }

        if (!HexColour().IsMatch(accentColour ?? string.Empty))
        {
            errors[nameof(AccentColour)] = ["Use a hex colour such as #F28C28."];
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException(errors);
        }
    }

    private static void CheckText(Dictionary<string, string[]> errors, string field, string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors[field] = ["Required."];
        }
        else if (value.Length > max)
        {
            errors[field] = [$"Must be {max} characters or fewer."];
        }
        else if (value.IndexOfAny(['<', '>', '{', '}', '"']) >= 0)
        {
            errors[field] = ["Must not contain markup characters."];
        }
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColour();
}

/// <summary>Non-secret application setting. Secrets are never stored here.</summary>
public sealed class AppSetting : Entity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public static class AppSettingKeys
{
    public const string DefaultPollingIntervalSeconds = "Polling.DefaultIntervalSeconds";
}

/// <summary>
/// Encrypted secret stored apart from ordinary settings. The plaintext never leaves the server process and
/// is never returned by any API; only metadata is listed.
/// </summary>
public sealed class SecretEntry : Entity
{
    public string Name { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string ProtectedValue { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
}
