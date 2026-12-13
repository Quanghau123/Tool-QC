using AutoTest.Generator.WorkbookImport;
using AutoTest.Workbooks;

namespace AutoTest.FrameworkTests.WorkbookTests;

/// <summary>
/// Verifies shared workbook adapter registry and output file naming without business adapters.
/// Logic: Tests empty registry errors, injected adapter resolution, and deterministic slug collision suffixes.
/// Warning: Must stay independent of any business project or external .xlsx files.
/// </summary>
public static class WorkbookRegistryTests
{
    public static void Run()
    {
        TestEmptyRegistryThrows();
        TestInjectedAdapterResolvesCaseInsensitive();
        TestWorkbookOutputFileNamingAndCollisions();
    }

    private static void TestEmptyRegistryThrows()
    {
        WorkbookAdapterRegistry emptyRegistry = new();
        try
        {
            _ = emptyRegistry.Resolve("sample-service");
            throw new InvalidOperationException("empty workbook registry should throw for unknown project");
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("No workbook adapter is configured", StringComparison.Ordinal))
        {
            // Expected error contract.
        }
    }

    private static void TestInjectedAdapterResolvesCaseInsensitive()
    {
        StubWorkbookAdapter adapter = new("demo-service");
        WorkbookAdapterRegistry registry = new([adapter]);
        IWorkbookProjectAdapter resolved = registry.Resolve("DEMO-SERVICE");
        if (!ReferenceEquals(adapter, resolved))
            throw new InvalidOperationException("workbook registry should return injected adapter case-insensitively");
    }

    private static void TestWorkbookOutputFileNamingAndCollisions()
    {
        WorkbookGenerationItem[] items =
        [
            new("sheet/1", true, """{"cases":[{"name":"Testcase 1: Tạo đơn hàng"}]}""", null),
            new("sheet/2", true, """{"cases":[{"name":"Testcase 2: Tạo đơn hàng"}]}""", null),
            new("sheet/3", true, "{invalid-json", null),
        ];

        IReadOnlyList<string> names = WorkbookOutputFiles.Name(items);
        Equal("tạo-đơn-hàng.json", names[0], "workbook output names first file from Vietnamese title");
        Equal("tạo-đơn-hàng-workbook-case-2.json", names[1], "workbook output appends deterministic collision suffix");
        Equal("sheet-3.json", names[2], "workbook output falls back to CaseId slug on invalid JSON");
    }

    private static void Equal(string expected, string actual, string name)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException($"{name}: expected '{expected}', actual '{actual}'");
    }

    private sealed class StubWorkbookAdapter(string project) : IWorkbookProjectAdapter
    {
        public string Project => project;
        public string Name => "stub";

        public WorkbookAnalysis Analyze(WorkbookDocument workbook)
            => new(Project, Name, workbook.FileName, workbook.Sha256, [], []);

        public string Generate(WorkbookDocument workbook, WorkbookCaseDescriptor descriptor, string repositoryRoot)
            => "{}";
    }
}
