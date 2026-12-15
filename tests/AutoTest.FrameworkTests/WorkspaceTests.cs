using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.Http;
using AutoTest.TestValidation;

namespace AutoTest.FrameworkTests;

/// <summary>
/// Verifies shared workspace resolution, initialization, boundary guards, and secret redaction.
/// Logic: Runs isolated temp-directory scenarios for BR-03, BR-04, and schema-v2 starter validity.
/// Warning: Always cleans up temporary directories to keep host test state deterministic.
/// </summary>
public static class WorkspaceTests
{
    public static void Run()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"toolqc-ws-tests-{Guid.NewGuid():N}");
        string isolatedUserConfig = Path.Combine(tempRoot, "user-toolqc");
        Directory.CreateDirectory(tempRoot);
        string? previousUserConfig = Environment.GetEnvironmentVariable(UserToolQcConfig.ConfigDirectoryEnvVar);
        Environment.SetEnvironmentVariable(UserToolQcConfig.ConfigDirectoryEnvVar, isolatedUserConfig);
        try
        {
            TestResolutionPriority(tempRoot);
            TestAutoWalkAndGitBoundary(tempRoot);
            TestGitCleanExternalWorkspaceMapping(tempRoot);
            TestLegacyProjectsRootFallback(tempRoot);
            TestPathTraversalAndPrefixGuards(tempRoot);
            TestWorkspaceInitializerAndSchemaV2Preflight(tempRoot);
            TestSecretRedactorMasksKnownAndDynamicKeys(tempRoot);
        }
        finally
        {
            Environment.SetEnvironmentVariable(UserToolQcConfig.ConfigDirectoryEnvVar, previousUserConfig);
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    private static void TestResolutionPriority(string root)
    {
        string explicitDir = Path.Combine(root, "explicit-ws");
        WorkspaceInitializer.Initialize(explicitDir, "explicit-api", force: true, sharedInRepo: true);
        string explicitToolqc = Path.Combine(explicitDir, "toolqc");

        string cwdRepo = Path.Combine(root, "cwd-repo");
        Directory.CreateDirectory(Path.Combine(cwdRepo, ".git"));
        WorkspaceInitializer.Initialize(cwdRepo, "cwd-api", force: true, sharedInRepo: true);

        string multiRoot = Path.Combine(root, "multi-root");
        string multiProject = Path.Combine(multiRoot, "projects", "multi-api");
        Directory.CreateDirectory(multiProject);
        File.WriteAllText(Path.Combine(multiProject, "project.json"), """{"name":"multi-api","baseUrlVariable":"API_BASE_URL"}""");

        ResolvedProjectWorkspace resolved = WorkspaceProjectResolver.Resolve(new(
            ProjectDirectory: explicitToolqc,
            ProjectsRoot: Path.Combine(multiRoot, "projects"),
            ProjectName: "multi-api",
            CurrentDirectory: cwdRepo));
        Equal(explicitToolqc, resolved.ProjectDirectory, "explicit --project-dir wins over CWD and --projects-root");
        Equal(WorkspaceMode.ProjectLocal.ToString(), resolved.Mode.ToString(), "explicit --project-dir uses ProjectLocal mode");
        Equal(Path.Combine(explicitToolqc, ".artifacts"), resolved.ArtifactsDirectory, "explicit --project-dir stores artifacts inside workspace");
    }

    private static void TestAutoWalkAndGitBoundary(string root)
    {
        string outer = Path.Combine(root, "outer");
        WorkspaceInitializer.Initialize(outer, "outer-api", force: true);

        string innerRepo = Path.Combine(outer, "inner-repo");
        string innerNested = Path.Combine(innerRepo, "src", "Api");
        Directory.CreateDirectory(Path.Combine(innerRepo, ".git"));
        Directory.CreateDirectory(innerNested);

        // Must NOT walk past inner-repo/.git to pick up outer/toolqc.
        string? crossed = WorkspaceProjectResolver.TryFindProjectLocalWorkspace(innerNested);
        if (crossed is not null)
            throw new InvalidOperationException($"auto-walk crossed .git boundary and returned '{crossed}'");

        // Once inner-repo has its own ./toolqc, nested subdirectories must resolve it.
        WorkspaceInitializer.Initialize(innerRepo, "inner-api", force: true, sharedInRepo: true);
        ResolvedProjectWorkspace resolved = WorkspaceProjectResolver.Resolve(new(CurrentDirectory: innerNested));
        Equal(Path.Combine(innerRepo, "toolqc"), resolved.ProjectDirectory, "auto-walk finds repo-root ./toolqc from nested directory");
        Equal("inner-api", resolved.ProjectName, "auto-walk reads project name from project.json");
    }

    private static void TestGitCleanExternalWorkspaceMapping(string root)
    {
        string cleanRepo = Path.Combine(root, "clean-backend-repo");
        string cleanNested = Path.Combine(cleanRepo, "src", "Controllers");
        Directory.CreateDirectory(Path.Combine(cleanRepo, ".git"));
        Directory.CreateDirectory(cleanNested);

        WorkspaceInitResult init = WorkspaceInitializer.Initialize(cleanRepo, "clean-api");
        Equal("false", init.SharedInRepo.ToString().ToLowerInvariant(), "default init uses Git-clean external workspace");
        Equal("false", Directory.Exists(Path.Combine(cleanRepo, "toolqc")).ToString().ToLowerInvariant(), "default init leaves target Git repo clean");
        Equal("true", Directory.Exists(init.WorkspaceDirectory).ToString().ToLowerInvariant(), "default init creates external workspace under user config dir");

        ResolvedProjectWorkspace resolved = WorkspaceProjectResolver.Resolve(new(CurrentDirectory: cleanNested));
        Equal(init.WorkspaceDirectory, resolved.ProjectDirectory, "resolver finds mapped external workspace from nested repo folder");
        Equal("clean-api", resolved.ProjectName, "mapped workspace resolves project name");
    }

    private static void TestLegacyProjectsRootFallback(string root)
    {
        string homeRoot = Path.Combine(root, "toolqc-home");
        string legacyProject = Path.Combine(homeRoot, "projects", "legacy-api");
        Directory.CreateDirectory(legacyProject);
        File.WriteAllText(Path.Combine(legacyProject, "project.json"), """{"name":"legacy-api","baseUrlVariable":"API_BASE_URL"}""");

        string emptyCwd = Path.Combine(root, "empty-cwd");
        Directory.CreateDirectory(Path.Combine(emptyCwd, ".git"));

        ResolvedProjectWorkspace resolved = WorkspaceProjectResolver.Resolve(new(
            ProjectName: "legacy-api",
            CurrentDirectory: emptyCwd,
            ToolQcHome: homeRoot));
        Equal(WorkspaceMode.MultiProject.ToString(), resolved.Mode.ToString(), "TOOLQC_HOME resolves MultiProject mode");
        Equal(legacyProject, resolved.ProjectDirectory, "TOOLQC_HOME resolves legacy project directory");
    }

    private static void TestPathTraversalAndPrefixGuards(string root)
    {
        string projectsRoot = Path.Combine(root, "guard-projects");
        Directory.CreateDirectory(projectsRoot);

        Throws<InvalidDataException>(() => WorkspaceProjectResolver.SafeResolveProjectInRoot(projectsRoot, "../outside"), "rejects parent traversal");
        Throws<InvalidDataException>(() => WorkspaceProjectResolver.SafeResolveProjectInRoot(projectsRoot, "a/b"), "rejects slash in project name");
        Throws<InvalidDataException>(() => WorkspaceProjectResolver.SafeResolveProjectInRoot(projectsRoot, "a\\b"), "rejects backslash in project name");

        string allowed = Path.Combine(root, "ws");
        string spoofedSibling = Path.Combine(root, "ws2", "file.json");
        Equal("false", WorkspaceProjectResolver.IsPathWithinDirectory(spoofedSibling, allowed).ToString().ToLowerInvariant(), "rejects sibling directory prefix spoofing");
        Equal("true", WorkspaceProjectResolver.IsPathWithinDirectory(Path.Combine(allowed, "sub", "a.json"), allowed).ToString().ToLowerInvariant(), "allows nested child path");
    }

    private static void TestWorkspaceInitializerAndSchemaV2Preflight(string root)
    {
        string serviceRepo = Path.Combine(root, "billing-service");
        Directory.CreateDirectory(serviceRepo);

        WorkspaceInitResult first = WorkspaceInitializer.Initialize(serviceRepo);
        Equal("billing-service", first.ProjectName, "init infers project name from target directory");
        Equal("6", first.CreatedFiles.Count.ToString(), "init creates all 6 starter files including seed.sql");

        string projectPath = Path.Combine(first.WorkspaceDirectory, "project.json");
        ProjectSpec spec = SpecLoader.Project(projectPath);
        ErrorCatalogueSpec catalogue = SpecLoader.ErrorCatalogue(first.WorkspaceDirectory, spec);
        CaseSpec[] cases = SpecLoader.Cases(Path.Combine(first.WorkspaceDirectory, "testcases"), spec.Name).ToArray();
        Equal("1", cases.Length.ToString(), "init creates 1 starter smoke testcase");

        string envFile = Path.Combine(first.WorkspaceDirectory, ".env.example");
        EnvironmentStore env = EnvironmentStore.Load(envFile);
        HttpStepExecutor httpExecutor = new(spec, env);
        try
        {
            IReadOnlyList<ValidationIssue> issues = TestcaseValidator.Validate(
                Path.Combine(first.WorkspaceDirectory, "testcases"),
                spec,
                cases,
                [httpExecutor],
                validateTemporaryFiles: true,
                requireCompleteCoverage: true,
                catalogue: catalogue);
            Equal("0", issues.Count.ToString(), "initialized starter workspace passes full schema-v2 preflight");
        }
        finally
        {
            httpExecutor.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        // Second call without --force must protect existing workspace.
        Throws<InvalidOperationException>(() => WorkspaceInitializer.Initialize(serviceRepo), "init refuses to overwrite without force");

        // Second call with --force succeeds cleanly.
        WorkspaceInitResult forced = WorkspaceInitializer.Initialize(serviceRepo, "custom-billing", force: true);
        Equal("custom-billing", forced.ProjectName, "init with force updates project name");
    }

    private static void TestSecretRedactorMasksKnownAndDynamicKeys(string root)
    {
        string envPath = Path.Combine(root, "secret-test.env");
        File.WriteAllText(envPath, """
            AUTH_TOKEN=tok-known-999
            AUTH_PASSWORD=pwd-known-888
            DB_CONNECTION_STRING=Host=localhost;Password=db-secret-777
            CUSTOM_API_SECRET=dyn-secret-666
            PUBLIC_NAME=billing-api
            """);
        EnvironmentStore env = EnvironmentStore.Load(envPath);
        string raw = "Request for billing-api failed with tok-known-999, pwd-known-888, Host=localhost;Password=db-secret-777, dyn-secret-666.";
        string redacted = SecretRedactor.Redact(raw, env);

        Equal("true", redacted.Contains("billing-api", StringComparison.Ordinal).ToString().ToLowerInvariant(), "redactor preserves non-secret text");
        Equal("false", redacted.Contains("tok-known-999", StringComparison.Ordinal).ToString().ToLowerInvariant(), "redactor masks AUTH_TOKEN");
        Equal("false", redacted.Contains("pwd-known-888", StringComparison.Ordinal).ToString().ToLowerInvariant(), "redactor masks AUTH_PASSWORD");
        Equal("false", redacted.Contains("db-secret-777", StringComparison.Ordinal).ToString().ToLowerInvariant(), "redactor masks DB_CONNECTION_STRING");
        Equal("false", redacted.Contains("dyn-secret-666", StringComparison.Ordinal).ToString().ToLowerInvariant(), "redactor masks dynamic *_SECRET key");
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
