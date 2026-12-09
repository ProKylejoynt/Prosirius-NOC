namespace Prosirius.Noc.Infrastructure.Persistence;

public enum DatabaseProvider
{
    /// <summary>Development and automated tests only. Production selection is governed by ADR 0004.</summary>
    Sqlite = 1,
    PostgreSql = 2,
}

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Sqlite;

    /// <summary>Apply pending migrations at start-up. Enabled for development; production uses the migration command.</summary>
    public bool ApplyMigrationsOnStartup { get; set; }

    /// <summary>Allows SQLite outside Development/Testing. Must stay false until an ADR approves it for production.</summary>
    public bool AllowSqliteInProduction { get; set; }

    public const string SqliteMigrationsAssembly = "Prosirius.Noc.Migrations.Sqlite";
    public const string PostgreSqlMigrationsAssembly = "Prosirius.Noc.Migrations.PostgreSql";
}
