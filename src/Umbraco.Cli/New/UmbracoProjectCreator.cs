using System.Text.RegularExpressions;
using NuGet.Versioning;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.New;

/// <summary>
/// Creates a new Umbraco project with the Umbraco.Templates <c>umbraco</c> template, laid out like the Cloud scaffold.
/// </summary>
internal sealed partial class UmbracoProjectCreator
{
    /// <summary>
    /// The options the Cloud scaffold passes to the <c>umbraco</c> template.
    /// </summary>
    private static readonly string[] CloudTemplateOptions =
    [
        "--use-https-redirect",
        "--package-management", "Central",
    ];

    private readonly IDotnetCli _dotnetCli;
    private readonly IEnvironment _environment;
    private readonly IReporter _reporter;

    public UmbracoProjectCreator(IDotnetCli dotnetCli, IEnvironment environment, IReporter reporter)
    {
        _dotnetCli = dotnetCli;
        _environment = environment;
        _reporter = reporter;
    }

    /// <summary>
    /// Validates the project name, which is also the name of a new directory for it, so it can't contain a path.
    /// </summary>
    public static void ValidateName(string name)
    {
        if (NamePattern().IsMatch(name) is false)
        {
            throw new UsageException($"'{name}' is not a valid project name.", "Use letters, digits, '.', '_' or '-', starting with a letter.");
        }
    }

    /// <summary>
    /// Validates the project name and the repository root before anything is created.
    /// </summary>
    /// <param name="name">The name of the Umbraco project.</param>
    /// <param name="excludeGitignore">Whether no <c>.gitignore</c> files are created.</param>
    /// <param name="extraRootFiles">Other files that will be written at the repository root, such as the Cloud scaffold's.</param>
    /// <param name="repositoryRoot">The directory the Umbraco project is created in.</param>
    public static void ValidateTarget(string name, bool excludeGitignore, IReadOnlyCollection<string> extraRootFiles, string repositoryRoot)
    {
        ValidateName(name);

        // Other files (such as a README, LICENSE or local package feed) may exist, as long as nothing would be overwritten
        List<string> conflicts = GetCreatedPaths(name, excludeGitignore, extraRootFiles)
            .Where(path => File.Exists(Path.Combine(repositoryRoot, path)) || Directory.Exists(Path.Combine(repositoryRoot, path)))
            .ToList();
        if (conflicts.Count > 0)
        {
            throw new UsageException(
                $"'{repositoryRoot}' already contains {string.Join(", ", conflicts)}.",
                "Run umbraco new in a directory without these files.");
        }
    }

    /// <summary>
    /// Gets the paths (relative to the repository root) that creating an Umbraco project writes, with the other root files.
    /// </summary>
    internal static IEnumerable<string> GetCreatedPaths(string name, bool excludeGitignore, IReadOnlyCollection<string> extraRootFiles)
        => [Path.Combine("src", name), $"{name}.slnx", .. GetSolutionItems(excludeGitignore), .. extraRootFiles];

    /// <summary>
    /// Gets the files created at the repository root that are listed as Solution Items.
    /// </summary>
    private static IEnumerable<string> GetSolutionItems(bool excludeGitignore)
        => ["Directory.Packages.props", .. excludeGitignore ? Array.Empty<string>() : [".gitignore"]];

    /// <summary>
    /// Creates the Umbraco project, with the extras of its Products, and the solution.
    /// </summary>
    /// <param name="name">The name of the Umbraco project (and the solution).</param>
    /// <param name="repositoryRoot">The directory to create the solution in, with the Umbraco project in <c>src/{name}</c>.</param>
    /// <param name="templateVersion">The Umbraco.Templates version.</param>
    /// <param name="developmentMode"><c>ide</c> or <c>backoffice</c>.</param>
    /// <param name="excludeGitignore">Whether no <c>.gitignore</c> files are created.</param>
    /// <param name="products">The Products the Umbraco project gets, whose template options and <c>.gitignore</c> rules are added.</param>
    /// <param name="templateOptions">The user's options for the <c>umbraco</c> template (after <c>--</c>), passed last.</param>
    /// <param name="filesWritten">The list the full paths of the files written are added to.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The full path of the project file.</returns>
    public async Task<string> CreateAsync(
        string name,
        string repositoryRoot,
        NuGetVersion templateVersion,
        string developmentMode,
        bool excludeGitignore,
        IReadOnlyList<ProductCatalog.Product> products,
        IReadOnlyList<string> templateOptions,
        List<string> filesWritten,
        CancellationToken cancellationToken)
    {
        string hive = await EnsureTemplateAsync(templateVersion, cancellationToken);

        string projectDirectory = Path.Combine(repositoryRoot, "src", name);
        _reporter.Info($"Creating the Umbraco {templateVersion} project {name} in {projectDirectory}.");
        // A development mode given in the template options (also as -dm=value or -dm:value) wins over the --development-mode option
        string[] developmentModeOptions = templateOptions.Any(option => OptionTokens.GetName(option) is "-dm" or "--development-mode")
            ? []
            : ["--development-mode", developmentMode == "backoffice" ? "BackofficeDevelopment" : "IDEDevelopment"];
        await _dotnetCli.RunAsync(
            [
                "new", "umbraco", "-n", name, "-o", projectDirectory, .. CloudTemplateOptions, .. developmentModeOptions,
                excludeGitignore ? "--exclude-gitignore" : "--minimal-gitignore",
                "--no-restore", "--no-update-check", "--debug:custom-hive", hive,
                .. products.SelectMany(product => product.TemplateOptions), .. templateOptions,
            ],
            repositoryRoot,
            cancellationToken);

        string projectPath = Path.Combine(projectDirectory, $"{name}.csproj");
        if (File.Exists(projectPath) is false)
        {
            throw new CliException($"The umbraco template didn't create {projectPath}.");
        }

        // The Cloud scaffold keeps central package management at the repository root
        string packagesProps = Path.Combine(projectDirectory, "Directory.Packages.props");
        if (File.Exists(packagesProps))
        {
            string rootPackagesProps = Path.Combine(repositoryRoot, "Directory.Packages.props");
            File.Move(packagesProps, rootPackagesProps, overwrite: true);
            filesWritten.Add(rootPackagesProps);
        }

        if (excludeGitignore is false)
        {
            filesWritten.AddRange(await CreateGitignoreAsync(repositoryRoot, projectDirectory, products, cancellationToken));
        }

        string solution = await CreateSolutionAsync(name, repositoryRoot, projectPath, excludeGitignore, cancellationToken);
        filesWritten.Add(solution);
        return projectPath;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9._-]*$")]
    private static partial Regex NamePattern();

    /// <summary>
    /// Installs the Umbraco.Templates version into its own template store, so the user's installed templates are never changed.
    /// </summary>
    private async Task<string> EnsureTemplateAsync(NuGetVersion version, CancellationToken cancellationToken)
    {
        string hive = Path.Combine(_environment.CacheDirectory, "templates", version.ToNormalizedString());
        string marker = Path.Combine(hive, ".installed");
        if (File.Exists(marker))
        {
            _reporter.Verbose($"Using the cached Umbraco.Templates {version} in {hive}.");
            return hive;
        }

        _reporter.Info($"Installing Umbraco.Templates {version}.");
        Directory.CreateDirectory(hive);
        await _dotnetCli.RunAsync(
            ["new", "install", $"{UmbracoReleases.TemplatesPackageId}@{version.ToNormalizedString()}", "--debug:custom-hive", hive],
            hive,
            cancellationToken);

        await File.WriteAllTextAsync(marker, version.ToNormalizedString(), cancellationToken);
        return hive;
    }

    /// <summary>
    /// Creates the .NET <c>.gitignore</c> at the repository root, and adds the Products' rules to the template's minimal (Umbraco-specific) one.
    /// </summary>
    private async Task<IReadOnlyList<string>> CreateGitignoreAsync(
        string repositoryRoot,
        string projectDirectory,
        IReadOnlyList<ProductCatalog.Product> products,
        CancellationToken cancellationToken)
    {
        await _dotnetCli.RunAsync(["new", "gitignore", "-o", repositoryRoot], repositoryRoot, cancellationToken);

        string projectGitignore = Path.Combine(projectDirectory, ".gitignore");
        string rules = string.Concat(products.Select(product => product.GitignoreRules));
        if (rules.Length > 0)
        {
            await File.AppendAllTextAsync(projectGitignore, rules, cancellationToken);
        }

        return [Path.Combine(repositoryRoot, ".gitignore"), projectGitignore];
    }

    private async Task<string> CreateSolutionAsync(string name, string repositoryRoot, string projectPath, bool excludeGitignore, CancellationToken cancellationToken)
    {
        await _dotnetCli.RunAsync(["new", "sln", "-n", name, "-o", repositoryRoot, "--format", "slnx"], repositoryRoot, cancellationToken);

        string solution = Path.Combine(repositoryRoot, $"{name}.slnx");
        await _dotnetCli.RunAsync(["sln", solution, "add", projectPath], repositoryRoot, cancellationToken);

        SolutionFile.AddSolutionItems(solution, GetSolutionItems(excludeGitignore));
        return solution;
    }
}
