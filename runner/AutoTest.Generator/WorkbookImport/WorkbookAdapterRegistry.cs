using AutoTest.Workbooks;

namespace AutoTest.Generator.WorkbookImport;

/// <summary>
/// Resolves project-specific workbook adapters by project name.
/// Logic: Defaults to an empty registry; callers may inject external adapters via constructor.
/// Warning: Keep business-project adapters out of the shared registry.
/// </summary>
public sealed class WorkbookAdapterRegistry
{
    private readonly IReadOnlyList<IWorkbookProjectAdapter> adapters;

    public WorkbookAdapterRegistry(IEnumerable<IWorkbookProjectAdapter>? adapters = null)
        => this.adapters = adapters?.ToArray() ?? [];

    public IWorkbookProjectAdapter Resolve(string project) => adapters.FirstOrDefault(adapter => adapter.Project.Equals(project, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"No workbook adapter is configured for project '{project}'.");
}
