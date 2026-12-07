> Superseded in part by [ADR 0019](0019-cloud-commands-only-use-a-connected-project.md): the project ID is no longer looked up from `--config` or the repository's `umbraco-cloud.json`, and `artifacts create --project` uses the published project's own connection.

# Artifacts are created once, and deployments only deploy them

`umbraco cloud deployments create` could upload and deploy in one step (`--file` or `--path`), and an Artifact deployment still needed `dotnet publish` before the CLI ran. A pipeline that deploys to Development and then Live naturally wrote `deployments create --path publish -e dev` and `deployments create --path publish -e live`: two uploads of the same build. The commands are now shaped so that an artifact is uploaded once and the same artifact is deployed to each environment in turn:

```sh
umbraco cloud artifacts create --project src/MySite
umbraco cloud deployments create --artifact-id {id} --environment dev
umbraco cloud deployments create --artifact-id {id} --environment live
```

- **`--project <csproj|dir>` is a fourth source of `artifacts create`**, next to `--file` and `--path`. It takes a project file, or a directory with exactly one, relative to the directory the command runs in, like `--path`. `artifacts create` still needs exactly one of the three ([ADR 0017](0017-uploads-and-deployments-need-an-explicit-source.md)), checked when the command line is parsed.
- **It publishes, zips and uploads.** The CLI runs `dotnet publish <project> --configuration <configuration> --output <temporary folder>/publish --nologo` in the project's directory (so a `global.json` that pins the SDK applies), zips the output as an Artifact deployment, uploads it as for `--path` ([ADR 0014](0014-upload-artifacts-straight-to-storage-with-the-azure-storage-sdk.md)) and prints the artifact ID. There is no runtime identifier, self-contained publish or MSBuild property: the output is the framework-dependent publish that Umbraco Cloud runs. `--configuration` (`-c`, default `Release`) is the only build option, and only with `--project`; for anything else, publish yourself and use `--path`. `--type` can't be used with `--project`, as a published site is always an Artifact deployment.
- **The temporary folder is always removed.** It is deleted as soon as the zip exists, and also after a failed publish, a failed or oversized zip, and Ctrl+C. Its `appsettings*.json` files can hold values that shouldn't stay in a temporary folder on a shared build agent. A folder that can't be deleted is a warning, not an error. `dotnet publish`'s output is shown with `--verbose`; a failed publish fails the command with MSBuild's error lines.
- **A project with a `.umbraco` file is refused before it is built.** `.umbraco` only exists for Git deployments ([ADR 0012](0012-split-cloud-init-into-init-and-prepare.md)), whose source code Umbraco Cloud builds, so `--project` is a usage error that points to `--path` with the repository root. This is a judgement: nothing documents whether Umbraco Cloud refuses published output on a Git project (`DeploymentTypeMismatch` is only documented for the other direction), and a local check fails in seconds instead of after a build and an upload.
- **The credentials are resolved before anything is built**, so a missing API key or project ID fails in seconds. The project ID comes from the same places as in `deployments create`: `--project-id`, `UMBRACO_CLOUD_PROJECT_ID`, `--config`, then the repository search from the current directory. There is no lookup from the `UserSecretsId` of the `--project` file, and `--path`'s fallback to the `umbraco-cloud.json` in the uploaded directory doesn't apply. With one lookup for both commands, the artifact and the deployment that follows it always go to the same project. A repository with several Cloud projects needs `--project-id` or `UMBRACO_CLOUD_PROJECT_ID` for both.
- **The API key stays out of child processes.** `ProcessRunner` removes `UMBRACO_CLOUD_API_KEY` from the environment of every process it starts (`dotnet` and `git`), as MSBuild targets from any NuGet package could otherwise read it during the build. `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_URL` are passed on.
- **`deployments create` only deploys an uploaded artifact.** `--artifact-id` is required, and `--file`, `--path`, `--type`, `--description` and `--version` are removed from it (they stay on `artifacts create`). They are unknown options (exit code 2) with no "moved to" hint. The description and version are stored with the artifact, so they are given when it is uploaded. The error for an environment alias that doesn't fit no longer suggests retrying with `--artifact-id`, as nothing is uploaded by then.
- **`artifacts create` points to the next step.** Its text output (not `-o json`) ends with `Deploy it with: umbraco cloud deployments create --artifact-id {id} --environment <alias>`, and the help of `--artifact-id` says where the ID comes from.

The CLI is a pre-release, so this ships as a breaking change without a deprecation period or aliases, as in [ADR 0012](0012-split-cloud-init-into-init-and-prepare.md) and ADR 0017.

## Considered Options

Where publishing goes:

- **A. `--project` as a fourth explicit source of `artifacts create`** (chosen): it keeps ADR 0017's "exactly one source" rule, and `umbraco deploy init --project` already uses the name for a project file or its directory.
- **B. Publish when no source is given in an Artifact project**: less to type, but it reverses the explicit source of ADR 0017 a day after it was agreed, and needs guessing from the `.umbraco` file to tell Git and Artifact projects apart.
- **C. A separate verb, such as `artifacts publish`**: clear, but a second command that ends in the same upload.

Whether `deployments create` keeps uploading:

- **D. Deploy only an uploaded artifact** (chosen): the two steps are the point, upload once and deploy to each environment. A pipeline that deploys to one environment pays one extra line.
- **E. Keep `--file` and `--path` on `deployments create`**: one step for a single environment, but it invites one upload per environment, which is what this change steers away from.

Both changes are made together, so there is never a release where `artifacts create` publishes but `deployments create` still uploads, and the documentation is rewritten once.

## Consequences

- A pipeline that ran `deployments create --path …` or `--file …` runs `artifacts create` first and passes its artifact ID to `deployments create --artifact-id`, for example with `-o json` and `jq -r .artifactId`. `docs/examples/github-actions` shows both deployment types, and `umbraco new` prints the two commands.
- A pipeline that deploys to several environments uploads once. The upload is what `--description` and `--version` describe, so they are no longer given to `deployments create`.
- An Artifact deployment no longer needs a `dotnet publish` step before the CLI. A build that needs another runtime, a self-contained publish or MSBuild properties publishes itself and uploads with `--path`.
- ADR 0017's source rule for `deployments create` is replaced: it takes only `--artifact-id`.
- `ProcessRunner` can report a child process's output line by line (for `--verbose`), and still returns all of it, so `git ls-files -z` output isn't split on line breaks.
- The missing-`.umbraco` check for a Git deployment is now only the warning of `artifacts create`. It used to fail `deployments create --path` without `--skip-preserve-umbraco-cloud-json`, but the upload can't know the options of the deployment that follows. The warning's hint names `umbraco cloud deployments create --skip-preserve-umbraco-cloud-json`.
- The manual check is a run against a Cloud test project: `artifacts create --project …`, then `deployments create --artifact-id … --environment {alias}`.
