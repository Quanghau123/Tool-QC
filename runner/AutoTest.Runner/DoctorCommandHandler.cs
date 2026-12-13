using System.Net.Sockets;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Abstractions;
using AutoTest.Core;

namespace AutoTest.Runner;

/// <summary>
/// Diagnoses CLI, workspace mapping, environment URLs, TCP services, and Web UI availability in one command.
/// Logic: Reports actionable pass/warn/fail checks with exact fix commands instead of raw stack traces.
/// Warning: Never print secret values in doctor output; redact connection strings and tokens.
/// </summary>
public static class DoctorCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static async Task<int> ExecuteAsync(CliOptions options)
    {
        List<DoctorCheck> checks = [];
        string version = typeof(CliArguments).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "1.0.0";
        checks.Add(new("cli", "ok", $"toolqc {version}", null));

        UserToolQcConfigData userConfig = UserToolQcConfig.Load();
        checks.Add(new(
            "user-config",
            File.Exists(UserToolQcConfig.GetConfigFilePath()) ? "ok" : "warn",
            File.Exists(UserToolQcConfig.GetConfigFilePath())
                ? $"Đã nạp {UserToolQcConfig.GetConfigFilePath()}"
                : $"Chưa có {UserToolQcConfig.GetConfigFilePath()} (đang dùng mặc định).",
            File.Exists(UserToolQcConfig.GetConfigFilePath()) ? null : "toolqc config set default_env local"));

        ResolvedProjectWorkspace? workspace = null;
        try
        {
            workspace = WorkspaceProjectResolver.Resolve(new(
                ProjectDirectory: options.ProjectDirectory,
                ProjectsRoot: options.ProjectsRoot,
                ProjectName: options.ProjectName,
                CurrentDirectory: Directory.GetCurrentDirectory()));
            checks.Add(new("workspace", "ok", $"{workspace.ProjectName} ({workspace.ProjectDirectory})", null));
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or InvalidDataException)
        {
            checks.Add(new(
                "workspace",
                "fail",
                exception.Message,
                "Chạy 'toolqc init' (sạch Git) hoặc 'toolqc init --shared' (tạo ./toolqc/ trong repo)."));
        }

        if (workspace is not null)
            await InspectWorkspaceAsync(workspace, options, userConfig, checks);

        string? webDll = UiCommandLauncher.FindWebHostAssembly();
        checks.Add(new(
            "web-ui",
            webDll is not null ? "ok" : "warn",
            webDll is not null ? $"Sẵn sàng ({webDll})" : "Chưa tìm thấy AutoTest.Web để chạy 'toolqc ui'.",
            webDll is not null ? null : "toolqc config set toolqc_home <duong-dan-repo-Tool-QC>"));

        bool hasFailure = checks.Any(check => check.Status == "fail");
        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                healthy = !hasFailure,
                checks,
            }, JsonOptions));
            return hasFailure ? 2 : 0;
        }

        foreach (DoctorCheck check in checks)
        {
            string tag = check.Status.ToUpperInvariant();
            Console.WriteLine($"[{tag}] {check.Name}: {check.Detail}");
            if (!string.IsNullOrWhiteSpace(check.FixHint))
                Console.WriteLine($"       Gợi ý: {check.FixHint}");
        }
        return hasFailure ? 2 : 0;
    }

    private static async Task InspectWorkspaceAsync(
        ResolvedProjectWorkspace workspace,
        CliOptions options,
        UserToolQcConfigData userConfig,
        List<DoctorCheck> checks)
    {
        ProjectSpec project;
        try
        {
            project = SpecLoader.Project(Path.Combine(workspace.ProjectDirectory, "project.json"));
            int caseCount = Directory.Exists(Path.Combine(workspace.ProjectDirectory, "testcases"))
                ? SpecLoader.Cases(Path.Combine(workspace.ProjectDirectory, "testcases"), project.Name).Count()
                : 0;
            checks.Add(new("testcases", caseCount > 0 ? "ok" : "warn", $"Tìm thấy {caseCount} testcase.", caseCount > 0 ? null : "Thêm file JSON vào thư mục testcases/"));
        }
        catch (Exception exception)
        {
            checks.Add(new("project-spec", "fail", exception.Message, "Kiểm tra lại project.json và testcases/*.json"));
            return;
        }

        List<string> envFiles = [];
        if (!string.IsNullOrWhiteSpace(workspace.SharedEnvironmentDirectory))
            envFiles.Add(Path.Combine(workspace.SharedEnvironmentDirectory, ".env"));
        envFiles.Add(Path.Combine(workspace.ProjectDirectory, ".env"));
        EnvironmentStore env = EnvironmentStore.Load(envFiles, UserToolQcConfig.ToEnvironmentDefaults(userConfig));
        if (!string.IsNullOrWhiteSpace(options.UrlOverride))
            env.SetOverride(project.BaseUrlVariable, options.UrlOverride);

        string? baseUrl = env.Get(project.BaseUrlVariable);
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? parsedUri))
        {
            checks.Add(new(
                "base-url",
                "fail",
                $"Thiếu hoặc sai định dạng {project.BaseUrlVariable}.",
                $"Chạy nhanh 'toolqc run --url http://localhost:5000' hoặc đặt {project.BaseUrlVariable} trong '{Path.Combine(workspace.ProjectDirectory, ".env")}'."));
        }
        else
        {
            (bool reachable, string message) = await ProbeHttpAsync(parsedUri);
            checks.Add(new(
                "base-url",
                reachable ? "ok" : "warn",
                $"{project.BaseUrlVariable}={baseUrl} ({message})",
                reachable ? null : "Đảm bảo backend API đang chạy trước khi thực thi 'toolqc run'."));
        }

        foreach ((string key, string value) in env.LoadedEntries)
        {
            if (!key.Contains("CONNECTION_STRING", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(value))
                continue;
            (string? host, int port) = ParseHostPort(value, key.Contains("REDIS", StringComparison.OrdinalIgnoreCase) ? 6379 : 5432);
            if (string.IsNullOrWhiteSpace(host)) continue;
            bool tcpOk = await ProbeTcpAsync(host, port);
            checks.Add(new(
                $"tcp:{key}",
                tcpOk ? "ok" : "warn",
                $"{host}:{port} ({(tcpOk ? "kết nối thành công" : "không kết nối được")})",
                tcpOk ? null : $"Kiểm tra dịch vụ tại {host}:{port} đã khởi động chưa."));
        }
    }

    private static async Task<(bool Reachable, string Message)> ProbeHttpAsync(Uri uri)
    {
        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(3) };
            using HttpRequestMessage request = new(HttpMethod.Head, uri);
            using HttpResponseMessage response = await client.SendAsync(request);
            return (true, $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception exception)
        {
            return (false, exception.GetBaseException().Message);
        }
    }

    private static async Task<bool> ProbeTcpAsync(string host, int port)
    {
        try
        {
            using TcpClient client = new();
            await client.ConnectAsync(host, port).WaitAsync(TimeSpan.FromSeconds(2));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (string? Host, int Port) ParseHostPort(string connectionString, int defaultPort)
    {
        Dictionary<string, string> parts = connectionString
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(part => part.Length == 2)
            .ToDictionary(part => part[0].Trim(), part => part[1].Trim(), StringComparer.OrdinalIgnoreCase);
        string? host = parts.GetValueOrDefault("Host") ?? parts.GetValueOrDefault("Server");
        int port = int.TryParse(parts.GetValueOrDefault("Port"), out int parsed) ? parsed : defaultPort;
        return (host, port);
    }

    private sealed record DoctorCheck(string Name, string Status, string Detail, string? FixHint);
}
