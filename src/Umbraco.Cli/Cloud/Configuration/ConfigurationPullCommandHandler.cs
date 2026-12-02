using System.Text;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// <c>umbraco cloud configuration pull</c>: pulls the configuration values and secrets for local development from Umbraco Cloud into the web project's user secrets.
/// </summary>
internal sealed class ConfigurationPullCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly LocalConfigurationPuller _puller;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public ConfigurationPullCommandHandler(IEnvironment environment, LocalConfigurationPuller puller, IOutput output, IReporter reporter)
    {
        _environment = environment;
        _puller = puller;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(string? projectId, string? environmentAlias, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(projectId, _environment);

        _reporter.Info("Pulling the configuration from Umbraco Cloud.");
        ConfigurationPullResult result = await _puller.PullAsync(credentials, environmentAlias, _environment.CurrentDirectory, cancellationToken);
        _output.Write(result, CliJsonContext.Default.ConfigurationPullResult, _ => FormatText(result, _environment.CurrentDirectory));
        return ExitCodes.Success;
    }

    private static string FormatText(ConfigurationPullResult result, string currentDirectory)
    {
        string userSecrets = ConfigurationConnectCommandHandler.DescribeUserSecrets(result.Project, result.UserSecretsId, currentDirectory);
        var text = new StringBuilder();
        if (result.Names.Count == 0)
        {
            text.AppendLine($"Umbraco Cloud has no configuration for this project{ConfigurationConnectCommandHandler.FromEnvironment(result.Environment)}, so no values were written to {userSecrets}.");
        }
        else
        {
            text.AppendLine($"{ConfigurationConnectCommandHandler.DescribeWritten(result.Names.Count, result.Environment)} to {userSecrets}:");
            ConfigurationConnectCommandHandler.AppendNames(text, result.Names, "  ");
            text.AppendLine($"  {ConfigurationConnectCommandHandler.ReadInDevelopment}");
        }

        ConfigurationConnectCommandHandler.AppendRemoved(text, result.Removed, string.Empty);
        return text.ToString().TrimEnd();
    }
}
