# Umbraco CLI

> **Beta:** the Umbraco CLI is currently in beta. Breaking changes to its commands, options and output may happen between beta versions.

A cross-platform command-line tool for Umbraco products and services in development and CI pipelines. Commands are grouped by product or service:

```
umbraco new
umbraco cloud configuration connect|pull
umbraco cloud environments list
umbraco cloud deployments list|status|create|swap|reject
umbraco cloud artifacts list|show|create
umbraco cloud pipelines create
umbraco deploy init
umbraco deploy schema deploy|show
```

Run a group without a command, such as `umbraco cloud deployments`, to see its commands, or add `--help` to any command.

## Installation

Requires the [.NET SDK 10](https://dotnet.microsoft.com/download) or later. The tool runs on .NET 10 when it's installed, and otherwise on the newest major installed, such as .NET 11, so a pipeline that installs only the SDK from a site's `global.json` needs no extra runtime.

```sh
dotnet tool install --global Umbraco.Cli
umbraco --help
```

To try the latest build of `develop`, install it from the Umbraco pre-releases feed on MyGet:

```sh
dotnet tool update --global Umbraco.Cli --prerelease --add-source https://www.myget.org/F/umbracoprereleases/api/v3/index.json
```

## Getting started

Create a new Umbraco project. It asks whether to create it in the current directory or a new one (`--directory`), and whether it will be hosted on Umbraco Cloud, and connects it to the Cloud project when it is:

```sh
umbraco new --name MySite
```

Connect an Umbraco Cloud project for local development. It saves the CI/CD API key from the Umbraco Cloud Portal (**Configuration > CI/CD Flow**) and pulls the project's configuration into the .NET user secrets:

```sh
umbraco cloud configuration connect --project-id <project-id>
```

Deploy to Umbraco Cloud from a pipeline: upload an artifact once, then deploy it to each environment. The pipeline sets `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_KEY` (from its secret store):

```sh
artifactId=$(umbraco cloud artifacts create --project src/MySite -o json | jq -r .artifactId)
umbraco cloud deployments create --artifact-id "$artifactId" --environment dev
umbraco cloud deployments create --artifact-id "$artifactId" --environment live
```

Results are written as text, or with `-o json`, `-o yaml`, `-o tsv` (tab-separated, with a header row, for shell scripts) or `-o none` (only the exit code). For example, the aliases of the project's environments:

```sh
umbraco cloud environments list -o tsv | tail -n +2 | cut -f2
```

## Documentation

- [Command reference](https://github.com/umbraco/Umbraco.Cli/blob/develop/docs/commands/README.md): every command and option, the output formats and the exit codes.
- [CI/CD pipeline examples](https://github.com/umbraco/Umbraco.Cli/blob/develop/docs/examples/README.md): complete GitHub Actions workflows.
- [Glossary](https://github.com/umbraco/Umbraco.Cli/blob/develop/GLOSSARY.md) and [architecture decision records](https://github.com/umbraco/Umbraco.Cli/tree/develop/docs/adr): the domain language and why the CLI works the way it does.

## Get help

Ask questions on the [Umbraco forum](https://forum.umbraco.com), and report bugs or request features in the [issues](https://github.com/umbraco/Umbraco.Cli/issues/new/choose). Never report a security issue as a GitHub issue: see [CONTRIBUTING.md](https://github.com/umbraco/Umbraco.Cli/blob/develop/CONTRIBUTING.md#reporting-issues).

## Contributing

See [CONTRIBUTING.md](https://github.com/umbraco/Umbraco.Cli/blob/develop/CONTRIBUTING.md) for how to build, test and contribute to the CLI.

## License

The Umbraco CLI is licensed under the [MIT license](https://github.com/umbraco/Umbraco.Cli/blob/develop/LICENSE).
