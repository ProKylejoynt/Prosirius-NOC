using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Application.Common;
using Prosirius.Noc.Domain.Common;

namespace Prosirius.Noc.UnitTests.Application;

public sealed class PasswordHashingTests
{
    [Fact]
    public void Hash_round_trips_and_is_salted()
    {
        var first = PasswordHashing.Hash("Correct-Horse-Battery");
        var second = PasswordHashing.Hash("Correct-Horse-Battery");
        Assert.NotEqual(first, second);
        Assert.StartsWith("pbkdf2-sha256$600000$", first, StringComparison.Ordinal);
        Assert.True(PasswordHashing.Verify("Correct-Horse-Battery", first));
        Assert.False(PasswordHashing.Verify("correct-horse-battery", first));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2-sha256$1000$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$600000$!!!$AAAA")]
    [InlineData("md5$600000$AAAA$AAAA")]
    public void Malformed_or_weak_hashes_never_verify(string stored) => Assert.False(PasswordHashing.Verify("anything", stored));

    [Theory]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    [InlineData("xx-jane.doe-xx-long")]
    public void Weak_passwords_are_rejected(string password) =>
        Assert.Throws<DomainValidationException>(() => LocalAccountService.ValidatePassword("p", password, "jane.doe"));

    [Fact]
    public void Object_ids_are_namespaced_so_they_cannot_collide_with_entra_or_development_ids()
    {
        Assert.True(LocalAccountService.TryParseObjectId("local:" + Guid.NewGuid().ToString("N"), out _));
        Assert.False(LocalAccountService.TryParseObjectId(Guid.NewGuid().ToString(), out _));
        Assert.False(LocalAccountService.TryParseObjectId("dev-0001-sysadmin", out _));
    }
}
