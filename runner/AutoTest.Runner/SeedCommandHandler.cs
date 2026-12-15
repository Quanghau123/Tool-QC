using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoTest.Abstractions;
using AutoTest.Core;
using Npgsql;

namespace AutoTest.Runner;

/// <summary>
/// Clones a non-production PostgreSQL database and executes idempotent .sql seed scripts for repeatable testing.
/// Logic: Supports `--clone-from` (isolated template clone + .env update) and `--file` SQL seeding via Npgsql.
/// Warning: Strictly blocks production databases and production hosts unless ALLOW_PRODUCTION=true.
/// </summary>
internal static partial class SeedCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ValidDbNameRegex();

    public static async Task<int> ExecuteAsync(CliOptions options)
    {
        if (!ProbeWorkspaceSession.TryLoadForSeed(options, out ProbeWorkspaceSession? session, out int errorCode, out string? errorMessage) || session is null)
        {
            ProbeWorkspaceSession.WriteError(options.JsonOutput, errorCode, errorMessage ?? "Không thể nạp workspace.");
            return errorCode;
        }

        try
        {
            string? clonedDbName = null;
            if (!string.IsNullOrWhiteSpace(options.CloneFrom))
            {
                clonedDbName = await CloneDatabaseAsync(options, session);
                // Reload env so subsequent seed script execution uses the newly cloned DB_CONNECTION_STRING.
                if (!ProbeWorkspaceSession.TryLoadForSeed(options, out session, out errorCode, out errorMessage) || session is null)
                {
                    ProbeWorkspaceSession.WriteError(options.JsonOutput, errorCode, errorMessage ?? "Không thể nạp lại workspace sau khi clone DB.");
                    return errorCode;
                }
            }

            string seedPath = ResolveSeedPath(options, session.Workspace.ProjectDirectory);
            bool executedSeedFile = false;
            if (File.Exists(seedPath))
            {
                string connStr = ResolveTargetConnectionString(session);
                await ExecuteSqlFileAsync(connStr, seedPath);
                executedSeedFile = true;
            }
            else if (string.IsNullOrWhiteSpace(options.CloneFrom))
            {
                ProbeWorkspaceSession.WriteError(options.JsonOutput, 2, $"Không tìm thấy file seed SQL tại '{seedPath}'.");
                return 2;
            }

            if (options.JsonOutput)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    project = session.Workspace.ProjectName,
                    clonedDatabase = clonedDbName,
                    seedFileExecuted = executedSeedFile,
                    seedFile = executedSeedFile ? seedPath : null,
                }, JsonOptions));
                return 0;
            }

            if (clonedDbName is not null)
                Console.WriteLine($"Đã clone DB test cô lập '{clonedDbName}' và cập nhật DB_CONNECTION_STRING vào .env.");
            if (executedSeedFile)
                Console.WriteLine($"Đã nạp dữ liệu seed từ '{seedPath}'.");
            return 0;
        }
        catch (Exception exception)
        {
            string msg = session is null
                ? exception.GetBaseException().Message
                : SecretRedactor.Redact(exception.GetBaseException().Message, session.Environment);
            ProbeWorkspaceSession.WriteError(options.JsonOutput, 2, msg);
            return 2;
        }
    }

    internal static async Task ExecuteSeedIfConfiguredAsync(
        CliOptions options,
        ResolvedProjectWorkspace workspace,
        ProjectSpec project,
        EnvironmentStore env)
    {
        bool shouldSeed = options.SeedBeforeRun || env.Bool("AUTO_SEED");
        if (!shouldSeed) return;

        string seedPath = ResolveSeedPath(options, workspace.ProjectDirectory);
        if (!File.Exists(seedPath))
            throw new FileNotFoundException($"--seed / AUTO_SEED đã bật nhưng không tìm thấy file '{seedPath}'.");

        string connStr = env.Require("DB_CONNECTION_STRING");
        GuardNonProductionConnectionString(project, env, connStr);
        await ExecuteSqlFileAsync(connStr, seedPath);
    }

    private static async Task<string> CloneDatabaseAsync(CliOptions options, ProbeWorkspaceSession session)
    {
        string rawSource = options.CloneFrom!.Contains('=', StringComparison.Ordinal)
            ? options.CloneFrom!
            : session.Environment.Require(options.CloneFrom!);

        GuardNonProductionConnectionString(session.Project, session.Environment, rawSource);

        NpgsqlConnectionStringBuilder sourceBuilder = new(rawSource);
        string sourceDb = sourceBuilder.Database ?? throw new InvalidDataException("Chuỗi kết nối nguồn thiếu tên Database.");
        string targetDb = string.IsNullOrWhiteSpace(options.TestDbName) ? $"{sourceDb}_toolqc_test" : options.TestDbName.Trim();

        if (!ValidDbNameRegex().IsMatch(sourceDb) || !ValidDbNameRegex().IsMatch(targetDb))
            throw new InvalidDataException("Tên database chỉ được chứa chữ cái, số và dấu gạch dưới.");
        if (sourceDb.Equals(targetDb, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Database đích để clone phải khác với database nguồn.");

        NpgsqlConnectionStringBuilder adminBuilder = new(rawSource) { Database = "postgres" };
        await using NpgsqlConnection adminConn = new(adminBuilder.ConnectionString);
        await adminConn.OpenAsync();

        await using (NpgsqlCommand terminateCmd = new(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @targetDb AND pid <> pg_backend_pid();",
            adminConn))
        {
            terminateCmd.Parameters.AddWithValue("targetDb", targetDb);
            await terminateCmd.ExecuteNonQueryAsync();
        }

        await using (NpgsqlCommand dropCmd = new($"DROP DATABASE IF EXISTS \"{targetDb}\";", adminConn))
            await dropCmd.ExecuteNonQueryAsync();

        await using (NpgsqlCommand createCmd = new($"CREATE DATABASE \"{targetDb}\" WITH TEMPLATE \"{sourceDb}\";", adminConn))
            await createCmd.ExecuteNonQueryAsync();

        NpgsqlConnectionStringBuilder targetBuilder = new(rawSource) { Database = targetDb };
        string envPath = Path.Combine(session.Workspace.ProjectDirectory, ".env");
        EnvCommandHandler.UpsertEnvKey(envPath, "DB_CONNECTION_STRING", targetBuilder.ConnectionString);

        return targetDb;
    }

    private static string ResolveTargetConnectionString(ProbeWorkspaceSession session)
    {
        string connStr = session.Environment.Require("DB_CONNECTION_STRING");
        GuardNonProductionConnectionString(session.Project, session.Environment, connStr);
        return connStr;
    }

    private static string ResolveSeedPath(CliOptions options, string workspaceDir)
    {
        string defaultPath = Path.Combine(workspaceDir, "seed", "seed.sql");
        string resolved = string.IsNullOrWhiteSpace(options.SeedFile)
            ? defaultPath
            : Path.GetFullPath(Path.IsPathRooted(options.SeedFile) ? options.SeedFile : Path.Combine(workspaceDir, options.SeedFile));

        if (!WorkspaceProjectResolver.IsPathWithinDirectory(resolved, workspaceDir))
            throw new InvalidDataException("File seed SQL phải nằm bên trong workspace.");
        return resolved;
    }

    private static async Task ExecuteSqlFileAsync(string connectionString, string seedPath)
    {
        string sql = await File.ReadAllTextAsync(seedPath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(sql)) return;

        await using NpgsqlConnection conn = new(connectionString);
        await conn.OpenAsync();
        await using NpgsqlCommand cmd = new(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static void GuardNonProductionConnectionString(ProjectSpec project, EnvironmentStore env, string connectionString)
    {
        if (string.Equals(env.Get("TEST_ENV"), "production", StringComparison.OrdinalIgnoreCase) && !env.Bool("ALLOW_PRODUCTION"))
            throw new InvalidOperationException("Môi trường production đang bị chặn để bảo vệ dữ liệu.");

        NpgsqlConnectionStringBuilder builder = new(connectionString);
        string host = builder.Host ?? string.Empty;
        bool isProdHost = (project.Safety?.ProductionHosts ?? []).Any(prod => host.Equals(prod, StringComparison.OrdinalIgnoreCase));
        if (isProdHost && !env.Bool("ALLOW_PRODUCTION"))
            throw new InvalidOperationException("Database thuộc productionHosts đang bị chặn để bảo vệ dữ liệu.");
    }
}
