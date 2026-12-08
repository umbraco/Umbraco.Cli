# Umbraco Deploy commands

`umbraco deploy` configures Umbraco Deploy in a site, and starts and follows its schema deployments.

## Umbraco Deploy configuration

`umbraco deploy init` adds the environments of a site and, for Umbraco Deploy On-Premises, ensures an ApiSecret is configured. Run it in the site's project directory (or use `--project`):

```sh
umbraco deploy init \
  --environment "Name=Local;Type=development;Url=https://localhost:44307" \
  --environment "Name=Live;Type=live;Url=https://www.example.com" \
  --current-environment Local
```

- **Umbraco Deploy On-Premises** (`Umbraco.Deploy.OnPrem`): writes `Umbraco:Deploy:Settings:ApiSecret` and `Umbraco:Deploy:Project` in `appsettings.json`.
- **Umbraco Deploy Cloud** (`Umbraco.Deploy.Cloud`): writes `Deploy:Project:Workspaces` in `umbraco-cloud.json`, and never an ApiSecret or ApiKey: Umbraco Cloud provisions them (see [ADR 0008](../adr/0008-umbraco-cloud-secrets-are-provisioned-by-umbraco-cloud.md)). Use `--project-id` to set the project ID when it isn't configured yet.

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
