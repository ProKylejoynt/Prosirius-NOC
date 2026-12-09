using System.Globalization;
using System.Security.Cryptography;

namespace Prosirius.Noc.Application.Common;

/// <summary>
/// PBKDF2-HMAC-SHA256 password hashing (OWASP-recommended 600,000 iterations, 128-bit salt, 256-bit key).
/// Format: <c>pbkdf2-sha256$iterations$salt(base64)$hash(base64)</c>, so the work factor can be raised later.
/// </summary>
public static class PasswordHashing
{
    public const int Iterations = 600_000;
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;
    private const string Scheme = "pbkdf2-sha256";

    // Verified against when the user name is unknown so that response time does not reveal which accounts exist.
    private static readonly Lazy<string> DummyHash = new(() => Hash(Guid.NewGuid().ToString("N")));

    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeyBytes);
        return string.Join('$', Scheme, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(key));
    }

    public static bool Verify(string password, string storedHash)
    {
        ArgumentNullException.ThrowIfNull(password);
        var parts = (storedHash ?? string.Empty).Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations < 100_000)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Spends the same work as a real verification; used when no account matches.</summary>
    public static void VerifyAgainstDummy(string password) => Verify(password ?? string.Empty, DummyHash.Value);
}
