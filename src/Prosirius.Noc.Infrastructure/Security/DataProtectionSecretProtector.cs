using Microsoft.AspNetCore.DataProtection;
using Prosirius.Noc.Application.Common;

namespace Prosirius.Noc.Infrastructure.Security;

/// <summary>
/// Protects connector secrets with ASP.NET Core Data Protection under a dedicated purpose string. In production
/// the key ring is persisted to a restricted directory and its keys are encrypted with Windows DPAPI (machine scope),
/// so the database alone cannot be used to recover secrets. See docs/adr/0006-secret-storage.md.
/// </summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    public const string Purpose = "Prosirius.Noc.ConnectorSecrets.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string protectedValue) => _protector.Unprotect(protectedValue);
}
