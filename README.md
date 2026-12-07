# Umbraco CLI

A cross-platform command-line tool for Umbraco products and services in development and CI pipelines. Commands are grouped by product or service:

```
umbraco new
umbraco cloud configuration connect|pull
umbraco cloud environments list
umbraco cloud deployments list|status|create|swap|reject
umbraco cloud artifacts list|show|create
umbraco deploy init
umbraco deploy schema deploy|show
```

Run a group without a command, such as `umbraco cloud deployments`, to see its commands.

## Installation

Requires the [.NET SDK 10](https://dotnet.microsoft.com/download) or later.

```sh
dotnet tool install --global Umbraco.Cli
umbraco --help
```

To try the latest build of `develop`, install it from the Umbraco pre-releases feed on MyGet:

```sh
dotnet tool update --global Umbraco.Cli --prerelease --add-source https://www.myget.org/F/umbracoprereleases/api/v3/index.json
```

## Creating a new Umbraco project

`umbraco new` creates a new Umbraco project in the current directory: `src/<name>`, central package management, `.gitignore` files and a solution file. For Umbraco Cloud (`--cloud`), it also lays the project out like a new Cloud project and adds the Umbraco Cloud packages (`Umbraco.Cloud.Cms`, `Umbraco.Cloud.StorageProviders.AzureBlob` and `Umbraco.Deploy.Cloud`) and Umbraco Forms (`Umbraco.Forms` and `Umbraco.Forms.Deploy`) with versions compatible with its Umbraco CMS version. Create and enter an empty directory first:

```sh
mkdir MySite && cd MySite
umbraco new --name MySite --version lts --add forms -- --development-database-type SQLite
umbraco new --name MySite --cloud --deployment-type git
umbraco new --name MySite --project-id <project-id>
```

It refuses to run in a directory that already contains a project file, or files it would create.

- `--name`: the name of the new Umbraco project (prompted for in an interactive terminal).
- `--cloud`: whether the project is hosted on Umbraco Cloud. In an interactive terminal it asks "Will it be hosted on Umbraco Cloud?" (default yes); `--cloud` (or `--cloud true`) answers yes and `--cloud false` no. Without prompts (`--non-interactive`, or redirected input), the default is no.
- `--deployment-type`: `artifact` (default) for published output, or `git` for source code, which also writes the `.umbraco` file Umbraco Cloud builds from and the Cloud `README.md`. It implies `--cloud`, and is a usage error with `--cloud false`.
- `--project-id`: the Umbraco Cloud project ID, from the Umbraco Cloud Portal (**Configuration > CI/CD Flow**). It implies `--cloud`, and is a usage error with `--cloud false` or when it isn't a project ID. It takes precedence over `UMBRACO_CLOUD_PROJECT_ID`.
- `.gitignore`: the .NET one (`dotnet new gitignore`) at the repository root, and the template's Umbraco-specific one in the project; `--exclude-gitignore` creates neither.
- `--development-mode`: `ide` (default: Production runtime mode, with models as source code, suited to deploying published output) or `backoffice` (as a new Cloud project).
- `--version`: `latest` (default), `lts`, `rc`, `beta`, `next`, a major (`17`), a major.minor (`17.2`) or an exact version. It warns about versions that only receive security fixes and refuses end-of-life versions (unless `--allow-end-of-life`).
- `--add <product>`: add a Product (`deploy` or `forms`, repeatable), or `--add none` for no Products (and no Product prompt). Packages that are already referenced are never changed. With both Products, `Umbraco.Forms.Deploy` is added too.
- Umbraco Deploy and Umbraco Forms come with Umbraco Cloud: a Cloud project always gets `Umbraco.Deploy.Cloud` (with Deploy's no-nodes page and `.gitignore` rules), `Umbraco.Forms` and `Umbraco.Forms.Deploy`, so it isn't asked which Products to add (`--add deploy`, `--add forms` and `--add none` change nothing).
- Without Cloud, a Product is only added when chosen at the prompt or with `--add`. Deploy is then Umbraco Deploy On-Premises (`Umbraco.Deploy.OnPrem`), with the same no-nodes page and `.gitignore` rules; run `umbraco deploy init` afterwards to set its ApiSecret and environments (see below).
- Options for `dotnet new umbraco` must come after `--` (for example `-- --development-database-type SQLite`); only the tokens after `--` are passed on, and an unknown option before `--` is a usage error that doesn't repeat its value. `-n`/`--name` and `-o`/`--output` can't be passed there: use `--name`, and run the command in the directory to create the project in. The Umbraco.Templates version is installed in the CLI's own template store, so your installed templates don't change.
- The CLI writes no licence settings and no `umbraco-cloud.json`: Umbraco Cloud supplies the licences and the Umbraco ID values through its configuration, which `umbraco cloud configuration pull` pulls for local development (see below). It never writes secrets for Umbraco Cloud either: Umbraco Cloud provisions them (see [ADR 0008](docs/adr/0008-umbraco-cloud-secrets-are-provisioned-by-umbraco-cloud.md)). Without Umbraco Cloud, Umbraco Forms runs without a licence locally; a site on a public domain needs a Forms licence (see [the licensing model](https://docs.umbraco.com/umbraco-forms/installation/the-licensing-model)). The same goes for Umbraco Deploy On-Premises: it runs without a licence locally, and a site on a public domain needs a Deploy licence.
- It restores and builds the project afterwards (`--no-build` to skip the build).
- For an Umbraco Cloud project in an interactive terminal, it connects to the Umbraco Cloud project before anything is written (see [ADR 0016](docs/adr/0016-umbraco-new-connects-to-the-cloud-project.md)), right after the Cloud question and before the Products question. The project ID is `--project-id`, else `UMBRACO_CLOUD_PROJECT_ID`, else asked ("leave empty to set it up later"). The CI/CD API key is `UMBRACO_CLOUD_API_KEY`, else the key already saved for that project, else asked ("leave empty to set it up later"; it's never an option, and never printed). The project ID and key are checked with Umbraco Cloud; when they aren't accepted, they are asked again, three checks at most. Connected, it sets the project's `UserSecretsId` to `umbraco-cloud-<project-id>` (commit the project file), pulls the local development configuration into those user secrets (see below), as `umbraco cloud configuration connect` does, and saves a typed key in the CLI's credentials file (`credentialsFile` in the `-o json` result, which a reused saved key sets too; a key from `UMBRACO_CLOUD_API_KEY` is never saved).
- When it isn't connected (an empty project ID or key, a project ID and key that aren't accepted after three checks, a rejected `UMBRACO_CLOUD_API_KEY` (checked once), an unreadable credentials file, an invalid `UMBRACO_CLOUD_PROJECT_ID`, or another failure such as Umbraco Cloud not being reachable), the project is still created, restored and built, with a warning but no `UserSecretsId`, nothing saved and nothing pulled; the next steps say to run `umbraco cloud configuration connect --project ...`. Do this before you run the site locally: the Umbraco ID values come from the configuration, so without it the site runs but you can't log in to the backoffice. A failed pull, or a project file whose `UserSecretsId` can't be set, only gives a warning too. For a project that isn't for Umbraco Cloud, a set `UMBRACO_CLOUD_PROJECT_ID` is ignored, with a warning.
- Without prompts (`--non-interactive`, or redirected input) it asks nothing and makes no request to Umbraco Cloud: `--project-id` (or `UMBRACO_CLOUD_PROJECT_ID`) sets the `UserSecretsId`, and with `UMBRACO_CLOUD_API_KEY` too the configuration is pulled. Nothing is saved, so without the key, or when the pull fails, the next steps say to run `umbraco cloud configuration connect --project ...`, which saves the key and pulls.
- For an Umbraco Cloud project, run the project locally once before publishing it, so Umbraco installs and Umbraco Deploy writes the schema (`umbraco/Deploy/Revision`) that is deployed, and then optionally run `umbraco deploy init` to configure the environments to transfer content between.
- The result with `-o json` has a `cloud` property that says whether the project is for Umbraco Cloud, and a `credentialsFile` property with the credentials file the key was saved in when it was.

The conventions the commands follow are in [docs/command-conventions.md](docs/command-conventions.md).

## Local development configuration

Umbraco Cloud provisions the configuration and secrets of a Cloud project; they are pulled down for local development, never generated locally ([ADR 0008](docs/adr/0008-umbraco-cloud-secrets-are-provisioned-by-umbraco-cloud.md), [ADR 0010](docs/adr/0010-local-development-values-are-pulled-from-umbraco-cloud.md)). Pulling them needs the project ID and CI/CD API key from the Umbraco Cloud Portal (**Configuration > CI/CD Flow**), which can't be pulled themselves. Save them once per project, which then pulls the rest into the .NET user secrets of the web project, where the site reads them when it runs in Development (F5 or `dotnet run`, with no code change):

```sh
umbraco cloud configuration connect --project-id <project-id>
```

- It asks for the CI/CD API key without echoing it, or reads it from `UMBRACO_CLOUD_API_KEY` (secrets are never options, see [ADR 0009](docs/adr/0009-secrets-are-only-read-from-environment-variables.md)). Without `--project-id`, the project ID is read from `UMBRACO_CLOUD_PROJECT_ID` or asked for, with the repository's (the `UserSecretsId` of its web project, else `Deploy:Project:Id` in the project's `umbraco-cloud.json`) as the default.
- Run it in the directory of the Umbraco project (or its repository, or the directory you ran `umbraco new` in), where the CLI finds the web project through its `.umbraco` file, the only project file in the current directory, the project below the repository root (or the current directory, outside a git repository) whose `UserSecretsId` is an Umbraco Cloud one, or else the only project file below it. Or point at the project with `--project` (its `.csproj`, or a directory containing it). With several project files and none of these, run it in the project's directory or use `--project`. A project found in another directory than the current one is shown for you to confirm before it's edited (with `--non-interactive`, it's taken). The project file must be inside the repository (a `.umbraco` file or symbolic link that points elsewhere is refused), and a project file that is a symbolic link isn't edited. The web project is found before anything else is asked for, and the project ID and key are checked with Umbraco Cloud before anything is saved.
- It sets `<UserSecretsId>umbraco-cloud-<project-id></UserSecretsId>` in the web project's `.csproj`. **Commit that change**: it's how the CLI finds the project in every checkout, with no options, and it gives your team the same user secrets without merge conflicts. A project created outside the CLI has no such line until someone runs `configuration connect` and commits it. Another `UserSecretsId` in the project file is replaced, and your own values in its user secrets are copied to the new ones.
- It saves the API key in the CLI's own credentials file (`credentials/<project-id>.json` in `%LOCALAPPDATA%\Umbraco.Cli` on Windows, else `$XDG_DATA_HOME/umbraco-cli` or `~/.local/share/umbraco-cli`, readable only by you on Unix), never in the user secrets, because the site must not load a key that can deploy to every environment. The file also lists the names of the keys the last pull wrote.
- It then pulls the configuration of the project's default environment into the user secrets (`--no-pull` to skip that). A failed pull only gives a warning. Only the names of the values are printed, never the values or the API key.
- Run it again to enter a new API key (after it's regenerated in the Portal) or to switch the repository to another project. With `--non-interactive` it never asks, and uses the saved key.
- The other Cloud commands (`environments list`, `deployments ...`, `artifacts ...`) use the project connected this way, found from the current directory, so they need no options; a project that isn't connected on this machine is an error that says to run this command ([ADR 0019](docs/adr/0019-cloud-commands-only-use-a-connected-project.md)). Variables set in the environment take precedence over the saved key (as in CI/CD pipelines). `umbraco deploy init` and `umbraco deploy schema` only read the environment.
- Run `umbraco cloud configuration pull` to update the values. It fails if the web project doesn't have the project's `UserSecretsId` (run `configuration connect`), and never edits the project file. It replaces the keys of its last pull (and names the ones it removed because Umbraco Cloud no longer has them) and keeps your own user secrets. Values you've set yourself under the same key are overwritten.
- The configuration is per environment. Without `-e`, Umbraco Cloud picks the leftmost mainline environment (usually Development), so a project without a mainline environment needs `-e`. To work against another environment, such as a flexible environment (which isn't connected for Umbraco Deploy content transfer), pull its configuration:

  ```sh
  umbraco cloud configuration pull -e <environment-alias>
  ```

  The output names the environment the values came from. The environment isn't remembered: the next `pull` without `-e` takes the default again. An alias the project doesn't have fails with a usage error.

## Umbraco Cloud deployments

These commands use the [Umbraco Cloud CI/CD API](https://docs.umbraco.com/umbraco-cloud/build-and-customize-your-solution/handle-deployments-and-environments/umbraco-cicd/umbraco-cloud-api). Get the project ID and CI/CD API key from the Umbraco Cloud Portal (**Configuration > CI/CD Flow**). The API key is a secret, so it's only read from the `UMBRACO_CLOUD_API_KEY` environment variable (in a pipeline, from its secret store), never from an option, and it's never printed. Without the variable, it's read from the CLI's credentials file saved by `umbraco cloud configuration connect` (see above):

| Option | Environment variable |
|---|---|
| `--project-id` | `UMBRACO_CLOUD_PROJECT_ID` |
| | `UMBRACO_CLOUD_API_KEY` |

The project ID is never guessed. Without `--project-id` and `UMBRACO_CLOUD_PROJECT_ID`, a command uses the project that `umbraco cloud configuration connect` set up: the web project with the fixed `UserSecretsId` (`umbraco-cloud-<project-id>`), found from the current directory, that also has a credentials file on this machine. With `artifacts create --project`, it's the published project's own connection, wherever you run the command. With `artifacts create --path`, it's the connected project of the uploaded directory when that directory is outside the current directory (`--path ../siteA`), otherwise of the current directory (`--path publish`). With `artifacts create --file`, it's found from the current directory, as a zip carries no project. Without a connected project, the command fails with a usage error that says to run `connect` (or to use `--project-id`). So on your machine, in the repository of your site, the project ID never needs to be given. A pipeline has no credentials file, so it sets both `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_KEY` (the `umbraco-cloud.json` of the repository is no longer read for the project ID, see [ADR 0019](docs/adr/0019-cloud-commands-only-use-a-connected-project.md)).

`umbraco cloud environments list` lists the environments of the project in promotion order (for example `dev`, `stage`, `live`, then the flexible ones), with the alias that `--environment` takes, whether a deployment can target it, and the latest artifact deployed to it through the CI/CD API. For environments with a deployment slot (artifact deployments only), the `Slot` column, next to the latest deployment, says whether it's `empty` or shows the artifact of the deployment in it and its state (`WarmingUp`, `AwaitingSwap` with when it expires, or `Swapping`), so you can see which artifact a swap puts live; with `-o json`, `deploymentSlot` also has the slot's `previewUrl`. In a pipeline, `-o json` gives the same list:

```sh
umbraco cloud environments list -o json | jq -r '.environments[] | select(.canTarget) | .alias'
```

Deploying is two steps: upload an artifact once, then deploy that artifact to each environment in turn (see [ADR 0018](docs/adr/0018-artifacts-are-created-once-and-deployments-only-deploy-them.md)). `artifacts create` needs exactly one source, so a pipeline never uploads whatever directory it happens to run in (see [ADR 0017](docs/adr/0017-uploads-and-deployments-need-an-explicit-source.md)). `deployments create` only deploys an uploaded artifact, with `--artifact-id`, and waits until the deployment completes or fails. Results are written to stdout (progress and errors to stderr), so `-o json` gives one JSON object to read the artifact ID from:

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

For complete pipelines, see the [CI/CD pipeline examples](docs/examples/README.md).

## Umbraco Deploy configuration

`umbraco deploy init` adds the environments of a site and, for Umbraco Deploy On-Premises, ensures an ApiSecret is configured. Run it in the site's project directory (or use `--project`):

```sh
umbraco deploy init \
  --environment "Name=Local;Type=development;Url=https://localhost:44307" \
  --environment "Name=Live;Type=live;Url=https://www.example.com" \
  --current-environment Local
```

- **Umbraco Deploy On-Premises** (`Umbraco.Deploy.OnPrem`): writes `Umbraco:Deploy:Settings:ApiSecret` and `Umbraco:Deploy:Project` in `appsettings.json`.
- **Umbraco Deploy Cloud** (`Umbraco.Deploy.Cloud`): writes `Deploy:Project:Workspaces` in `umbraco-cloud.json`, and never an ApiSecret or ApiKey: Umbraco Cloud provisions them (see [ADR 0008](docs/adr/0008-umbraco-cloud-secrets-are-provisioned-by-umbraco-cloud.md)). Use `--project-id` to set the project ID when it isn't configured yet.

The package is detected with `dotnet package list`. On-Premises, a valid existing ApiSecret is kept (use `--rotate-secret` to replace it) and a newly generated one is written to `appsettings.json`: every environment must be configured with the same value. Generated secrets are never printed (also not with `-o json`), so they can't end up in CI/CD logs; read them from the settings file. `--environment` replaces the configured list, keeping the IDs of environments with the same name. Comments and formatting of the settings file are preserved. Use `--dry-run` to see the changes without writing them.

### Baseline connections

A Child project restores content from its Baseline project with a Baseline secret of its own, separate from the ApiSecret of either project. On Umbraco Deploy On-Premises, `deploy init` configures both sides of a Baseline connection; Umbraco Cloud provisions these settings itself, so for Umbraco Deploy Cloud the options are refused and `deploy init` only reports what is configured (`Deploy:Settings:BaselineUrl` or the obsolete `Deploy:Project:Upstream`, `BaselineApiSecret` and the number of `ChildApiSecrets`).

On the Baseline project (its Live environment), generate a secret for a Child project (it's written to `ChildApiSecrets:<name>` in `appsettings.json`, not printed):

```sh
umbraco deploy init --child-secret customer-a
```

On the Child project, set the Baseline project's URL and the secret:

```sh
UMBRACO_DEPLOY_BASELINE_SECRET="<the child secret>" umbraco deploy init --baseline-url https://baseline.example.com
```

| Option | Applies to | Meaning |
|---|---|---|
| `--baseline-url <url>` | Child project | Sets `BaselineUrl`, the absolute HTTPS URL of the Baseline project's Live environment (HTTP only for localhost, and without a user name or password) |
| `UMBRACO_DEPLOY_BASELINE_SECRET` (environment variable) | Child project | Sets `BaselineApiSecret` (Base64, at least 64 bytes). Only used with `--baseline-url` or a configured `BaselineUrl` (On-Premises) |
| `--rotate-baseline-secret` | Child project | Generates a new `BaselineApiSecret`, to be added to `ChildApiSecrets` on the Baseline project |
| `--remove-baseline` | Child project | Removes `BaselineUrl` and `BaselineApiSecret` (cannot be combined with the other Child project options) |
| `--child-secret <name>` | Baseline project | Generates `ChildApiSecrets:<name>`, to be set as `BaselineApiSecret` on the Child project. A valid existing entry is kept |
| `--remove-child-secret <name>` | Baseline project | Removes that `ChildApiSecrets` entry |

- A secret is never generated without `--rotate-baseline-secret` or `--child-secret`, and a newly generated one is only written to `appsettings.json`, never printed.
- `--child-secret` stores the secret in the Baseline project's `appsettings.json`, so don't commit that file to a repository that Child projects are created from: set the secret as the environment variable `Umbraco__Deploy__Settings__ChildApiSecrets__<name>` on the Baseline project's Live environment instead (`deploy init` warns about this).
- To rotate a child secret without downtime, add `<name>-1` with `--child-secret`, set it on the Child project, then remove `<name>` with `--remove-child-secret`.
- A Baseline secret without a `BaselineUrl` only gets a warning: it is only used for calls to the Baseline project.
- Baseline connections need Umbraco.Deploy.OnPrem 17.4.0 or later (17.x) or 18.2.0 or later (18.x); with an older version the settings are ignored, which `deploy init` warns about.
- `deploy schema deploy` is unaffected: it is still signed with the project's ApiSecret.

## Umbraco Deploy schema deployments

`umbraco deploy schema deploy` makes an Environment update its schema from the deployed Umbraco Deploy schema files and waits until it completes or fails, as `TriggerDeploy.ps1` does in Umbraco Deploy's CI/CD pipelines. Run it after deploying the Umbraco project, with the Environment's name and the `appsettings.json` or `umbraco-cloud.json` to read the Environment's URL and the ApiSecret from, or the folder containing them (an Umbraco project or its published output):

```sh
umbraco deploy schema deploy --config publish --environment Live
```

Or give the URL directly, with the ApiSecret in the `UMBRACO_DEPLOY_API_SECRET` environment variable (secrets are never options):

```sh
UMBRACO_DEPLOY_API_SECRET="$DEPLOY_API_SECRET" umbraco deploy schema deploy --url https://www.example.com --reason "Release 42"
umbraco deploy schema show --url https://www.example.com --wait   # the current schema deployment
```

| Option | Environment variable | Meaning |
|---|---|---|
| `--environment`, `-e` | | The Environment's name in the Umbraco Deploy configuration (`Workspaces`) in `--config` (default: the only configured Environment, when there's one) |
| `--url` | | The Environment's URL, instead of `--environment` |
| `--config` | | The `appsettings.json` or `umbraco-cloud.json`, or the folder containing them (default: the current directory when it has them, else the Umbraco project with an `umbraco-cloud.json` in the git repository) |
| | `UMBRACO_DEPLOY_API_SECRET` | The ApiSecret (default: the one in `--config`) |
| | `UMBRACO_DEPLOY_API_KEY` | The obsolete ApiKey, instead of an ApiSecret |

- The requests are signed with the ApiSecret, so it must be the one the Environment uses, and the clocks of both machines must agree within 20 minutes.
- Umbraco Deploy only keeps the status in memory: when it stays unknown for a minute (the site restarted, or another Umbraco Deploy operation was running), the schema deployment is started once more.
- Other options: `--reason` (logged by Umbraco Deploy), `--no-wait`, `--timeout` (default 15m); `show [<task-id>]` with `--wait`.

## Output and exit codes

Results are written to stdout (`-o text`, the default, or `-o json`); progress and diagnostics go to stderr. Live progress is shown in interactive terminals and replaced by plain lines when stderr is redirected, in CI, or with `--no-progress`. `--verbose` adds HTTP requests and error details, and lists the files `umbraco new` wrote. Short options take their value as a separate token or after `=` or `:` (`-o json`, `-o=json`), never attached (`-ojson`), and response files (`@file`) aren't supported.

| Exit code | Meaning |
|---|---|
| 0 | Success |
| 1 | Error |
| 2 | Invalid usage |
| 3 | The deployment or schema deployment failed |
| 4 | Timed out waiting (the deployment or schema deployment continues) |
| 5 | Umbraco Cloud or Umbraco Deploy rejected the credentials |
| 130 | Cancelled (a started deployment or schema deployment continues) |

## Development

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to report issues and contribute.

```sh
dotnet build
dotnet test --filter "TestCategory!=Integration&TestCategory!=Smoke"   # unit tests
dotnet test --filter "TestCategory=Integration"                        # runs real git and dotnet
dotnet run --project src/Umbraco.Cli -- --help
```

Commands for a product or service go in a top-level command group named after it (such as `cloud` or `deploy`), with the same name as a tag in `PackageTags` (`Directory.Build.props`); a test checks this. The Umbraco Cloud smoke tests (`TestCategory=Smoke`) only run when `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_KEY` are set. See [GLOSSARY.md](GLOSSARY.md) for the domain language and [docs/adr](docs/adr) for architecture decisions.
