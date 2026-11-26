using System.Text;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// <c>umbraco cloud configuration pull</c>: pulls the configuration values and secrets for local development from Umbraco Cloud.
/// </summary>
internal sealed class ConfigurationPullCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly LocalConfigurationPuller _puller;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public ConfigurationPullCommandHandler(IEnvironment environment, LocalConfigurationPuller puller, EnvironmentAliasExplainer explainer, IOutput output, IReporter reporter)
    {
        _environment = environment;
        _puller = puller;
        _explainer = explainer;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(string? projectId, string? environmentAlias, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(projectId, _environment);

        _reporter.Info("Pulling the configuration from Umbraco Cloud.");
        ConfigurationPullResult result;
        try
        {
            result = await _puller.PullAsync(credentials, environmentAlias, _environment.CurrentDirectory, cancellationToken);
        }
        catch (CliException exception) when (environmentAlias is not null && exception.ExitCode != ExitCodes.AuthenticationFailed)
        {
            // Only now are the environments looked up, to name the available aliases when the alias is what's wrong
            if (await _explainer.ExplainAsync(credentials, environmentAlias, deploying: false, cancellationToken) is { } explained)
            {
                throw explained;
            }

            throw;
        }
        _output.Write(result, CliJsonContext.Default.ConfigurationPullResult, _ => FormatText(result));
        return ExitCodes.Success;
    }

    private static string FormatText(ConfigurationPullResult result)
    {
        var text = new StringBuilder();
        text.AppendLine(result.Names.Count == 0
            ? $"Umbraco Cloud has no configuration for this project{ConfigurationInitCommandHandler.FromEnvironment(result.Environment)}; wrote an empty {result.File}."
            : $"Wrote {result.Names.Count} configuration value{(result.Names.Count == 1 ? string.Empty : "s")}{ConfigurationInitCommandHandler.FromEnvironment(result.Environment)} to {result.File}:");
        ConfigurationInitCommandHandler.AppendNames(text, result.Names, "  ");
        if (result.GitignoreUpdated)
        {
            text.AppendLine($"  Added /{LocalEnvironmentFile.FileName} to .gitignore, so it isn't committed.");
        }

        text.Append("  The CLI uses these values in this repository; environment variables that are set take precedence.");
        return text.ToString();
    }
}
