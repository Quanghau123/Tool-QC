using AutoTest.Abstractions;
using AutoTest.Core;

namespace AutoTest.Web;

/// <summary>
/// Centralizes workspace mode, project directory guards, and artifact/binary paths for AutoTest.Web.
/// Logic: Separates InstallRoot (runner/generator binaries) from ArtifactsRoot (project-local or multi-project output).
/// Warning: Never allow project names or report paths to escape the active workspace boundary.
/// </summary>
public sealed class WebWorkspaceContext
{
    public WorkspaceMode Mode { get; }
    public string InstallRoot { get; }
    public string ArtifactsRoot { get; }
    public string? SharedEnvironmentRoot { get; }
    public string? SingleProjectDirectory { get; }
    public string? SingleProjectName { get; }
    public string? ProjectsRoot { get; }

    private WebWorkspaceContext(
        WorkspaceMode mode,
        string installRoot,
        string artifactsRoot,
        string? sharedEnvironmentRoot,
        string? singleProjectDirectory,
        string? singleProjectName,
        string? projectsRoot)
    {
        Mode = mode;
        InstallRoot = installRoot;
        ArtifactsRoot = artifactsRoot;
        SharedEnvironmentRoot = sharedEnvironmentRoot;
        SingleProjectDirectory = singleProjectDirectory;
        SingleProjectName = singleProjectName;
        ProjectsRoot = projectsRoot;
    }

    public static string ResolveWebContentRoot()
    {
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")))
            return AppContext.BaseDirectory;

        if (WorkspaceProjectResolver.FindToolRepositoryRoot(AppContext.BaseDirectory) is { } repoRoot)
        {
            string projectDir = Path.Combine(repoRoot, "runner", "AutoTest.Web");
            if (Directory.Exists(Path.Combine(projectDir, "wwwroot")))
                return projectDir;
        }

        return Directory.GetCurrentDirectory();
    }

    public static WebWorkspaceContext Create(string[] args, string contentRootPath, string currentDirectory)
    {
        string installRoot = WorkspaceProjectResolver.FindToolRepositoryRoot(contentRootPath)
            ?? WorkspaceProjectResolver.FindToolRepositoryRoot(AppContext.BaseDirectory)
            ?? Path.GetFullPath(Path.Combine(contentRootPath, "..", ".."));

        string? explicitWorkspace = ReadArg(args, "--workspace") ?? ReadArg(args, "--project-dir");
        string? explicitProjectsRoot = ReadArg(args, "--projects-root");

        if (!string.IsNullOrWhiteSpace(explicitWorkspace))
            return CreateSingleProject(installRoot, explicitWorkspace);

        if (!string.IsNullOrWhiteSpace(explicitProjectsRoot))
            return CreateMultiProject(installRoot, explicitProjectsRoot);

        if (WorkspaceProjectResolver.TryFindProjectLocalWorkspace(currentDirectory) is { } localWorkspace)
            return CreateSingleProject(installRoot, localWorkspace);

        if (UserToolQcConfig.TryResolveMappedWorkspace(currentDirectory) is { } mappedWorkspace)
            return CreateSingleProject(installRoot, mappedWorkspace);

        return CreateMultiProject(installRoot, Path.Combine(installRoot, "projects"), sharedEnvironmentOverride: installRoot);
    }

    public IReadOnlyList<string> ListProjectNames()
    {
        if (Mode == WorkspaceMode.ProjectLocal)
            return SingleProjectName is null ? [] : [SingleProjectName];

        if (string.IsNullOrWhiteSpace(ProjectsRoot) || !Directory.Exists(ProjectsRoot))
            return [];

        return Directory.EnumerateDirectories(ProjectsRoot)
            .Where(path => File.Exists(Path.Combine(path, "project.json")))
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray()!;
    }

    public string SafeProjectDirectory(string project)
    {
        if (string.IsNullOrWhiteSpace(project)
            || project.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || project.Contains(Path.DirectorySeparatorChar)
            || project.Contains(Path.AltDirectorySeparatorChar)
            || project is "." or "..")
            throw new InvalidDataException("Tên project không hợp lệ.");

        if (Mode == WorkspaceMode.ProjectLocal)
        {
            if (SingleProjectDirectory is null
                || SingleProjectName is null
                || !string.Equals(project, SingleProjectName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Không tìm thấy project trong workspace hiện tại.");
            return SingleProjectDirectory;
        }

        if (string.IsNullOrWhiteSpace(ProjectsRoot))
            throw new InvalidDataException("Không tìm thấy thư mục dự án.");

        try
        {
            return WorkspaceProjectResolver.SafeResolveProjectInRoot(ProjectsRoot, project);
        }
        catch (DirectoryNotFoundException)
        {
            throw new InvalidDataException("Không tìm thấy project.");
        }
    }

    public bool IsAllowedReportPath(string? reportPath)
    {
        if (string.IsNullOrWhiteSpace(reportPath)) return false;
        string fullReport = Path.GetFullPath(reportPath);
        if (WorkspaceProjectResolver.IsPathWithinDirectory(fullReport, ArtifactsRoot))
            return true;

        string? legacyResultsParent = Mode == WorkspaceMode.ProjectLocal
            ? SingleProjectDirectory
            : SharedEnvironmentRoot;
        if (string.IsNullOrWhiteSpace(legacyResultsParent)) return false;

        string legacyResultsRoot = Path.Combine(legacyResultsParent, "test-results");
        return WorkspaceProjectResolver.IsPathWithinDirectory(fullReport, legacyResultsRoot);
    }

    public string? ResolveRunnerDll() => ResolveSiblingOrRepoBinary("AutoTest.Runner");
    public string? ResolveGeneratorDll() => ResolveSiblingOrRepoBinary("AutoTest.Generator");

    private string? ResolveSiblingOrRepoBinary(string runnerProjectName)
    {
        string sibling = Path.Combine(AppContext.BaseDirectory, $"{runnerProjectName}.dll");
        if (File.Exists(sibling)) return sibling;

        string release = Path.Combine(InstallRoot, "runner", runnerProjectName, "bin", "Release", "net8.0", $"{runnerProjectName}.dll");
        if (File.Exists(release)) return release;

        string debug = Path.Combine(InstallRoot, "runner", runnerProjectName, "bin", "Debug", "net8.0", $"{runnerProjectName}.dll");
        return File.Exists(debug) ? debug : null;
    }

    private static WebWorkspaceContext CreateSingleProject(string installRoot, string workspaceDirectory)
    {
        string fullDir = Path.GetFullPath(workspaceDirectory);
        string projectFile = Path.Combine(fullDir, "project.json");
        if (!File.Exists(projectFile))
            throw new DirectoryNotFoundException($"Không tìm thấy project.json tại '{fullDir}'.");

        ProjectSpec spec = SpecLoader.Project(projectFile);
        return new(
            WorkspaceMode.ProjectLocal,
            installRoot,
            Path.Combine(fullDir, ".artifacts"),
            null,
            fullDir,
            spec.Name,
            null);
    }

    private static WebWorkspaceContext CreateMultiProject(string installRoot, string projectsRoot, string? sharedEnvironmentOverride = null)
    {
        string fullProjectsRoot = Path.GetFullPath(projectsRoot);
        string parentRoot = Directory.GetParent(fullProjectsRoot)?.FullName ?? fullProjectsRoot;
        string? sharedEnv = sharedEnvironmentOverride;
        if (sharedEnv is null && (File.Exists(Path.Combine(parentRoot, ".env")) || File.Exists(Path.Combine(parentRoot, ".env.example"))))
            sharedEnv = parentRoot;

        return new(
            WorkspaceMode.MultiProject,
            installRoot,
            Path.Combine(parentRoot, ".artifacts"),
            sharedEnv,
            null,
            null,
            fullProjectsRoot);
    }

    private static string? ReadArg(string[] args, string flag)
    {
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index].Equals(flag, StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
                return args[index + 1];
            if (args[index].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
                return args[index][(flag.Length + 1)..];
        }
        return null;
    }
}
