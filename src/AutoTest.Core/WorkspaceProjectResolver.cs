namespace AutoTest.Core;

public enum WorkspaceMode
{
    ProjectLocal,
    MultiProject,
}

public sealed record WorkspaceResolutionRequest(
    string? ProjectDirectory = null,
    string? ProjectsRoot = null,
    string? ProjectName = null,
    string? CurrentDirectory = null,
    string? InstallRoot = null,
    string? ToolQcHome = null);

public sealed record ResolvedProjectWorkspace(
    WorkspaceMode Mode,
    string ProjectDirectory,
    string ProjectName,
    string ArtifactsDirectory,
    string? SharedEnvironmentDirectory,
    string? ProjectsRoot);

/// <summary>
/// Resolves Tool-QC project workspaces and enforces directory traversal boundaries.
/// Logic: Priority is explicit --project-dir -> auto-walk ./toolqc (bounded by .git) -> --projects-root/TOOLQC_HOME/repo fallback.
/// Warning: Never walk past a .git boundary or allow relative paths to escape their allowed root.
/// </summary>
public static class WorkspaceProjectResolver
{
    public const string DefaultWorkspaceFolderName = "toolqc";

    public static ResolvedProjectWorkspace Resolve(WorkspaceResolutionRequest request)
    {
        string currentDir = Path.GetFullPath(string.IsNullOrWhiteSpace(request.CurrentDirectory)
            ? Directory.GetCurrentDirectory()
            : request.CurrentDirectory);

        if (!string.IsNullOrWhiteSpace(request.ProjectDirectory))
            return ResolveExplicitProjectDirectory(request.ProjectDirectory);

        if (!string.IsNullOrWhiteSpace(request.ProjectsRoot))
            return ResolveFromProjectsRoot(request.ProjectsRoot, request.ProjectName);

        if (TryFindProjectLocalWorkspace(currentDir) is { } localProjectDir)
        {
            ProjectSpec localSpec = SpecLoader.Project(Path.Combine(localProjectDir, "project.json"));
            bool matchesRequested = string.IsNullOrWhiteSpace(request.ProjectName)
                || localSpec.Name.Equals(request.ProjectName, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(localProjectDir).Equals(request.ProjectName, StringComparison.OrdinalIgnoreCase);
            if (matchesRequested)
                return BuildProjectLocalResult(localProjectDir, localSpec.Name);
        }

        if (UserToolQcConfig.TryResolveMappedWorkspace(currentDir) is { } mappedProjectDir)
        {
            ProjectSpec mappedSpec = SpecLoader.Project(Path.Combine(mappedProjectDir, "project.json"));
            bool matchesRequested = string.IsNullOrWhiteSpace(request.ProjectName)
                || mappedSpec.Name.Equals(request.ProjectName, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(mappedProjectDir).Equals(request.ProjectName, StringComparison.OrdinalIgnoreCase);
            if (matchesRequested)
                return BuildProjectLocalResult(mappedProjectDir, mappedSpec.Name);
        }

        string? toolQcHome = !string.IsNullOrWhiteSpace(request.ToolQcHome)
            ? request.ToolQcHome
            : Environment.GetEnvironmentVariable("TOOLQC_HOME") ?? UserToolQcConfig.Load().ToolQcHome;
        if (!string.IsNullOrWhiteSpace(toolQcHome))
        {
            string homeProjects = Path.Combine(Path.GetFullPath(toolQcHome), "projects");
            if (Directory.Exists(homeProjects))
                return ResolveFromProjectsRoot(homeProjects, request.ProjectName);
        }

        string? installRoot = string.IsNullOrWhiteSpace(request.InstallRoot)
            ? FindToolRepositoryRoot(AppContext.BaseDirectory)
            : Path.GetFullPath(request.InstallRoot);
        if (!string.IsNullOrWhiteSpace(installRoot))
        {
            string repoProjects = Path.Combine(installRoot, "projects");
            if (Directory.Exists(repoProjects))
                return ResolveFromProjectsRoot(repoProjects, request.ProjectName);
        }

        throw new DirectoryNotFoundException(
            "Không tìm thấy workspace Tool-QC (./toolqc/project.json). Hãy chạy 'toolqc init' trong thư mục dự án hoặc truyền '--project-dir <path>'.");
    }

    public static string? TryFindProjectLocalWorkspace(string startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory) || !Directory.Exists(startDirectory))
            return null;

        DirectoryInfo? cursor = new(Path.GetFullPath(startDirectory));
        while (cursor is not null)
        {
            string directProjectFile = Path.Combine(cursor.FullName, "project.json");
            if (cursor.Name.Equals(DefaultWorkspaceFolderName, StringComparison.OrdinalIgnoreCase) && File.Exists(directProjectFile))
                return cursor.FullName;

            string nestedWorkspace = Path.Combine(cursor.FullName, DefaultWorkspaceFolderName);
            if (File.Exists(Path.Combine(nestedWorkspace, "project.json")))
                return nestedWorkspace;

            // INVARIANT: Never walk above a Git repository root to prevent picking up an unrelated parent workspace.
            if (HasGitBoundary(cursor.FullName))
                return null;

            cursor = cursor.Parent;
        }

        return null;
    }

    public static string? FindToolRepositoryRoot(string startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory)) return null;
        DirectoryInfo? cursor = new(Path.GetFullPath(startDirectory));
        while (cursor is not null)
        {
            if (File.Exists(Path.Combine(cursor.FullName, "ApiAutoTest.sln"))
                && Directory.Exists(Path.Combine(cursor.FullName, "projects")))
                return cursor.FullName;
            cursor = cursor.Parent;
        }

        return null;
    }

    public static string SafeResolveProjectInRoot(string projectsRoot, string projectName)
    {
        if (string.IsNullOrWhiteSpace(projectName)
            || projectName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || projectName.Contains(Path.DirectorySeparatorChar)
            || projectName.Contains(Path.AltDirectorySeparatorChar)
            || projectName is "." or "..")
            throw new InvalidDataException("Tên dự án không hợp lệ.");

        string normalizedRoot = Path.GetFullPath(projectsRoot);
        string candidateDir = Path.GetFullPath(Path.Combine(normalizedRoot, projectName));
        if (!IsPathWithinDirectory(candidateDir, normalizedRoot))
            throw new InvalidDataException("Đường dẫn dự án nằm ngoài phạm vi cho phép.");

        if (!File.Exists(Path.Combine(candidateDir, "project.json")))
            throw new DirectoryNotFoundException($"Không tìm thấy project.json cho dự án '{projectName}'.");

        return candidateDir;
    }

    public static bool IsPathWithinDirectory(string candidatePath, string allowedRoot)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(allowedRoot))
            return false;

        string fullCandidate = Path.GetFullPath(candidatePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullRoot = Path.GetFullPath(allowedRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(fullCandidate, fullRoot, comparison))
            return true;

        return fullCandidate.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison);
    }

    private static ResolvedProjectWorkspace ResolveExplicitProjectDirectory(string projectDirectory)
    {
        string fullDir = Path.GetFullPath(projectDirectory);
        string projectFile = Path.Combine(fullDir, "project.json");
        if (!File.Exists(projectFile))
            throw new DirectoryNotFoundException($"Không tìm thấy project.json tại '{fullDir}'.");

        ProjectSpec spec = SpecLoader.Project(projectFile);
        return BuildProjectLocalResult(fullDir, spec.Name);
    }

    private static ResolvedProjectWorkspace BuildProjectLocalResult(string projectDir, string projectName)
        => new(
            WorkspaceMode.ProjectLocal,
            projectDir,
            projectName,
            Path.Combine(projectDir, ".artifacts"),
            null,
            null);

    private static ResolvedProjectWorkspace ResolveFromProjectsRoot(string projectsRoot, string? requestedProject)
    {
        string normalizedProjectsRoot = Path.GetFullPath(projectsRoot);
        if (!Directory.Exists(normalizedProjectsRoot))
            throw new DirectoryNotFoundException($"Không tìm thấy thư mục dự án '{normalizedProjectsRoot}'.");

        string parentRoot = Directory.GetParent(normalizedProjectsRoot)?.FullName ?? normalizedProjectsRoot;
        string? sharedEnvDir = File.Exists(Path.Combine(parentRoot, ".env")) || File.Exists(Path.Combine(parentRoot, ".env.example"))
            ? parentRoot
            : null;
        string? projectName = requestedProject;
        if (string.IsNullOrWhiteSpace(projectName) && sharedEnvDir is not null)
            projectName = EnvironmentStore.Load(Path.Combine(sharedEnvDir, ".env")).Get("ACTIVE_PROJECT");
        if (string.IsNullOrWhiteSpace(projectName))
            projectName = Environment.GetEnvironmentVariable("ACTIVE_PROJECT");

        if (string.IsNullOrWhiteSpace(projectName))
        {
            string[] candidates = Directory.EnumerateDirectories(normalizedProjectsRoot)
                .Where(dir => File.Exists(Path.Combine(dir, "project.json")))
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()!;
            projectName = candidates.Length == 1
                ? candidates[0]
                : throw new InvalidDataException("Thiếu tên dự án (--project) cho thư mục nhiều dự án.");
        }

        string projectDir = SafeResolveProjectInRoot(normalizedProjectsRoot, projectName);
        ProjectSpec spec = SpecLoader.Project(Path.Combine(projectDir, "project.json"));
        return new(
            WorkspaceMode.MultiProject,
            projectDir,
            spec.Name,
            Path.Combine(parentRoot, ".artifacts"),
            sharedEnvDir,
            normalizedProjectsRoot);
    }

    private static bool HasGitBoundary(string directory)
        => Directory.Exists(Path.Combine(directory, ".git")) || File.Exists(Path.Combine(directory, ".git"));
}
