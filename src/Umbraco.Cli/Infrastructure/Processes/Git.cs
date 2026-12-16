namespace Umbraco.Cli.Infrastructure.Processes;

/// <inheritdoc />
internal sealed class Git : IGit
{
    private readonly IProcessRunner _processRunner;

    public Git(IProcessRunner processRunner) => _processRunner = processRunner;

    public async Task<IReadOnlyList<string>> ListFilesAsync(string directory, CancellationToken cancellationToken)
    {
        ProcessResult result = await _processRunner.RunAsync(
            "git",
            ["ls-files", "--cached", "--others", "--exclude-standard", "-z"],
            directory,
            cancellationToken);

        if (result.ExitCode != 0)
        {
            throw new CliException(
                $"Could not list the files to upload with git: {result.StandardError.Trim()}",
                ExitCodes.Error,
                "A Git deployment is created from a git work tree; use --type artifact to upload all files instead.");
        }

        return result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public async Task<string?> GetDefaultBranchAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult remoteHead = await _processRunner.RunAsync("git", ["symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD"], directory, cancellationToken);
            const string remotePrefix = "origin/";
            string remoteBranch = remoteHead.StandardOutput.Trim();
            if (remoteHead.ExitCode == 0 && remoteBranch.StartsWith(remotePrefix, StringComparison.Ordinal) && remoteBranch.Length > remotePrefix.Length)
            {
                return remoteBranch[remotePrefix.Length..];
            }

            // A repository made with git init and then pushed has no refs/remotes/origin/HEAD
            ProcessResult current = await _processRunner.RunAsync("git", ["branch", "--show-current"], directory, cancellationToken);
            string branch = current.StandardOutput.Trim();
            return current.ExitCode == 0 && branch.Length > 0 ? branch : null;
        }
        catch (CliException)
        {
            // git is not installed
            return null;
        }
    }

    public async Task<string?> GetHeadSubjectAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            ProcessResult result = await _processRunner.RunAsync("git", ["log", "-1", "--format=%s"], directory, cancellationToken);
            string subject = result.StandardOutput.Trim();
            return result.ExitCode == 0 && subject.Length > 0 ? subject : null;
        }
        catch (CliException)
        {
            // git is not installed
            return null;
        }
    }
}
