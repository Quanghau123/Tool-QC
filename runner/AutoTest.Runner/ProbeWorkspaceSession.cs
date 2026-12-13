using System.Net.Http.Headers;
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

            string baseUrl = env.Require(project.BaseUrlVariable);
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

    public bool TryResolveTemplate(string input, out string resolved)
    {
        try
        {
            resolved = Templates.Resolve(input, new Dictionary<string, string>(), Environment);
            return true;
        }
        catch (InvalidOperationException)
        {
            resolved = input;
            return false;
        }
    }

    public string? ResolveActorToken(StepSpec step, string? fallbackToken)
    {
        if (!string.IsNullOrWhiteSpace(step.AuthToken) && TryResolveTemplate(step.AuthToken, out string explicitToken))
            return explicitToken;
        return fallbackToken;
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
