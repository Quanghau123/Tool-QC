using AutoTest.Core;
using AutoTest.Web;

namespace AutoTest.FrameworkTests;

/// <summary>
/// Verifies dual-mode workspace resolution, project boundary guards, and report-path guards for AutoTest.Web.
/// Logic: Covers --workspace single-project, --projects-root multi-project, CWD auto-detect, and traversal rejection.
/// Warning: Uses isolated temp directories and cleans them up in finally.
/// </summary>
public static class WebWorkspaceTests
{
    public static void Run(string repositoryRoot)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"toolqc-web-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string? previousUserConfigDir = Environment.GetEnvironmentVariable("TOOLQC_USER_CONFIG_DIR");
        Environment.SetEnvironmentVariable("TOOLQC_USER_CONFIG_DIR", Path.Combine(tempRoot, "user-toolqc"));
        try
        {
            TestSingleProjectWorkspaceMode(tempRoot, repositoryRoot);
            TestMultiProjectRootMode(tempRoot, repositoryRoot);
            TestAutoDetectAndFallback(tempRoot, repositoryRoot);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TOOLQC_USER_CONFIG_DIR", previousUserConfigDir);
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    private static void TestSingleProjectWorkspaceMode(string tempRoot, string repositoryRoot)
    {
        string repo = Path.Combine(tempRoot, "single-repo");
        WorkspaceInitResult init = WorkspaceInitializer.Initialize(repo, "orders-api");
        string contentRoot = Path.Combine(repositoryRoot, "runner", "AutoTest.Web");

        WebWorkspaceContext ctx = WebWorkspaceContext.Create(["--workspace", init.WorkspaceDirectory], contentRoot, tempRoot);
        Equal(WorkspaceMode.ProjectLocal.ToString(), ctx.Mode.ToString(), "web --workspace sets ProjectLocal mode");
        Equal("1", ctx.ListProjectNames().Count.ToString(), "web single-project lists exactly 1 project");
        Equal("orders-api", ctx.ListProjectNames()[0], "web single-project reads project.json name");
        Equal(Path.Combine(init.WorkspaceDirectory, ".artifacts"), ctx.ArtifactsRoot, "web single-project places artifacts in workspace");
        Equal(init.WorkspaceDirectory, ctx.SafeProjectDirectory("orders-api"), "web single-project resolves active project");

        Throws<InvalidDataException>(() => ctx.SafeProjectDirectory("other-api"), "web single-project rejects unrelated project");
        Throws<InvalidDataException>(() => ctx.SafeProjectDirectory("../other"), "web single-project rejects traversal");
        Throws<InvalidDataException>(() => ctx.SafeProjectDirectory("a/b"), "web single-project rejects path separator");

        string validReport = Path.Combine(ctx.ArtifactsRoot, "test-runs", "orders-api", "_root", "report.html");
        string outsideReport = Path.Combine(init.WorkspaceDirectory, ".env");
        Equal("true", ctx.IsAllowedReportPath(validReport).ToString().ToLowerInvariant(), "web allows report inside ArtifactsRoot");
        Equal("false", ctx.IsAllowedReportPath(outsideReport).ToString().ToLowerInvariant(), "web rejects report outside ArtifactsRoot");
    }

    private static void TestMultiProjectRootMode(string tempRoot, string repositoryRoot)
    {
        string projectsRoot = Path.Combine(tempRoot, "multi", "projects");
        Directory.CreateDirectory(Path.Combine(projectsRoot, "zeta"));
        Directory.CreateDirectory(Path.Combine(projectsRoot, "alpha"));
        File.WriteAllText(Path.Combine(projectsRoot, "zeta", "project.json"), """{"name":"zeta","baseUrlVariable":"API_BASE_URL"}""");
        File.WriteAllText(Path.Combine(projectsRoot, "alpha", "project.json"), """{"name":"alpha","baseUrlVariable":"API_BASE_URL"}""");

        string contentRoot = Path.Combine(repositoryRoot, "runner", "AutoTest.Web");
        WebWorkspaceContext ctx = WebWorkspaceContext.Create(["--projects-root", projectsRoot], contentRoot, tempRoot);
        Equal(WorkspaceMode.MultiProject.ToString(), ctx.Mode.ToString(), "web --projects-root sets MultiProject mode");
        Equal("alpha,zeta", string.Join(',', ctx.ListProjectNames()), "web multi-project lists sorted A-Z");
        Equal(Path.Combine(projectsRoot, "alpha"), ctx.SafeProjectDirectory("alpha"), "web multi-project resolves child project");
        Throws<InvalidDataException>(() => ctx.SafeProjectDirectory("../outside"), "web multi-project rejects traversal");
    }

    private static void TestAutoDetectAndFallback(string tempRoot, string repositoryRoot)
    {
        string autoRepo = Path.Combine(tempRoot, "auto-repo");
        Directory.CreateDirectory(Path.Combine(autoRepo, ".git"));
        WorkspaceInitResult init = WorkspaceInitializer.Initialize(autoRepo, "auto-api");
        string contentRoot = Path.Combine(repositoryRoot, "runner", "AutoTest.Web");

        WebWorkspaceContext detected = WebWorkspaceContext.Create([], contentRoot, autoRepo);
        Equal(WorkspaceMode.ProjectLocal.ToString(), detected.Mode.ToString(), "web auto-detects ./toolqc from CWD");
        Equal(init.WorkspaceDirectory, detected.SingleProjectDirectory!, "web auto-detects exact ./toolqc path");

        string emptyRepo = Path.Combine(tempRoot, "empty-repo");
        Directory.CreateDirectory(Path.Combine(emptyRepo, ".git"));
        WebWorkspaceContext fallback = WebWorkspaceContext.Create([], contentRoot, emptyRepo);
        Equal(WorkspaceMode.MultiProject.ToString(), fallback.Mode.ToString(), "web falls back to InstallRoot/projects when CWD has no ./toolqc");
        Equal(Path.Combine(repositoryRoot, "projects"), fallback.ProjectsRoot!, "web fallback points at repository projects/");
    }

    private static void Equal(string expected, string actual, string name)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException($"{name}: expected '{expected}', actual '{actual}'");
    }

    private static void Throws<TException>(Action action, string name) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}.");
    }
}
