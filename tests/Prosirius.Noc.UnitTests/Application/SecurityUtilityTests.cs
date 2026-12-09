using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Application.Hierarchy;
using Prosirius.Noc.Connectors.Abstractions;
using Prosirius.Noc.Domain.Integrations;
using Prosirius.Noc.Infrastructure.Connectors;

namespace Prosirius.Noc.UnitTests.Application;

public sealed class SensitiveDataRedactorTests
{
    [Theory]
    [InlineData("Authorization: Bearer abc.def-ghi", "abc.def-ghi")]
    [InlineData("Host=db;Username=noc;Password=S3cr3t!;", "S3cr3t!")] // secret-scan: allow (fake value)
    [InlineData("client_secret=xyz123&grant_type=client_credentials", "xyz123")]
    [InlineData("token: 'quoted value'", "quoted value")]
    [InlineData("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl here", "eyJhbGciOiJIUzI1NiJ9")] // secret-scan: allow (fake value)
    public void Secrets_are_removed_from_text(string input, string secret)
    {
        var redacted = SensitiveDataRedactor.Redact(input)!;
        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.Mask, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Sensitive_keys_are_masked_in_structured_details()
    {
        var json = SensitiveDataRedactor.RedactToJson(new { name = "Utelogy", clientSecret = "abc", nested = new { apiKey = "k", note = "password=p" } })!;
        Assert.DoesNotContain("\"abc\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"k\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("password=p", json, StringComparison.Ordinal);
        Assert.Contains("Utelogy", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Ordinary_text_is_unchanged() => Assert.Equal("Customer ACME created", SensitiveDataRedactor.Redact("Customer ACME created"));
}

public sealed class CsvCellTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+SUM(A1)", "'+SUM(A1)")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("plain", "plain")]
    public void Cells_are_escaped_and_formula_neutralised(string input, string expected) =>
        Assert.Equal(expected, HierarchyService.CsvCell(input));
}

public sealed class ConnectorCatalogTests
{
    [Fact]
    public void Phase_one_catalog_declares_every_platform_but_implements_none()
    {
        var catalog = new ConnectorCatalog([]);
        Assert.Equal(IntegrationTypeKeys.All.Order(), catalog.Manifests.Select(m => m.TypeKey).Order());
        Assert.All(catalog.Manifests, m =>
        {
            Assert.Equal(ConnectorImplementationStatus.AwaitingVerifiedDocumentation, m.ImplementationStatus);
            Assert.All(m.Capabilities, c => Assert.Equal(CapabilitySupport.Unverified, c.Support));
            Assert.Empty(m.VerifiedActions);
            Assert.False(m.SupportsSourceLinks);
            Assert.Null(catalog.GetImplementation(m.TypeKey));
        });
    }

    [Fact]
    public void Unknown_capability_defaults_to_unverified()
    {
        var manifest = ConnectorManifest.AwaitingDocumentation("x", "X", IntegrationKind.Monitoring) with { Capabilities = [] };
        Assert.Equal(CapabilitySupport.Unverified, manifest.SupportFor(Prosirius.Noc.Domain.Monitoring.MonitoringCategory.Firmware));
    }
}
