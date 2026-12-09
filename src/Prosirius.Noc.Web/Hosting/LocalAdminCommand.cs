using System.Text;
using Prosirius.Noc.Application.Access;
using Prosirius.Noc.Domain.Common;
using Prosirius.Noc.Infrastructure.Access;

namespace Prosirius.Noc.Web.Hosting;

/// <summary>
/// <c>Prosirius.Noc.Web.exe --create-local-admin &lt;user-name&gt;</c>: creates the first local System Administrator
/// from the host console. Running it requires access to the host and the protected configuration, which is the trust
/// boundary for bootstrapping. The password is read from the console without echo and is never logged.
/// </summary>
public static class LocalAdminCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, NocAuthenticationOptions options, string? userName)
    {
        if (!options.LocalAccounts.Enabled)
        {
            Console.Error.WriteLine("Local accounts are disabled. Set Authentication:LocalAccounts:Enabled=true first (docs/operations/configuration.md).");
            return 2;
        }

        if (string.IsNullOrWhiteSpace(userName) || userName.StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Usage: Prosirius.Noc.Web.exe --create-local-admin <user-name>");
            return 2;
        }

        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Run this command interactively; the password must be typed at the console.");
            return 2;
        }

        Console.Write("Display name: ");
        var displayName = Console.ReadLine() ?? string.Empty;
        var password = ReadHidden("Password (at least 12 characters): ");
        var confirm = ReadHidden("Confirm password: ");
        if (!string.Equals(password, confirm, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("The passwords do not match. Nothing was created.");
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        // Audit records this as a system action; no customer data is touched.
        scope.ServiceProvider.GetRequiredService<ScopedAccessState>().Set(new AccessContext(null, "console", false, new HashSet<Domain.Identity.FixedRole>(), new HashSet<Domain.Identity.Permission>(), CustomerScope.None));
        try
        {
            var account = await scope.ServiceProvider.GetRequiredService<LocalAccountService>()
                .CreateBootstrapAdministratorAsync(userName, displayName, password, CancellationToken.None);
            Console.WriteLine($"Created local System Administrator '{account.UserName}'. Assign customers to this user, or create customers while signed in as it.");
            return 0;
        }
        catch (DomainValidationException ex)
        {
            foreach (var (field, messages) in ex.Errors)
            {
                Console.Error.WriteLine($"{field}: {string.Join(" ", messages)}");
            }

            return 1;
        }
        catch (ConflictException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static string ReadHidden(string prompt)
    {
        Console.Write(prompt);
        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return value.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (value.Length > 0)
                {
                    value.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                value.Append(key.KeyChar);
            }
        }
    }
}
