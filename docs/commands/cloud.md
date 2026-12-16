# Umbraco Cloud commands

`umbraco cloud` connects a repository to its Umbraco Cloud project for local development, lists, uploads and deploys to its environments, and writes a starter pipeline that deploys to them.

## Local development configuration

Umbraco Cloud provisions the configuration and secrets of a Cloud project; they are pulled down for local development, never generated locally ([ADR 0008](../adr/0008-umbraco-cloud-secrets-are-provisioned-by-umbraco-cloud.md), [ADR 0010](../adr/0010-local-development-values-are-pulled-from-umbraco-cloud.md)). Pulling them needs the project ID and CI/CD API key from the Umbraco Cloud Portal (**Configuration > CI/CD Flow**), which can't be pulled themselves. Save them once per project, which then pulls the rest into the .NET user secrets of the web project, where the site reads them when it runs in Development (F5 or `dotnet run`, with no code change):

```sh
umbraco cloud configuration connect --project-id <project-id>
```

- It asks for the CI/CD API key without echoing it, or reads it from `UMBRACO_CLOUD_API_KEY` (secrets are never options, see [ADR 0009](../adr/0009-secrets-are-only-read-from-environment-variables.md)). Without `--project-id`, the project ID is read from `UMBRACO_CLOUD_PROJECT_ID` or asked for, with the repository's (the `UserSecretsId` of its web project, else `Deploy:Project:Id` in the project's `umbraco-cloud.json`) as the default.
- Run it in the directory of the Umbraco project (or its repository, or the directory you ran `umbraco new` in), where the CLI finds the web project through its `.umbraco` file, the only project file in the current directory, the project below the repository root (or the current directory, outside a git repository) whose `UserSecretsId` is an Umbraco Cloud one, or else the only project file below it. Or point at the project with `--project` (its `.csproj`, or a directory containing it). With several project files and none of these, run it in the project's directory or use `--project`. A project found in another directory than the current one is shown for you to confirm before it's edited (with `--non-interactive`, it's taken). The project file must be inside the repository (a `.umbraco` file or symbolic link that points elsewhere is refused), and a project file that is a symbolic link isn't edited. The web project is found before anything else is asked for, and the project ID and key are checked with Umbraco Cloud before anything is saved.
- It sets `<UserSecretsId>umbraco-cloud-<project-id></UserSecretsId>` in the web project's `.csproj`. **Commit that change**: it's how the CLI finds the project in every checkout, with no options, and it gives your team the same user secrets without merge conflicts. A project created outside the CLI has no such line until someone runs `configuration connect` and commits it. Another `UserSecretsId` in the project file is replaced, and your own values in its user secrets are copied to the new ones.
- It saves the API key in the CLI's own credentials file (`credentials/<project-id>.json` in `%LOCALAPPDATA%\Umbraco.Cli` on Windows, else `$XDG_DATA_HOME/umbraco-cli` or `~/.local/share/umbraco-cli`, readable only by you on Unix), never in the user secrets, because the site must not load a key that can deploy to every environment. The file also lists the names of the keys the last pull wrote.
- It then pulls the configuration of the project's default environment into the user secrets (`--no-pull` to skip that). A failed pull only gives a warning. Only the names of the values are printed, never the values or the API key.
- Run it again to enter a new API key (after it's regenerated in the Portal) or to switch the repository to another project. With `--non-interactive` it never asks, and uses the saved key.
- The other Cloud commands (`environments list`, `deployments ...`, `artifacts ...`) use the project connected this way, found from the current directory, so they need no options; a project that isn't connected on this machine is an error that says to run this command ([ADR 0019](../adr/0019-cloud-commands-only-use-a-connected-project.md)). Variables set in the environment take precedence over the saved key (as in CI/CD pipelines). `umbraco deploy init` and `umbraco deploy schema` only read the environment.
- Run `umbraco cloud configuration pull` to update the values. It fails if the web project doesn't have the project's `UserSecretsId` (run `configuration connect`), and never edits the project file. It replaces the keys of its last pull (and names the ones it removed because Umbraco Cloud no longer has them) and keeps your own user secrets. Values you've set yourself under the same key are overwritten.
- The configuration is per environment. Without `-e`, Umbraco Cloud picks the leftmost mainline environment (usually Development), so a project without a mainline environment needs `-e`. To work against another environment, such as a flexible environment (which isn't connected for Umbraco Deploy content transfer), pull its configuration:

  ```sh
  umbraco cloud configuration pull -e <environment-alias>
  ```

  The output names the environment the values came from. The environment isn't remembered: the next `pull` without `-e` takes the default again. An alias the project doesn't have fails with a usage error.

## Umbraco Cloud deployments

These commands use the [Umbraco Cloud CI/CD API](https://docs.umbraco.com/umbraco-cloud/build-and-customize-your-solution/handle-deployments-and-environments/umbraco-cicd/umbraco-cloud-api). Get the project ID and CI/CD API key from the Umbraco Cloud Portal (**Configuration > CI/CD Flow**). The API key is a secret, so it's only read from the `UMBRACO_CLOUD_API_KEY` environment variable (in a pipeline, from its secret store), never from an option, and it's never printed. Without the variable, it's read from the CLI's credentials file saved by `umbraco cloud configuration connect` (see [Local development configuration](#local-development-configuration)):

| Option | Environment variable |
|---|---|
| `--project-id` | `UMBRACO_CLOUD_PROJECT_ID` |
| | `UMBRACO_CLOUD_API_KEY` |

The project ID is never guessed. Without `--project-id` and `UMBRACO_CLOUD_PROJECT_ID`, a command uses the project that `umbraco cloud configuration connect` set up: the web project with the fixed `UserSecretsId` (`umbraco-cloud-<project-id>`), found from the current directory, that also has a credentials file on this machine. With `artifacts create --project`, it's the published project's own connection, wherever you run the command. With `artifacts create --path`, it's the connected project of the uploaded directory when that directory is outside the current directory (`--path ../siteA`), otherwise of the current directory (`--path publish`). With `artifacts create --file`, it's found from the current directory, as a zip carries no project. Without a connected project, the command fails with a usage error that says to run `connect` (or to use `--project-id`). So on your machine, in the repository of your site, the project ID never needs to be given. A pipeline has no credentials file, so it sets both `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_KEY` (the `umbraco-cloud.json` of the repository is no longer read for the project ID, see [ADR 0019](../adr/0019-cloud-commands-only-use-a-connected-project.md)).

`umbraco cloud environments list` lists the environments of the project in promotion order (for example `dev`, `stage`, `live`, then the flexible ones), with the alias that `--environment` takes, whether a deployment can target it, and the latest artifact deployed to it through the CI/CD API. For environments with a deployment slot (artifact deployments only), the `Slot` column, next to the latest deployment, says whether it's `empty` or shows the artifact of the deployment in it and its state (`WarmingUp`, `AwaitingSwap` with when it expires, or `Swapping`), so you can see which artifact a swap puts live; with `-o json`, `deploymentSlot` also has the slot's `previewUrl`. In a pipeline, `-o json` gives the same list:

```sh
umbraco cloud environments list -o json | jq -r '.environments[] | select(.canTarget) | .alias'
```

Deploying is two steps: upload an artifact once, then deploy that artifact to each environment in turn (see [ADR 0018](../adr/0018-artifacts-are-created-once-and-deployments-only-deploy-them.md)). `artifacts create` needs exactly one source, so a pipeline never uploads whatever directory it happens to run in (see [ADR 0017](../adr/0017-uploads-and-deployments-need-an-explicit-source.md)). `deployments create` only deploys an uploaded artifact, with `--artifact-id`, and waits until the deployment completes or fails. Results are written to stdout (progress and errors to stderr), so `-o json` gives one JSON object to read the artifact ID from:

```sh
# Published output (an Artifact deployment): publishes the project, zips and uploads it
artifactId=$(umbraco cloud artifacts create --project src/MySite -o json | jq -r .artifactId)

# Source code (a Git deployment), from the repository root (which has the .umbraco file of your Umbraco Cloud repository)
artifactId=$(umbraco cloud artifacts create --path . -o json | jq -r .artifactId)

umbraco cloud deployments create --artifact-id "$artifactId" --environment dev
umbraco cloud deployments create --artifact-id "$artifactId" --environment live
```

In text output, `artifacts create` prints the artifact ID and the command to deploy it. Deploying is a separate command, so it can also run in a later pipeline job:

```sh
# BUILD_NUMBER is a placeholder for your CI's build number, for example $GITHUB_RUN_NUMBER on GitHub Actions or $(Build.BuildNumber) in Azure Pipelines
artifactId=$(umbraco cloud artifacts create --project src/MySite --version "$BUILD_NUMBER" -o json | jq -r .artifactId)
umbraco cloud deployments create --artifact-id "$artifactId" --environment stage --no-wait
umbraco cloud deployments status --wait
```

- `--project` takes a project file, or a directory with exactly one, and runs `dotnet publish` to a temporary folder (`-c`/`--configuration` sets the build configuration, `Release` by default). It zips the output, uploads it, and removes the folder. The output of `dotnet publish` is shown with `--verbose`; when it fails, the command shows the build's errors. To publish with other options, or to upload output that was built elsewhere, use `--path publish` (a folder with `Umbraco.Core.dll` at its root) or `--file` (a zip).
- A project with a `.umbraco` file is a Git deployment, which Umbraco Cloud builds from source: `--project` refuses it before building, and says to upload the source code with `--path` instead.
- The CI/CD API key and the project ID are checked before the build starts. `dotnet publish` never sees the API key.

- `deployments list` lists the deployments started through the CI/CD API, newest first (to the environment of `--environment`, when given), with the artifact each one deployed.
- `artifacts list` lists the uploaded artifacts, for example to find an earlier upload to deploy again with `--artifact-id`. Their blob URLs are left out. Both listings show 20 at a time, which is also the most `--take` allows; `--skip` pages further, and the text output says which `--skip` shows the next page.
- `artifacts show --artifact-id <id>` shows the details of one uploaded artifact: when it was uploaded, its file name, size, deployment type, version and description. Its blob URL is left out. An unknown ID, or an artifact whose upload wasn't completed, is an error.
- `deployments status` shows the latest deployment (to the environment of `--environment`, when given), including one in progress or awaiting a swap, unless you pass `--deployment-id`.
- When a command fails because of its `--environment` alias (here and in `configuration pull`), the error names the aliases the project has, or, when `deployments create` targets an environment it can't deploy to, the ones it can. The environments are only looked up after a failure, so a command that works makes no extra request.
- For a project with Git deployments, `deployments list` (in a `Changes` column), `deployments status` and `deployments create` say whether a completed deployment changed the environment, for example when it deployed a commit that was already there. Umbraco Cloud only reports this for Git deployments, so it isn't shown for artifact deployments. With `-o json`, it's `cloudRepositoryUpdated`.
- `artifacts create --path` zips a directory. The deployment type is detected like Umbraco Cloud does: `Umbraco.Core.dll` at the root means published output (all files are included), a project or solution file means source code (the files git would commit are included, so `.gitignore` is honoured). Use `--type git|artifact` to override.
- Some files are never deployed, also when git would commit them: environment files (`.env`, `.env.*`), local SQLite databases (`*.sqlite.db`), and Umbraco's logs and temporary files (`umbraco/Logs`, `umbraco/Data/TEMP`). The files left out are listed.
- A Git deployment needs the `.umbraco` file of your Umbraco Cloud repository at its root: `artifacts create --path` warns when it's missing (add the file, or deploy with `deployments create --skip-preserve-umbraco-cloud-json` to overwrite `umbraco-cloud.json` on Umbraco Cloud instead).
- Artifacts can be at most 2 GiB. A zip given with `--file` is checked before anything is uploaded, and zipping a directory stops as soon as the zip passes the limit.
- The artifact is uploaded straight to Umbraco Cloud's storage in Azure Blob Storage, not through the CI/CD API: the API gives a short-lived URL to upload it to (by default valid for 60 minutes), and checks the uploaded artifact against its MD5 checksum before it can be deployed. So a pipeline whose network only allows the CI/CD API (`api.cloud.umbraco.com`) must also allow HTTPS to the storage. The upload URL carries its own credential, so the CLI never shows it, and the CI/CD API key is never sent to the storage. A large artifact is uploaded in blocks of 8 MiB, each retried on its own after a network failure.
- `--description` and `--version` are stored with the uploaded artifact (by `artifacts create`), to tell artifacts apart, for example by build number. The result shows what Umbraco Cloud stored.
- The commit message defaults to the subject of the current git `HEAD` commit; use `--message` to set it.
- The target must be the left-most or a flexible environment, unless the Cloud project allows deploying to any target (artifact deployments always do). The same artifact can be deployed to another environment by running `deployments create --artifact-id` again with its alias:

  ```sh
  umbraco cloud deployments create --artifact-id "$artifactId" --environment dev
  umbraco cloud deployments create --artifact-id "$artifactId" --environment live
  ```
- Other options: `--no-build-and-restore`, `--skip-version-check`, `--skip-preserve-umbraco-cloud-json`, `--no-schema-extraction`, `--timeout <duration>` (default `15m`).

### Deploy without downtime

Deploy an uploaded artifact (`$artifactId`, from `artifacts create`) to the environment's deployment slot instead of production, check the site there, and then swap it into production or reject it:

```sh
umbraco cloud deployments create --artifact-id "$artifactId" --environment live --slot
# Deployment … to live: AwaitingSwap.
#   Check it at: https://…
#   Expires:     2026-11-20 14:00 (in 2h)

umbraco cloud deployments swap -e live     # or: umbraco cloud deployments reject -e live
```

- `deployments create --slot` waits until the deployment awaits a swap and exits with 0. If it completes in production instead, it wasn't checked, so the exit code is 1.
- `--max-swap-wait <duration>` sets how long the deployment may await a swap before it expires: whole minutes, from `1m` to `24h` (default `2h`). It can only be used with `--slot`. An expired deployment is rejected: production keeps running the previous one.
- `swap` shows what goes live (the deployment, its artifact and commit message, and how long ago it was deployed) and only swaps that deployment. It doesn't ask for confirmation, like `deployments create`.
- Both wait for the outcome (`--no-wait` returns once it's accepted, `--timeout` as for `deployments create`). Neither is retried. If it's stopped while waiting, the swap or reject continues on Umbraco Cloud.
- The deployment slot has the same basic authentication and IP allow-list as the site, when they're set up: the check needs the same credentials, or an allow-listed agent in a pipeline.

In a pipeline, read the deployment ID and the slot URL from `-o json`, check the site, and pass the ID to `swap` or `reject` with `--deployment-id`. It then only acts on that deployment, so nothing that wasn't checked goes live, and a re-run of the step gets the same exit code once it has been carried out:

```sh
result=$(umbraco cloud deployments create --artifact-id "$artifactId" --environment live --slot -o json)
deploymentId=$(echo "$result" | jq -r .deploymentId)
slotUrl=$(echo "$result" | jq -r .slotUrl)

if ./check-site.sh "$slotUrl"; then
  umbraco cloud deployments swap -e live --deployment-id "$deploymentId"
else
  umbraco cloud deployments reject -e live --deployment-id "$deploymentId"
fi
```

| Command | Exit code 0 | Otherwise |
|---|---|---|
| `swap` | The deployment is live (`Completed`) | 3 when it wasn't swapped and production still runs the previous deployment; 1 when the swap failed and the deployment is or may be live. The error says why and what production runs (`failureReason` in `-o json`) |
| `reject` | Production still runs the previous deployment: rejected, expired, or the swap failed before the reject | 1 when a swap was carried out before the reject, the deployment is or may be live, or (with `--no-wait`) its swap is underway |

Without `--deployment-id`, `swap` and `reject` exit with 1 when no deployment awaits a swap on the environment, or its swap is already underway.

For complete pipelines, see the [CI/CD pipeline examples](../examples/README.md).

## Starter CI/CD pipeline

`umbraco cloud pipelines create` writes a pipeline that deploys the site to its Umbraco Cloud project, fitted to the project's environments. It's a starting point: run it once, then change the file as your project grows, for example its branches, checks and approvals.

```sh
umbraco cloud pipelines create --provider github         # writes .github/workflows/umbraco-cloud.yml
umbraco cloud pipelines create --provider azure-devops   # writes azure-pipelines.yml
```

- A push to the repository's default branch (the one `origin` points at, else the current branch, else `main`) runs a build job that publishes the site and uploads it once (`artifacts create --project`), then deploys the same artifact to each mainline environment in promotion order, all the way to the last. Each deploy job is named after the environment's alias, and runs in a GitHub or Azure DevOps environment of the same name, where you add required reviewers or approvals.
- An environment with a deployment slot gets a rolling update: the pipeline deploys to the slot, runs a verification step for you to fill in with your own checks, then swaps it into production, or rejects it when a step fails or the run is cancelled.
- The environments are listed from Umbraco Cloud when the command runs, so renamed environments are used as they are. Flexible environments aren't deployed to; the file names them in a comment.
- The project ID is written into the file. The CI/CD API key is a secret of the CI system (`UMBRACO_CLOUD_API_KEY`), given only to the steps that run the CLI. The command ends by listing what to set up before the first run.
- The pipeline installs the version of the CLI that wrote it, and the .NET SDK of the repository's `global.json` or the web project's target framework.
- The web project is the one found from the current directory, as for the other Cloud commands, or the one given with `--project`. The file is written at the root of the git repository.
- An existing file is only replaced with `--force`. `--dry-run` writes the pipeline to stdout instead.
- It writes pipelines for Artifact deployments. For a project with Git deployments, see the [Git deployment example](../examples/github-actions/git-deployment.yml).
