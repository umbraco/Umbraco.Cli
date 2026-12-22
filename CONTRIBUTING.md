# Contributing to the Umbraco CLI

Thanks for wanting to contribute to the Umbraco CLI! This guide explains how to report issues, build the CLI, and get a pull request merged.

By contributing you agree to the [Code of Conduct](https://github.com/umbraco/.github/blob/main/.github/CODE_OF_CONDUCT.md), and that your contributions are licensed under the [MIT license](LICENSE).

## Reporting issues

- **Bugs and feature requests**: open an [issue](https://github.com/umbraco/Umbraco.Cli/issues/new/choose) with one of the issue forms. Remove any secrets (API keys, ApiSecrets, client secrets, connection strings) from the commands and output you paste.
- **Questions**: ask on the [Umbraco forum](https://forum.umbraco.com); the issue tracker is not for support questions.
- **Documentation for Umbraco products**: report it in [UmbracoDocs](https://github.com/umbraco/UmbracoDocs/issues).
- **Security issues**: never report them as GitHub issues. Report them to security@umbraco.com, as described in [how to report a vulnerability in Umbraco](https://umbraco.com/about-us/trust-center/security-and-umbraco/how-to-report-a-vulnerability-in-umbraco/).

## Before you start

For anything bigger than a small fix, open an issue (or comment on an existing one) first, so we can agree on the approach before you spend time on it. Issues labelled `community/up-for-grabs` are a good place to start.

## Building and testing

You need the .NET SDK version in [global.json](global.json) (or a later feature band) and git.

```sh
git clone https://github.com/umbraco/Umbraco.Cli.git
cd Umbraco.Cli
dotnet build
dotnet test --filter "TestCategory!=Integration&TestCategory!=Smoke"   # unit tests
dotnet test --filter "TestCategory=Integration"                        # runs real git and dotnet, and queries nuget.org
dotnet run --project src/Umbraco.Cli -- --help
```

The Umbraco Cloud smoke tests (`TestCategory=Smoke`) only run when `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_KEY` are set; you don't need them to contribute.

To test against a non-production Umbraco Cloud API, set `UMBRACO_CLOUD_API_URL` to its base URL (HTTPS, or HTTP for localhost). It's only read from the environment variables of the process, never stored or pulled (not in user secrets or the CLI's credentials file), because it decides where the CI/CD API key is sent: a file in a cloned repository mustn't be able to send the key elsewhere. Set it in the terminal you test in (for example `$env:UMBRACO_CLOUD_API_URL = "https://..."` in PowerShell).

To try the CLI as a global tool, pack it and install it from the local folder:

```sh
dotnet pack src/Umbraco.Cli --output artifacts
dotnet tool update --global Umbraco.Cli --add-source artifacts --prerelease
```

### Mutation testing

[Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) checks how well the unit tests catch changes to the code: it makes small changes (mutants) to `src/Umbraco.Cli` and runs the tests against each one. A mutant that no test fails on has survived, which points at a gap in the tests. It's too slow for pull requests, so [devops/mutation-testing.yml](devops/mutation-testing.yml) runs it on `develop` every night instead: each run is named after its score and has a Mutation Report tab. It never fails a build.

```sh
dotnet tool restore
cd tests/Umbraco.Cli.Tests
dotnet stryker                                  # whole project; takes a while
dotnet stryker --mutate "**/Releases/**/*.cs"   # only one folder
dotnet stryker --since:develop                  # only code changed since develop
```

The settings are in [tests/Umbraco.Cli.Tests/stryker-config.json](tests/Umbraco.Cli.Tests/stryker-config.json): it runs the unit tests only (not `Integration` or `Smoke`) and skips the generated Umbraco Cloud API client. The HTML report is written to `StrykerOutput/` (ignored by git).

String literals aren't mutated: most are help texts and messages, which no test should fail on when they're reworded. A string that decides behaviour (a file or folder name, an environment variable, a configuration key, a `dotnet` argument, a value in the JSON output) needs a test of its own, because mutation testing won't point out that it has none.

## Making changes

- Branch from `develop` and target `develop` with your pull request. Name the branch after the change, such as `feature/deploy-schema-timeout` or `bugfix/deploy-schema-exit-code`.
- Keep pull requests focused on one change, and fill in the pull request template, including how to test it.
- Add or update tests for the change. Tests use NUnit and Moq, and fakes in `tests/Umbraco.Cli.Tests/TestHelpers` instead of real processes, the network or the system clock.
- Update the [command reference](docs/commands/README.md) when you add or change a command or option.
- Follow the [command conventions](docs/command-conventions.md) when you add or change a command (names, options, prompts, output).

### Code style

- The code style is defined in [.editorconfig](.editorconfig) and enforced by the build: the CI build uses `-warnaserror`, so run `dotnet build -warnaserror` before pushing.
- Follow the existing code: match the naming, comment density and idioms of the surrounding code.
- The CLI is trim and Native AOT compatible: use the source-generated `System.Text.Json` contexts (such as `CliJsonContext`) instead of reflection-based serialization, and don't add dependencies that aren't trim-safe.
- Don't add or upgrade package dependencies as part of an unrelated change.

### Commands

- Commands for a product or service go in a top-level command group named after it (such as `cloud` or `deploy`), with the same name as a tag in `PackageTags` in [Directory.Build.props](Directory.Build.props); a test checks this.
- Results go to stdout (as text, or with `-o json`, `yaml`, `tsv` or `none`, see [ADR 0022](docs/adr/0022-every-output-format-is-derived-from-the-json-result.md)), and progress, warnings and errors go to stderr. Use the exit codes in `ExitCodes`.
- Commands must work non-interactively in CI/CD pipelines: never require a prompt when input is redirected or `--non-interactive` is given.

### The Umbraco Cloud API client

The requests to the Umbraco Cloud API and their models are generated with Kiota from a copy of the API's public OpenAPI document ([ADR 0011](docs/adr/0011-generate-the-umbraco-cloud-api-client-with-kiota.md)). Don't edit the generated code in `src/Umbraco.Cli/Cloud/Api/Generated`: regenerate it (the build fails when it doesn't match the copy of the document). When the API changes, copy the new document and regenerate the client with:

```sh
dotnet msbuild src/Umbraco.Cli -t:GenerateCloudApiClient -p:CloudApiDocument=<path to Umbraco.Cloud.Project>/src/Deployment/Umbraco.Cloud.Project.Deployment.Client/swagger-public.json
```

Without `CloudApiDocument`, it regenerates the client from the copy in `src/Umbraco.Cli/Cloud/Api/umbraco-cloud-api.json`. Kiota is a local tool in [dotnet-tools.json](dotnet-tools.json), restored by the target. Then fix the compile errors in `CloudApiMapping` and `CloudApiClient`, which map the generated models to the CLI's own records (its `--output json` contract), and commit the document, the generated code and the changes together.

### Secrets

- Never generate a secret for Umbraco Cloud or write one to a file that is committed: Umbraco Cloud provisions its secrets ([ADR 0008](docs/adr/0008-umbraco-cloud-secrets-are-provisioned-by-umbraco-cloud.md)).
- Never write a secret to the output (text, JSON or `--verbose`), so it can't end up in CI/CD logs.
- Only read secrets from environment variables, never from command-line options ([ADR 0009](docs/adr/0009-secrets-are-only-read-from-environment-variables.md)), and when one is missing, fail with an error that names the variable and says how to get the value.

### Domain language and decisions

- Use the terms in [GLOSSARY.md](GLOSSARY.md) for domain concepts, in code, tests, output and documentation.
- Significant decisions are recorded as architecture decision records in [docs/adr](docs/adr). Add one when your change makes a decision that others would otherwise question, and mark the ADRs it supersedes.

## Releases

Releases are made by the maintainers. Versions are calculated by [Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning) from [version.json](version.json): releases are prepared on a `release/<version>` branch and tagged `release-<version>`. The version includes the number of commits since it was last changed (`{height}`), so every pre-release build has a higher version than the one before it (such as `0.1.1-alpha.12.g1a2b3c4`), and `dotnet tool update` installs the latest one. Change the version itself only for a new milestone, such as `0.3.0-alpha.{height}` or `1.0.0-alpha.{height}`.

To release, run the **Prepare release** workflow on `develop`, or on the release branch for its next prerelease. On `develop` it creates `release/<version>` and moves `develop` on to the next patch version (`versionIncrement` in version.json), such as `0.2.1-alpha.{height}` after `0.2.0`; a new minor or major version is a milestone, set by hand. A release branch's version has no `{height}`: the first beta is `0.2.0-beta` and the next `0.2.0-beta2`, the first release candidate `0.2.0-rc`, and *stable* gives `0.2.0`. To choose the label yourself, such as `beta1` or `rc1`, fill in *prerelease*. Builds of a release branch between two releases get the commit instead, such as `0.2.0-beta.g1a2b3c4`.

`develop` is protected, so the release workflows change it through pull requests, which need an approval like any other: merge them with a merge commit, not a squash. On `develop`, **Prepare release** opens one that moves `develop` on to the next version. Publishing a stable release runs **Merge release**, which deletes the release branch and opens one that merges it back into `develop`, keeping `develop`'s version. The `release-<version>` tags mark what was released; there is no `main` branch. To patch a release, run **Prepare patch release** on its tag: it creates `release/<major>.<minor>.<patch + 1>` from it.

The build and release pipeline runs in Umbraco's Azure DevOps ([devops/azure-pipelines.yml](devops/azure-pipelines.yml)):

- Pull requests are built and tested on Linux and Windows.
- Every build, pull requests included, makes an SBOM of the tool with `umbraco-sbom` and checks its dependencies' licences ([ADR 0020](docs/adr/0020-the-sbom-is-made-on-every-build-and-uploaded-on-release.md)). A licence that isn't allowed stops the push to MyGet and NuGet. To check before you push: `dotnet tool install --global Umbraco.Internal.Sbom`, then `umbraco-sbom src/Umbraco.Cli/Umbraco.Cli.csproj`.
- Every build of `develop` (and `v*/dev`) and `release/*` is pushed to the Umbraco pre-releases feed on MyGet.
- Publishing a GitHub release creates its `release-<version>` tag. The pipeline checks that the tag matches the version, and after an approval pushes the package to NuGet and uploads the SBOM to Dependency-Track, as project `Umbraco.Cli v<major>`. A failed upload fails the run: rerun the Track dependencies stage once it's fixed.
