using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;

namespace EnvStackUI.Core.Services;

/// <summary>
/// Menangani daftar, pembuatan, dan penghapusan database pada MariaDB/MySQL serta PostgreSQL
/// dengan validasi identifier ketat dan proteksi terhadap schema sistem.
/// </summary>
public static class DatabaseManager
{
    private static readonly HashSet<string> MysqlSystemDbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "information_schema", "mysql", "performance_schema", "sys"
    };

    private static readonly HashSet<string> PostgresSystemDbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "postgres", "template0", "template1"
    };

    public static string ValidateDbName(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length is 0 or > 63)
        {
            throw new ArgumentException("Database name must be 1 to 63 characters.");
        }

        var first = trimmed[0];
        if (!(char.IsAsciiLetter(first) || first == '_'))
        {
            throw new ArgumentException("Database name must start with an ASCII letter or underscore.");
        }

        for (var i = 1; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                throw new ArgumentException("Database name may only contain letters, numbers, and underscores.");
            }
        }

        return trimmed;
    }

    public static string ValidateDeletableDbName(string engine, string? raw)
    {
        var safe = ValidateDbName(raw);
        var blocked = engine.ToLowerInvariant() switch
        {
            "mysql" => MysqlSystemDbs.Contains(safe),
            "postgres" => PostgresSystemDbs.Contains(safe),
            _ => false
        };

        if (blocked)
        {
            throw new InvalidOperationException($"Cannot delete system database '{safe}'.");
        }
        return safe;
    }

    public static List<string> ListDatabases(string engine, AppConfig config, Inventory inventory)
    {
        return engine.ToLowerInvariant() switch
        {
            "mysql" => ListMysqlDatabases(config, inventory),
            "postgres" => ListPostgresDatabases(config, inventory),
            _ => throw new ArgumentException($"Unsupported database engine: {engine}")
        };
    }

    public static List<string> CreateDatabase(string engine, string name, AppConfig config, Inventory inventory)
    {
        return engine.ToLowerInvariant() switch
        {
            "mysql" => CreateMysqlDatabase(name, config, inventory),
            "postgres" => CreatePostgresDatabase(name, config, inventory),
            _ => throw new ArgumentException($"Unsupported database engine: {engine}")
        };
    }

    public static List<string> DeleteDatabase(string engine, string name, AppConfig config, Inventory inventory)
    {
        return engine.ToLowerInvariant() switch
        {
            "mysql" => DeleteMysqlDatabase(name, config, inventory),
            "postgres" => DeletePostgresDatabase(name, config, inventory),
            _ => throw new ArgumentException($"Unsupported database engine: {engine}")
        };
    }

    private static string FindMysqlClientExe(AppConfig config, Inventory inventory)
    {
        var bin = BinaryScanner.GetActiveBinary(inventory, config, "mysql")
            ?? throw new InvalidOperationException("No MariaDB / MySQL binary is configured.");
        var parent = Path.GetDirectoryName(bin.ExePath) ?? bin.BinDir;
        foreach (var name in new[] { "mariadb.exe", "mysql.exe" })
        {
            var candidate = Path.Combine(parent, name);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException($"mariadb.exe or mysql.exe was not found next to {bin.ExePath}");
    }

    private static string FindPostgresPsqlExe(AppConfig config, Inventory inventory)
    {
        var bin = BinaryScanner.GetActiveBinary(inventory, config, "postgres")
            ?? throw new InvalidOperationException("No PostgreSQL binary is configured.");
        var parent = Path.GetDirectoryName(bin.ExePath) ?? bin.BinDir;
        var psql = Path.Combine(parent, "psql.exe");
        if (File.Exists(psql)) return psql;
        throw new FileNotFoundException($"psql.exe was not found next to {bin.ExePath}");
    }

    public static List<string> ListMysqlDatabases(AppConfig config, Inventory inventory)
    {
        var client = FindMysqlClientExe(config, inventory);
        var portStr = config.Ports.Mysql.ToString();
        var (exit, stdout, stderr) = ProcessUtilities.RunProcess(
            client,
            ["-h", "127.0.0.1", "-u", "root", "-P", portStr, "--protocol=TCP", "-N", "-B", "-e", "SHOW DATABASES;"]);

        if (exit != 0)
        {
            throw new InvalidOperationException($"Could not connect to MariaDB / MySQL on port {portStr}: {stderr.Trim()}");
        }

        return stdout
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrEmpty(s) && !MysqlSystemDbs.Contains(s))
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<string> CreateMysqlDatabase(string name, AppConfig config, Inventory inventory)
    {
        var safe = ValidateDbName(name);
        var client = FindMysqlClientExe(config, inventory);
        var portStr = config.Ports.Mysql.ToString();
        var sql = $"CREATE DATABASE IF NOT EXISTS `{safe}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;";

        var (exit, _, stderr) = ProcessUtilities.RunProcess(
            client,
            ["-h", "127.0.0.1", "-u", "root", "-P", portStr, "--protocol=TCP", "-e", sql]);

        if (exit != 0)
        {
            throw new InvalidOperationException($"Failed to create database '{safe}': {stderr.Trim()}");
        }

        return ListMysqlDatabases(config, inventory);
    }

    public static List<string> DeleteMysqlDatabase(string name, AppConfig config, Inventory inventory)
    {
        var safe = ValidateDeletableDbName("mysql", name);
        var client = FindMysqlClientExe(config, inventory);
        var portStr = config.Ports.Mysql.ToString();
        var sql = $"DROP DATABASE IF EXISTS `{safe}`;";

        var (exit, _, stderr) = ProcessUtilities.RunProcess(
            client,
            ["-h", "127.0.0.1", "-u", "root", "-P", portStr, "--protocol=TCP", "-e", sql]);

        if (exit != 0)
        {
            throw new InvalidOperationException($"Failed to delete database '{safe}': {stderr.Trim()}");
        }

        return ListMysqlDatabases(config, inventory);
    }

    public static List<string> ListPostgresDatabases(AppConfig config, Inventory inventory)
    {
        var psql = FindPostgresPsqlExe(config, inventory);
        var portStr = config.Ports.Postgres.ToString();
        var (exit, stdout, stderr) = ProcessUtilities.RunProcess(
            psql,
            ["-h", "127.0.0.1", "-p", portStr, "-U", "postgres", "-d", "postgres", "-t", "-A", "-c",
             "SELECT datname FROM pg_database WHERE datistemplate = false ORDER BY datname;"]);

        if (exit != 0)
        {
            throw new InvalidOperationException($"Could not connect to PostgreSQL on port {portStr}: {stderr.Trim()}");
        }

        return stdout
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrEmpty(s) && !s.Equals("postgres", StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<string> CreatePostgresDatabase(string name, AppConfig config, Inventory inventory)
    {
        var safe = ValidateDbName(name);
        var psql = FindPostgresPsqlExe(config, inventory);
        var portStr = config.Ports.Postgres.ToString();
        var sql = $"CREATE DATABASE \"{safe}\";";

        var (exit, _, stderr) = ProcessUtilities.RunProcess(
            psql,
            ["-h", "127.0.0.1", "-p", portStr, "-U", "postgres", "-d", "postgres", "-c", sql]);

        if (exit != 0 && !stderr.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Failed to create PostgreSQL database '{safe}': {stderr.Trim()}");
        }

        return ListPostgresDatabases(config, inventory);
    }

    public static List<string> DeletePostgresDatabase(string name, AppConfig config, Inventory inventory)
    {
        var safe = ValidateDeletableDbName("postgres", name);
        var psql = FindPostgresPsqlExe(config, inventory);
        var portStr = config.Ports.Postgres.ToString();
        var sql = $"DROP DATABASE IF EXISTS \"{safe}\" WITH (FORCE);";

        var (exit, _, stderr) = ProcessUtilities.RunProcess(
            psql,
            ["-h", "127.0.0.1", "-p", portStr, "-U", "postgres", "-d", "postgres", "-c", sql]);

        if (exit != 0)
        {
            throw new InvalidOperationException($"Failed to delete PostgreSQL database '{safe}': {stderr.Trim()}");
        }

        return ListPostgresDatabases(config, inventory);
    }
}
