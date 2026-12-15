using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AutoTest.Abstractions;
using AutoTest.Core;

namespace AutoTest.Runner;

/// <summary>
/// Shared workspace, safety-guard, template, and HTTP client setup for security/fuzz probe commands.
/// Logic: Resolves workspace, enforces non-production safety, and safely handles unresolved runtime variables.
/// Warning: Never allows production hosts unless ALLOW_PRODUCTION=true is explicitly set.
/// </summary>
internal sealed record ProbeWorkspaceSession(
    ResolvedProjectWorkspace Workspace,
    EnvironmentStore Environment,
    ProjectSpec Project,
    IReadOnlyList<CaseSpec> Cases,
    string BaseUrl)
{
    public static bool TryLoad(CliOptions options, out ProbeWorkspaceSession? session, out int errorCode, out string? errorMessage)
        => TryLoadInternal(options, requireBaseUrl: true, out session, out errorCode, out errorMessage);

    public static bool TryLoadForSeed(CliOptions options, out ProbeWorkspaceSession? session, out int errorCode, out string? errorMessage)
        => TryLoadInternal(options, requireBaseUrl: false, out session, out errorCode, out errorMessage);

    private static bool TryLoadInternal(CliOptions options, bool requireBaseUrl, out ProbeWorkspaceSession? session, out int errorCode, out string? errorMessage)
    {
        session = null;
        errorCode = 2;
        errorMessage = null;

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
            errorMessage = exception.Message;
            return false;
        }

        List<string> envFiles = [];
        if (!string.IsNullOrWhiteSpace(workspace.SharedEnvironmentDirectory))
            envFiles.Add(Path.Combine(workspace.SharedEnvironmentDirectory, ".env"));
        envFiles.Add(Path.Combine(workspace.ProjectDirectory, ".env"));
        EnvironmentStore env = EnvironmentStore.Load(envFiles, UserToolQcConfig.ToEnvironmentDefaults(UserToolQcConfig.Load()));

        try
        {
            ProjectSpec project = SpecLoader.Project(Path.Combine(workspace.ProjectDirectory, "project.json"));
            if (!string.IsNullOrWhiteSpace(options.UrlOverride))
                env.SetOverride(project.BaseUrlVariable, options.UrlOverride);

            string baseUrl = requireBaseUrl
                ? env.Require(project.BaseUrlVariable)
                : (env.Get(project.BaseUrlVariable) ?? "http://localhost:5000");
            GuardNotProduction(project, env, baseUrl);

            string testcaseDir = Path.Combine(workspace.ProjectDirectory, "testcases");
            string[] tags = (options.Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string[] caseIds = (options.CaseIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            List<CaseSpec> cases = Directory.Exists(testcaseDir)
                ? SpecLoader.Cases(testcaseDir, project.Name)
                    .Where(test => caseIds.Length == 0 || caseIds.Contains(test.Id, StringComparer.OrdinalIgnoreCase))
                    .Where(test => tags.Length == 0 || test.Tags?.Intersect(tags, StringComparer.OrdinalIgnoreCase).Any() == true)
                    .ToList()
                : [];

            session = new(workspace, env, project, cases, baseUrl);
            errorCode = 0;
            return true;
        }
        catch (Exception exception)
        {
            errorMessage = SecretRedactor.Redact(exception.Message, env);
            return false;
        }
    }

    public HttpClient CreateHttpClient()
    {
        HttpClient client = new()
        {
            BaseAddress = new Uri(BaseUrl),
            Timeout = TimeSpan.FromSeconds(Environment.Int("API_TIMEOUT_SECONDS", 15)),
        };
        foreach ((string key, string value) in Project.DefaultHeaders ?? [])
            client.DefaultRequestHeaders.TryAddWithoutValidation(key, value);
        return client;
    }

    public bool TryResolveTemplate(string input, out string resolved, IReadOnlyDictionary<string, string>? runtimeVariables = null)
    {
        try
        {
            resolved = Templates.Resolve(input, runtimeVariables ?? new Dictionary<string, string>(), Environment);
            return true;
        }
        catch (InvalidOperationException)
        {
            resolved = input;
            return false;
        }
    }

    public string? ResolveActorToken(StepSpec step, string? fallbackToken, IReadOnlyDictionary<string, string>? runtimeVariables = null)
    {
        if (!string.IsNullOrWhiteSpace(step.AuthToken) && TryResolveTemplate(step.AuthToken, out string explicitToken, runtimeVariables))
            return explicitToken;
        if (runtimeVariables is not null && runtimeVariables.TryGetValue("authToken", out string? chainedToken) && !string.IsNullOrWhiteSpace(chainedToken))
            return chainedToken;
        return fallbackToken;
    }

    public async Task<string?> ResolvePrimaryTokenAsync(HttpClient client)
    {
        string? staticToken = Environment.Get("AUTH_TOKEN");
        if (!string.IsNullOrWhiteSpace(staticToken))
            return staticToken;

        AuthSpec? auth = Project.Authentication;
        if (auth is null)
            return null;

        string strategy = Environment.Get("AUTH_TYPE") ?? auth.Strategy;
        if (!strategy.Equals("login", StringComparison.OrdinalIgnoreCase))
            return null;

        string? loginPath = Environment.Get("AUTH_LOGIN_PATH") ?? auth.LoginPath;
        if (string.IsNullOrWhiteSpace(loginPath) || !TryResolveTemplate(loginPath, out string resolvedLoginPath))
            return null;

        string method = Environment.Get("AUTH_LOGIN_METHOD") ?? auth.Method ?? "POST";
        string rawLoginBody = auth.Body?.GetRawText() ?? "{}";
        if (!TryResolveTemplate(rawLoginBody, out string resolvedBody))
            return null;

        using HttpRequestMessage loginRequest = new(new HttpMethod(method), BuildRequestTarget(resolvedLoginPath))
        {
            Content = new StringContent(resolvedBody, Encoding.UTF8, "application/json"),
        };

        try
        {
            using HttpResponseMessage response = await client.SendAsync(loginRequest);
            if (!response.IsSuccessStatusCode)
                return null;

            string responseBody = await response.Content.ReadAsStringAsync();
            using JsonDocument document = JsonDocument.Parse(responseBody);
            string tokenPath = Environment.Get("AUTH_TOKEN_PATH") ?? auth.TokenPath ?? "$.accessToken";
            foreach (string candidate in new[] { tokenPath, "$.data.accessToken", "$.accessToken", "$.data.token", "$.token" }
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var selected = JsonPath.Select(document.RootElement, candidate);
                if (selected.Found && !string.IsNullOrWhiteSpace(JsonPath.Text(selected.Value)))
                    return JsonPath.Text(selected.Value);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }

        return null;
    }

    public void ApplyAuthorizationHeader(HttpRequestMessage request, string? token)
    {
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue(Project.Authentication?.Prefix ?? "Bearer", token);
    }

    public static string BuildRequestTarget(string path)
        => Uri.TryCreate(path, UriKind.Absolute, out Uri? absoluteUri) ? absoluteUri.ToString() : path;

    public static void WriteError(bool jsonOutput, int exitCode, string message)
    {
        if (jsonOutput)
            Console.WriteLine(RunnerJsonSummaryWriter.SerializeError(exitCode, message));
        else
            Console.Error.WriteLine(message);
    }

    private static void GuardNotProduction(ProjectSpec project, EnvironmentStore env, string url)
    {
        Uri uri = new(url);
        bool isProduction = (project.Safety?.ProductionHosts ?? []).Any(host => uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
            || string.Equals(env.Get("TEST_ENV"), "production", StringComparison.OrdinalIgnoreCase);
        if (isProduction && !env.Bool("ALLOW_PRODUCTION"))
            throw new InvalidOperationException("Môi trường production đang bị chặn để bảo vệ dữ liệu.");
    }
}
