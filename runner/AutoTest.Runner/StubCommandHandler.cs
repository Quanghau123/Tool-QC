using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Core;
using AutoTest.Integration.Abstractions;
using AutoTest.Integration.Artifacts;
using AutoTest.Integration.Http;

namespace AutoTest.Runner;

/// <summary>
/// Manages workspace-scoped HTTP stub integration hosts (list, start, status, inspect, stop).
/// Logic: Resolves profiles under &lt;workspace&gt;/integrations/&lt;name&gt;/integration.json and writes artifacts inside workspace.
/// Warning: Enforces ownership instance tokens before shutting down a running stub host.
/// </summary>
public static class StubCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static async Task<int> ExecuteAsync(CliOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.SubAction))
        {
            WriteError(options.JsonOutput, 2, "Thiếu thao tác cho 'toolqc stub'. Dùng: list, start, status, inspect hoặc stop.");
            return 2;
        }

        ResolvedProjectWorkspace workspace;
        try
        {
            workspace = WorkspaceProjectResolver.Resolve(new(
                ProjectDirectory: options.ProjectDirectory,
                ProjectsRoot: options.ProjectsRoot,
                ProjectName: options.ProjectName,
                CurrentDirectory: Directory.GetCurrentDirectory()));
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or InvalidDataException)
        {
            WriteError(options.JsonOutput, 2, exception.Message);
            return 2;
        }

        string artifactsRoot = string.IsNullOrWhiteSpace(options.ArtifactsDirectory)
            ? workspace.ArtifactsDirectory
            : Path.GetFullPath(options.ArtifactsDirectory);

        return options.SubAction switch
        {
            "list" => ListIntegrations(options, workspace),
            "inspect" => InspectIntegration(options, workspace, artifactsRoot),
            "status" => await StatusOrStopAsync(options, workspace, artifactsRoot, stop: false),
            "stop" => await StatusOrStopAsync(options, workspace, artifactsRoot, stop: true),
            "start" => await StartIntegrationAsync(options, workspace, artifactsRoot),
            _ => UnknownAction(options),
        };
    }

    private static int ListIntegrations(CliOptions options, ResolvedProjectWorkspace workspace)
    {
        string integrationsDir = Path.Combine(workspace.ProjectDirectory, "integrations");
        string[] names = Directory.Exists(integrationsDir)
            ? Directory.EnumerateFiles(integrationsDir, "integration.json", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(integrationsDir, Path.GetDirectoryName(path) ?? integrationsDir).Replace('\\', '/'))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];

        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                project = workspace.ProjectName,
                workspace = workspace.ProjectDirectory,
                integrations = names,
            }, JsonOptions));
            return 0;
        }

        if (names.Length == 0)
        {
            Console.WriteLine($"Không có integration profile nào trong {integrationsDir}.");
            return 0;
        }
        foreach (string name in names) Console.WriteLine(name);
        return 0;
    }

    private static int InspectIntegration(CliOptions options, ResolvedProjectWorkspace workspace, string artifactsRoot)
    {
        if (!TryGetIntegrationName(options, out string name))
            return 2;

        string directory = IntegrationDirectory(artifactsRoot, workspace.ProjectName, name);
        if (!Directory.Exists(directory))
        {
            WriteError(options.JsonOutput, 2, "Chưa có integration artifact.");
            return 2;
        }

        string? session = options.SessionId
            ?? ReadCurrentField(directory, "sessionId")
            ?? Directory.EnumerateDirectories(directory)
                .Select(Path.GetFileName)
                .Where(item => item is { Length: > 0 } && char.IsDigit(item[0]))
                .OrderDescending(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(session))
        {
            WriteError(options.JsonOutput, 2, "Chưa có integration artifact.");
            return 2;
        }

        string reportPath = Path.Combine(directory, session, "index.html");
        if (options.JsonOutput)
            Console.WriteLine(JsonSerializer.Serialize(new { project = workspace.ProjectName, integration = name, sessionId = session, reportPath }, JsonOptions));
        else
            Console.WriteLine(reportPath);
        return 0;
    }

    private static async Task<int> StatusOrStopAsync(CliOptions options, ResolvedProjectWorkspace workspace, string artifactsRoot, bool stop)
    {
        if (!TryGetIntegrationName(options, out string name))
            return 2;

        if (!TryLoadProfile(workspace, name, out _, out IntegrationProfile? profile, out string? profileError))
        {
            WriteError(options.JsonOutput, 2, profileError!);
            return 2;
        }

        using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(3) };
        HostHealth? health;
        try
        {
            health = await client.GetFromJsonAsync<HostHealth>($"{profile!.Url.TrimEnd('/')}/__autotest/health", JsonOptions);
        }
        catch (Exception exception)
        {
            WriteError(options.JsonOutput, 2, $"Integration '{workspace.ProjectName}/{name}' không chạy: {exception.Message}");
            return 2;
        }

        if (health is null
            || !health.Project.Equals(workspace.ProjectName, StringComparison.OrdinalIgnoreCase)
            || !health.Integration.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            WriteError(options.JsonOutput, 3, "Cổng đang thuộc Integration Host khác; từ chối thao tác.");
            return 3;
        }

        if (!stop)
        {
            Console.WriteLine(JsonSerializer.Serialize(health, JsonOptions));
            return 0;
        }

        string directory = IntegrationDirectory(artifactsRoot, workspace.ProjectName, name);
        string? expectedToken = ReadCurrentField(directory, "instanceToken");
        if (string.IsNullOrWhiteSpace(expectedToken))
        {
            WriteError(options.JsonOutput, 2, "Thiếu ownership token; từ chối stop.");
            return 2;
        }
        if (!string.Equals(expectedToken, health.InstanceToken, StringComparison.Ordinal))
        {
            WriteError(options.JsonOutput, 3, "Ownership token không khớp; từ chối stop.");
            return 3;
        }

        using HttpRequestMessage request = new(HttpMethod.Post, $"{profile.Url.TrimEnd('/')}/__autotest/shutdown");
        request.Headers.Add("X-AutoTest-Instance", expectedToken);
        using HttpResponseMessage response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        if (options.JsonOutput)
            Console.WriteLine(JsonSerializer.Serialize(new { project = workspace.ProjectName, integration = name, stopped = true }, JsonOptions));
        else
            Console.WriteLine($"Đã yêu cầu dừng Integration Host '{workspace.ProjectName}/{name}'.");
        return 0;
    }

    private static async Task<int> StartIntegrationAsync(CliOptions options, ResolvedProjectWorkspace workspace, string artifactsRoot)
    {
        if (!TryGetIntegrationName(options, out string name))
            return 2;

        if (!TryLoadProfile(workspace, name, out string profilePath, out IntegrationProfile? profile, out string? profileError))
        {
            WriteError(options.JsonOutput, 2, profileError!);
            return 2;
        }

        if (!profile!.Transport.Equals("http", StringComparison.OrdinalIgnoreCase))
        {
            WriteError(options.JsonOutput, 2, $"Transport chưa hỗ trợ: {profile.Transport}");
            return 2;
        }

        if (options.Background && !options.ChildProcess)
        {
            string executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Không xác định được đường dẫn thực thi CLI.");
            bool isWindows = OperatingSystem.IsWindows();
            ProcessStartInfo startInfo = new(executable)
            {
                WorkingDirectory = workspace.ProjectDirectory,
                UseShellExecute = isWindows,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = !isWindows,
                RedirectStandardOutput = !isWindows,
                RedirectStandardError = !isWindows,
            };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "AutoTest.Runner.dll"));

            startInfo.ArgumentList.Add("stub");
            startInfo.ArgumentList.Add("start");
            startInfo.ArgumentList.Add(name);
            startInfo.ArgumentList.Add("--project-dir");
            startInfo.ArgumentList.Add(workspace.ProjectDirectory);
            startInfo.ArgumentList.Add("--artifacts-dir");
            startInfo.ArgumentList.Add(artifactsRoot);
            startInfo.ArgumentList.Add("--child");

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Không khởi động được Integration Host nền.");
            if (options.JsonOutput)
                Console.WriteLine(JsonSerializer.Serialize(new { project = workspace.ProjectName, integration = name, pid = process.Id, url = profile.Url }, JsonOptions));
            else
                Console.WriteLine($"Integration Host đang khởi động nền. PID={process.Id}");
            return 0;
        }

        string sessionId = DateTimeOffset.Now.ToString("yyyy-MM-dd_HHmmss_fff");
        string directory = IntegrationDirectory(artifactsRoot, workspace.ProjectName, name);
        string artifactRoot = Path.Combine(directory, sessionId);
        Directory.CreateDirectory(directory);
        string token = Convert.ToHexString(Guid.NewGuid().ToByteArray());
        string currentPath = Path.Combine(directory, "current.json");
        IntegrationSession session = new(
            sessionId,
            workspace.ProjectName,
            name,
            profile.Transport,
            profile.Url,
            profilePath,
            Environment.ProcessId,
            DateTimeOffset.Now,
            "running",
            token);
        await File.WriteAllTextAsync(
            currentPath,
            JsonSerializer.Serialize(new { sessionId, instanceToken = token, processId = Environment.ProcessId, artifactRoot }, JsonOptions));
        IntegrationArtifactWriter writer = new(artifactRoot);
        if (options.ChildProcess)
        {
            Console.SetOut(TextWriter.Null);
            Console.SetError(TextWriter.Null);
        }
        else
        {
            Console.WriteLine($"Integration Host '{workspace.ProjectName}/{name}' chạy tại {profile.Url}");
            Console.WriteLine($"Artifact: {artifactRoot}");
        }
        try
        {
            await new HttpIntegrationHost(profile, session, writer).RunAsync();
            return 0;
        }
        finally
        {
            try { File.Delete(currentPath); } catch { }
        }
    }

    private static bool TryGetIntegrationName(CliOptions options, out string name)
    {
        name = options.IntegrationName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Contains("..", StringComparison.Ordinal))
        {
            WriteError(options.JsonOutput, 2, "Thiếu hoặc sai tên integration profile.");
            return false;
        }
        return true;
    }

    private static bool TryLoadProfile(
        ResolvedProjectWorkspace workspace,
        string integrationName,
        out string profilePath,
        out IntegrationProfile? profile,
        out string? error)
    {
        string integrationsRoot = Path.Combine(workspace.ProjectDirectory, "integrations");
        profilePath = Path.GetFullPath(Path.Combine(integrationsRoot, integrationName, "integration.json"));
        profile = null;
        error = null;

        if (!WorkspaceProjectResolver.IsPathWithinDirectory(profilePath, integrationsRoot))
        {
            error = "Đường dẫn integration profile nằm ngoài phạm vi workspace.";
            return false;
        }
        if (!File.Exists(profilePath))
        {
            error = $"Không tìm thấy integration profile tại '{profilePath}'.";
            return false;
        }

        profile = JsonSerializer.Deserialize<IntegrationProfile>(File.ReadAllText(profilePath), JsonOptions);
        if (profile is null)
        {
            error = "Không đọc được integration profile.";
            return false;
        }
        return true;
    }

    private static string IntegrationDirectory(string artifactsRoot, string project, string integration)
        => Path.Combine(artifactsRoot, "integration-runs", SafeSegment(project), SafeSegment(integration));

    private static string SafeSegment(string value)
        => string.Concat(value.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    private static string? ReadCurrentField(string directory, string property)
    {
        string path = Path.Combine(directory, "current.json");
        if (!File.Exists(path)) return null;
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.TryGetProperty(property, out JsonElement element) ? element.GetString() : null;
    }

    private static int UnknownAction(CliOptions options)
    {
        WriteError(options.JsonOutput, 2, $"Thao tác stub không hỗ trợ: '{options.SubAction}'.");
        return 2;
    }

    private static void WriteError(bool jsonOutput, int exitCode, string message)
    {
        if (jsonOutput)
            Console.WriteLine(RunnerJsonSummaryWriter.SerializeError(exitCode, message));
        else
            Console.Error.WriteLine(message);
    }

    private sealed record HostHealth(
        string Status,
        string Transport,
        string Project,
        string Integration,
        int Routes,
        string SessionId,
        string ResultRoot,
        string InstanceToken);
}
