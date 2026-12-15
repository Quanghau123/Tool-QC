namespace AutoTest.Runner;

public enum CliCommand
{
    Run,
    Init,
    List,
    Preflight,
    Ui,
    Stub,
    ScanMessages,
    Config,
    Doctor,
    Fuzz,
    AuditSecurity,
    Hunt,
    Env,
    Seed,
    Help,
    Version,
}

public sealed record CliOptions(
    CliCommand Command,
    string? PositionalTarget,
    string? SubAction,
    string? IntegrationName,
    string? ConfigKey,
    string? ConfigValue,
    string? ProjectDirectory,
    string? ProjectsRoot,
    string? ProjectName,
    string? ArtifactsDirectory,
    string? TestcaseDirectory,
    string? Tags,
    string? CaseIds,
    string? InitProjectName,
    string? SourcePath,
    string? CataloguePath,
    string? OutputPath,
    string? SessionId,
    string? UrlOverride,
    string? AltTokenEnvVar,
    string? SeedFile,
    string? CloneFrom,
    string? TestDbName,
    int? MaxMutations,
    bool SharedInRepo,
    bool StrictMode,
    bool SeedBeforeRun,
    bool Background,
    bool ChildProcess,
    bool Force,
    bool SequentialChain,
    bool AllowIncompleteCoverage,
    bool JsonOutput,
    int Port,
    bool NoBrowser);

/// <summary>
/// Parses toolqc subcommands and legacy runner flags into a strongly typed option set.
/// Logic: Supports init/list/preflight/run/stub/scan-messages/config/doctor/ui plus legacy flag-only invocation.
/// Warning: Fails fast with InvalidDataException on unknown flags or missing flag values (CLI exit code 2).
/// </summary>
public static class CliArguments
{
    public static CliOptions Parse(string[] args)
    {
        int index = 0;
        CliCommand command = CliCommand.Run;
        bool explicitSubcommand = false;

        if (args.Length > 0 && !args[0].StartsWith('-'))
        {
            command = args[0].ToLowerInvariant() switch
            {
                "init" => CliCommand.Init,
                "list" => CliCommand.List,
                "preflight" => CliCommand.Preflight,
                "run" => CliCommand.Run,
                "ui" => CliCommand.Ui,
                "stub" => CliCommand.Stub,
                "scan-messages" => CliCommand.ScanMessages,
                "config" => CliCommand.Config,
                "doctor" => CliCommand.Doctor,
                "fuzz" => CliCommand.Fuzz,
                "audit-security" => CliCommand.AuditSecurity,
                "hunt" => CliCommand.Hunt,
                "env" => CliCommand.Env,
                "seed" => CliCommand.Seed,
                "help" => CliCommand.Help,
                _ => throw new InvalidDataException($"Lệnh không được hỗ trợ: '{args[0]}'. Dùng 'toolqc --help' để xem danh sách lệnh."),
            };
            explicitSubcommand = true;
            index = 1;
        }

        string? positionalTarget = null;
        string? subAction = null;
        string? integrationName = null;
        string? configKey = null;
        string? configValue = null;

        if (command == CliCommand.Init && index < args.Length && !args[index].StartsWith('-'))
        {
            positionalTarget = args[index];
            index++;
        }
        else if (command == CliCommand.Stub)
        {
            if (index < args.Length && !args[index].StartsWith('-'))
            {
                subAction = args[index].ToLowerInvariant();
                index++;
            }
            if (index < args.Length && !args[index].StartsWith('-'))
            {
                integrationName = args[index];
                index++;
            }
        }
        else if (command is CliCommand.Config or CliCommand.Env)
        {
            if (index < args.Length && !args[index].StartsWith('-'))
            {
                subAction = args[index].ToLowerInvariant();
                index++;
            }
            if (index < args.Length && !args[index].StartsWith('-'))
            {
                configKey = args[index];
                index++;
            }
            if (index < args.Length && !args[index].StartsWith('-'))
            {
                configValue = args[index];
                index++;
            }
        }

        string? projectDirectory = null;
        string? projectsRoot = null;
        string? projectName = null;
        string? artifactsDirectory = null;
        string? testcaseDirectory = null;
        string? tags = null;
        string? caseIds = null;
        string? initProjectName = null;
        string? sourcePath = null;
        string? cataloguePath = null;
        string? outputPath = null;
        string? sessionId = null;
        string? urlOverride = null;
        string? altTokenEnvVar = null;
        string? seedFile = null;
        string? cloneFrom = null;
        string? testDbName = null;
        int? maxMutations = null;
        bool sharedInRepo = false;
        bool strictMode = false;
        bool seedBeforeRun = false;
        bool background = false;
        bool childProcess = false;
        bool force = false;
        bool sequentialChain = false;
        bool preflightOnly = false;
        bool allowIncompleteCoverage = false;
        bool jsonOutput = false;
        int port = 5080;
        bool noBrowser = false;

        while (index < args.Length)
        {
            string flag = args[index];
            switch (flag.ToLowerInvariant())
            {
                case "--help":
                case "-h":
                    return DefaultFor(CliCommand.Help);
                case "--version":
                case "-v":
                    return DefaultFor(CliCommand.Version);
                case "--project-dir":
                case "--workspace":
                    projectDirectory = RequireValue(args, ref index, flag);
                    break;
                case "--projects-root":
                    projectsRoot = RequireValue(args, ref index, flag);
                    break;
                case "--project":
                    projectName = RequireValue(args, ref index, flag);
                    break;
                case "--artifacts-dir":
                    artifactsDirectory = RequireValue(args, ref index, flag);
                    break;
                case "--testcase-directory":
                    testcaseDirectory = RequireValue(args, ref index, flag);
                    break;
                case "--tags":
                    tags = RequireValue(args, ref index, flag);
                    break;
                case "--case-ids":
                    caseIds = RequireValue(args, ref index, flag);
                    break;
                case "--name":
                    initProjectName = RequireValue(args, ref index, flag);
                    break;
                case "--source":
                    sourcePath = RequireValue(args, ref index, flag);
                    break;
                case "--catalogue":
                    cataloguePath = RequireValue(args, ref index, flag);
                    break;
                case "--output":
                    outputPath = RequireValue(args, ref index, flag);
                    break;
                case "--session":
                    sessionId = RequireValue(args, ref index, flag);
                    break;
                case "--url":
                    urlOverride = RequireValue(args, ref index, flag);
                    break;
                case "--alt-token-env":
                    altTokenEnvVar = RequireValue(args, ref index, flag);
                    break;
                case "--file":
                    seedFile = RequireValue(args, ref index, flag);
                    break;
                case "--clone-from":
                    cloneFrom = RequireValue(args, ref index, flag);
                    break;
                case "--test-db":
                    testDbName = RequireValue(args, ref index, flag);
                    break;
                case "--seed":
                    seedBeforeRun = true;
                    break;
                case "--max-mutations":
                    string rawMax = RequireValue(args, ref index, flag);
                    if (!int.TryParse(rawMax, out int parsedMax) || parsedMax < 1)
                        throw new InvalidDataException($"Giá trị --max-mutations không hợp lệ: '{rawMax}'.");
                    maxMutations = parsedMax;
                    break;
                case "--port":
                    string rawPort = RequireValue(args, ref index, flag);
                    if (!int.TryParse(rawPort, out port) || port is < 1 or > 65535)
                        throw new InvalidDataException($"Cổng không hợp lệ: '{rawPort}'.");
                    break;
                case "--shared":
                    sharedInRepo = true;
                    break;
                case "--strict":
                    strictMode = true;
                    break;
                case "--background":
                    background = true;
                    break;
                case "--child":
                    childProcess = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--sequential-chain":
                    sequentialChain = true;
                    break;
                case "--preflight-only":
                    preflightOnly = true;
                    break;
                case "--allow-incomplete-coverage":
                    allowIncompleteCoverage = true;
                    break;
                case "--json":
                case "--json-summary":
                    jsonOutput = true;
                    break;
                case "--no-browser":
                    noBrowser = true;
                    break;
                default:
                    throw new InvalidDataException($"Tham số không được hỗ trợ: '{flag}'. Dùng 'toolqc --help' để xem hướng dẫn.");
            }
            index++;
        }

        if (!explicitSubcommand && preflightOnly)
            command = CliCommand.Preflight;
        else if (explicitSubcommand && command == CliCommand.Run && preflightOnly)
            command = CliCommand.Preflight;

        return new(
            command,
            positionalTarget,
            subAction,
            integrationName,
            configKey,
            configValue,
            projectDirectory,
            projectsRoot,
            projectName,
            artifactsDirectory,
            testcaseDirectory,
            tags,
            caseIds,
            initProjectName,
            sourcePath,
            cataloguePath,
            outputPath,
            sessionId,
            urlOverride,
            altTokenEnvVar,
            seedFile,
            cloneFrom,
            testDbName,
            maxMutations,
            sharedInRepo,
            strictMode,
            seedBeforeRun,
            background,
            childProcess,
            force,
            sequentialChain,
            allowIncompleteCoverage,
            jsonOutput,
            port,
            noBrowser);
    }

    public static string HelpText() => """
        toolqc — Data-driven API automation CLI (Git-clean & Project-Local Workspace)

        Usage:
          toolqc init [path] [--name <project>] [--shared] [--force] [--json]
          toolqc doctor [--url <http://...>] [--json]
          toolqc config <list|get|set|unset> [key] [value] [--json]
          toolqc env <keys|set|unset> [key] [value] [--json]
          toolqc seed [--file <seed/seed.sql>] [--clone-from <conn-or-env>] [--test-db <name>] [--json]
          toolqc list [--tags <a,b>] [--case-ids <id1,id2>] [--json]
          toolqc preflight [--tags <a,b>] [--allow-incomplete-coverage] [--json]
          toolqc run [--url <http://...>] [--seed] [--tags <a,b>] [--case-ids <id1,id2>] [--sequential-chain] [--strict] [--json-summary]
          toolqc hunt [--url <http://...>] [--seed] [--tags <a,b>] [--case-ids <id1,id2>] [--sequential-chain] [--strict] [--alt-token-env <ALT_AUTH_TOKEN>] [--max-mutations <40>] [--json-summary]
          toolqc fuzz [--url <http://...>] [--tags <a,b>] [--max-mutations <40>] [--json]
          toolqc audit-security [--url <http://...>] [--tags <a,b>] [--alt-token-env <ALT_AUTH_TOKEN>] [--json]
          toolqc stub <list|start|status|inspect|stop> [name] [--background] [--session <id>] [--json]
          toolqc scan-messages --source <dir> [--catalogue <project.json>] [--output <file.xlsx>] [--json]
          toolqc ui [--port <5080>] [--no-browser]

        Workspace modes:
          Default (`toolqc init`): stores workspace in ~/.toolqc/workspaces/<project> (keeps target Git repo 100% clean)
          Shared  (`toolqc init --shared`): stores ./toolqc/ inside the repository for team PR collaboration

        Exit codes:
          0  Success / All testcases passed / Preflight passed
          1  One or more testcases failed
          2  Configuration, workspace, argument, or path-boundary error
          3  Preflight validation failed (schema-v2, coverage, or error catalogue)
        """;

    private static CliOptions DefaultFor(CliCommand command)
        => new(command, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, false, false, false, false, false, false, false, false, false, 5080, false);

    private static string RequireValue(string[] args, ref int index, string flag)
    {
        if (index + 1 >= args.Length)
            throw new InvalidDataException($"Thiếu giá trị cho tham số '{flag}'.");
        index++;
        return args[index];
    }
}
