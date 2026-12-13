using System.Diagnostics;
using AutoTest.Core;

namespace AutoTest.Runner;

/// <summary>
/// Locates and launches the AutoTest.Web UI bound to the active project workspace or projects root.
/// Logic: Searches sibling binary -> TOOLQC_HOME -> tool repository build output before failing with exit code 2.
/// Warning: Does not bundle ASP.NET Core inside the standalone CLI binary; requires AutoTest.Web to be present.
/// </summary>
public static class UiCommandLauncher
{
    public static async Task<int> LaunchAsync(CliOptions options)
    {
        string? webDll = FindWebHostAssembly();
        if (webDll is null)
        {
            Console.Error.WriteLine(
                "Không tìm thấy AutoTest.Web để khởi chạy giao diện UI. Hãy build solution hoặc đặt biến môi trường TOOLQC_HOME trỏ tới thư mục Tool-QC.");
            return 2;
        }

        string url = $"http://127.0.0.1:{options.Port}";
        ProcessStartInfo startInfo = new("dotnet")
        {
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(webDll);
        startInfo.ArgumentList.Add("--url");
        startInfo.ArgumentList.Add(url);

        if (!string.IsNullOrWhiteSpace(options.ProjectDirectory))
        {
            startInfo.ArgumentList.Add("--workspace");
            startInfo.ArgumentList.Add(Path.GetFullPath(options.ProjectDirectory));
        }
        else if (!string.IsNullOrWhiteSpace(options.ProjectsRoot))
        {
            startInfo.ArgumentList.Add("--projects-root");
            startInfo.ArgumentList.Add(Path.GetFullPath(options.ProjectsRoot));
        }
        else if (WorkspaceProjectResolver.TryFindProjectLocalWorkspace(Directory.GetCurrentDirectory()) is { } localWorkspace)
        {
            startInfo.ArgumentList.Add("--workspace");
            startInfo.ArgumentList.Add(localWorkspace);
        }
        else if (UserToolQcConfig.TryResolveMappedWorkspace(Directory.GetCurrentDirectory()) is { } mappedWorkspace)
        {
            startInfo.ArgumentList.Add("--workspace");
            startInfo.ArgumentList.Add(mappedWorkspace);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Không thể khởi chạy tiến trình AutoTest.Web.");

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort termination on Ctrl+C.
            }
        };

        if (!options.NoBrowser)
            _ = OpenBrowserDelayedAsync(url);

        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    public static string? FindWebHostAssembly()
    {
        string siblingDll = Path.Combine(AppContext.BaseDirectory, "AutoTest.Web.dll");
        if (File.Exists(siblingDll)) return siblingDll;

        List<string> roots = [];
        if (Environment.GetEnvironmentVariable("TOOLQC_HOME") is { Length: > 0 } home)
            roots.Add(Path.GetFullPath(home));
        if (UserToolQcConfig.Load().ToolQcHome is { Length: > 0 } configuredHome)
            roots.Add(Path.GetFullPath(configuredHome));
        if (WorkspaceProjectResolver.FindToolRepositoryRoot(AppContext.BaseDirectory) is { } repoRoot)
            roots.Add(repoRoot);
        if (WorkspaceProjectResolver.FindToolRepositoryRoot(Directory.GetCurrentDirectory()) is { } cwdRepoRoot)
            roots.Add(cwdRepoRoot);

        foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string releaseDll = Path.Combine(root, "runner", "AutoTest.Web", "bin", "Release", "net8.0", "AutoTest.Web.dll");
            if (File.Exists(releaseDll)) return releaseDll;
            string debugDll = Path.Combine(root, "runner", "AutoTest.Web", "bin", "Debug", "net8.0", "AutoTest.Web.dll");
            if (File.Exists(debugDll)) return debugDll;
        }

        return null;
    }

    private static async Task OpenBrowserDelayedAsync(string url)
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Browser launch is optional on headless environments.
        }
    }
}
