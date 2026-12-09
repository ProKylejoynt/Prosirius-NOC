using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Prosirius.Noc.Application.Audit;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Monitoring;
using Prosirius.Noc.Domain.Operations;
using Prosirius.Noc.Domain.Settings;

namespace Prosirius.Noc.Application.Settings;

public sealed record BrandingDto(string ProductName, string OrganisationName, string PrimaryColour, string AccentColour);
public sealed record ApplicationSettingsDto(int DefaultPollingIntervalSeconds, int MinimumPollingIntervalSeconds, int MaximumPollingIntervalSeconds);

public sealed class SettingsService(INocDbContext db, IAuditWriter audit)
{
    public async Task<BrandingDto> GetBrandingAsync(CancellationToken ct)
    {
        var b = await db.Branding.AsNoTracking().FirstOrDefaultAsync(ct) ?? new BrandingSettings();
        return new BrandingDto(b.ProductName, b.OrganisationName, b.PrimaryColour, b.AccentColour);
    }

    public async Task<BrandingDto> UpdateBrandingAsync(BrandingDto request, CancellationToken ct)
    {
        BrandingSettings.Validate(request.ProductName, request.OrganisationName, request.PrimaryColour, request.AccentColour);
        var b = await db.Branding.FirstOrDefaultAsync(ct);
        if (b is null)
        {
            b = new BrandingSettings();
            db.Branding.Add(b);
        }

        var before = new BrandingDto(b.ProductName, b.OrganisationName, b.PrimaryColour, b.AccentColour);
        b.ProductName = request.ProductName.Trim();
        b.OrganisationName = request.OrganisationName.Trim();
        b.PrimaryColour = request.PrimaryColour.ToUpperInvariant();
        b.AccentColour = request.AccentColour.ToUpperInvariant();
        audit.Stage(new AuditEntry(AuditCategories.Settings, "branding.update", AuditOutcome.Success, "Branding", b.Id.ToString(), null, new { before, after = request }));
        await db.SaveChangesAsync(ct);
        return await GetBrandingAsync(ct);
    }

    public async Task<ApplicationSettingsDto> GetApplicationSettingsAsync(CancellationToken ct) =>
        new(await GetDefaultPollingSecondsAsync(ct), PollingIntervalResolver.AbsoluteMinimumSeconds, PollingIntervalResolver.AbsoluteMaximumSeconds);

    public async Task<int> GetDefaultPollingSecondsAsync(CancellationToken ct)
    {
        var value = await db.AppSettings.AsNoTracking().Where(s => s.Key == AppSettingKeys.DefaultPollingIntervalSeconds).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ? seconds : PollingIntervalResolver.DefaultSeconds;
    }

    public async Task<ApplicationSettingsDto> UpdateApplicationSettingsAsync(ApplicationSettingsDto request, CancellationToken ct)
    {
        PollingIntervalResolver.Validate(request.DefaultPollingIntervalSeconds, "defaultPollingIntervalSeconds");
        var setting = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSettingKeys.DefaultPollingIntervalSeconds, ct);
        if (setting is null)
        {
            setting = new AppSetting { Key = AppSettingKeys.DefaultPollingIntervalSeconds };
            db.AppSettings.Add(setting);
        }

        var before = setting.Value;
        setting.Value = request.DefaultPollingIntervalSeconds.ToString(CultureInfo.InvariantCulture);
        audit.Stage(new AuditEntry(AuditCategories.Settings, "settings.update", AuditOutcome.Success, "AppSetting", setting.Key, null, new { key = setting.Key, before, after = setting.Value }));
        await db.SaveChangesAsync(ct);
        return await GetApplicationSettingsAsync(ct);
    }
}
