using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.MessageScanner;

namespace AutoTest.Runner;

/// <summary>
/// Scans backend source repositories read-only for localization keys and exports Excel audit workbooks.
/// Logic: Resolves optional ErrorCatalogue from --catalogue or active ./toolqc workspace, then runs SourceMessageScanner.
/// Warning: Never mutates backend source code or reads .env secrets.
/// </summary>
public static class ScanMessagesCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static int Execute(CliOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.SourcePath))
        {
            WriteError(options.JsonOutput, 2, "Thiếu --source <đường-dẫn-source>.");
            return 2;
        }

        string sourcePath = Path.GetFullPath(options.SourcePath);
        if (!Directory.Exists(sourcePath))
        {
            WriteError(options.JsonOutput, 2, $"Thư mục source không tồn tại: '{sourcePath}'.");
            return 2;
        }

        try
        {
            (ErrorCatalogueSpec? catalogue, string defaultArtifactsBase) = ResolveCatalogueAndArtifacts(options);
            string output = string.IsNullOrWhiteSpace(options.OutputPath)
                ? Path.Combine(
                    defaultArtifactsBase,
                    "message-scans",
                    $"{Path.GetFileName(sourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}-messages-{DateTime.Now:yyyyMMdd-HHmmss}.xlsx")
                : Path.GetFullPath(options.OutputPath);

            MessageScanResult result = new SourceMessageScanner().Scan(sourcePath, catalogue);
            string report = new MessageWorkbookWriter().Write(output, result);
            int moduleCount = result.Messages.Select(item => item.Module).Distinct(StringComparer.OrdinalIgnoreCase).Count();

            if (options.JsonOutput)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    sourceDirectory = result.SourceDirectory,
                    scannedFileCount = result.ScannedFileCount,
                    messageCount = result.Messages.Count,
                    moduleCount,
                    skippedFileCount = result.SkippedFiles.Count,
                    auditFindingCount = result.AuditFindings.Count,
                    reportPath = report,
                    auditFindings = result.AuditFindings.Select(finding => new
                    {
                        kind = finding.Kind,
                        location = finding.Location,
                        line = finding.Line,
                        detail = finding.Detail,
                    }).ToArray(),
                }, JsonOptions));
                return 0;
            }

            Console.WriteLine($"Source: {result.SourceDirectory}");
            Console.WriteLine($"Đã quét: {result.ScannedFileCount} file");
            Console.WriteLine($"Messages duy nhất: {result.Messages.Count}");
            Console.WriteLine($"Modules: {moduleCount}");
            Console.WriteLine($"File bỏ qua: {result.SkippedFiles.Count}");
            Console.WriteLine($"Audit findings: {result.AuditFindings.Count}");
            Console.WriteLine($"Báo cáo Excel: {report}");
            return 0;
        }
        catch (Exception exception) when (exception is InvalidDataException or DirectoryNotFoundException or FileNotFoundException)
        {
            WriteError(options.JsonOutput, 2, $"Quét messages thất bại: {exception.Message}");
            return 2;
        }
    }

    private static (ErrorCatalogueSpec? Catalogue, string ArtifactsBase) ResolveCatalogueAndArtifacts(CliOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.CataloguePath))
        {
            string fullProjectJson = Path.GetFullPath(options.CataloguePath);
            string projectDir = Path.GetDirectoryName(fullProjectJson)!;
            ProjectSpec spec = SpecLoader.Project(fullProjectJson);
            ErrorCatalogueSpec? explicitCatalogue = spec.ErrorCatalogue is null
                ? null
                : SpecLoader.ErrorCatalogue(projectDir, spec);
            string artifacts = string.IsNullOrWhiteSpace(options.ArtifactsDirectory)
                ? Path.Combine(projectDir, ".artifacts")
                : Path.GetFullPath(options.ArtifactsDirectory);
            return (explicitCatalogue, artifacts);
        }

        string artifactsFallback = string.IsNullOrWhiteSpace(options.ArtifactsDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), ".artifacts")
            : Path.GetFullPath(options.ArtifactsDirectory);

        if (string.IsNullOrWhiteSpace(options.ProjectDirectory)
            && WorkspaceProjectResolver.TryFindProjectLocalWorkspace(Directory.GetCurrentDirectory()) is null)
            return (null, artifactsFallback);

        ResolvedProjectWorkspace workspace = WorkspaceProjectResolver.Resolve(new(
            ProjectDirectory: options.ProjectDirectory,
            ProjectsRoot: options.ProjectsRoot,
            ProjectName: options.ProjectName,
            CurrentDirectory: Directory.GetCurrentDirectory()));
        ProjectSpec projectSpec = SpecLoader.Project(Path.Combine(workspace.ProjectDirectory, "project.json"));
        ErrorCatalogueSpec? workspaceCatalogue = projectSpec.ErrorCatalogue is null
            ? null
            : SpecLoader.ErrorCatalogue(workspace.ProjectDirectory, projectSpec);
        string workspaceArtifacts = string.IsNullOrWhiteSpace(options.ArtifactsDirectory)
            ? workspace.ArtifactsDirectory
            : Path.GetFullPath(options.ArtifactsDirectory);
        return (workspaceCatalogue, workspaceArtifacts);
    }

    private static void WriteError(bool jsonOutput, int exitCode, string message)
    {
        if (jsonOutput)
            Console.WriteLine(RunnerJsonSummaryWriter.SerializeError(exitCode, message));
        else
            Console.Error.WriteLine(message);
    }
}
