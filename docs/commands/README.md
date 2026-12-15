# Command reference

Every command also describes itself: run `umbraco <command> --help`, or a group without a command (such as `umbraco cloud deployments`) to see its commands.

| Command | Reference |
|---|---|
| `umbraco new` | [Creating a new Umbraco project](new.md) |
| `umbraco cloud configuration connect\|pull` | [Local development configuration](cloud.md#local-development-configuration) |
| `umbraco cloud environments list`<br>`umbraco cloud artifacts list\|show\|create`<br>`umbraco cloud deployments list\|status\|create\|swap\|reject` | [Umbraco Cloud deployments](cloud.md#umbraco-cloud-deployments) and [deploying without downtime](cloud.md#deploy-without-downtime) |
| `umbraco cloud pipelines create` | [Starter CI/CD pipeline](cloud.md#starter-cicd-pipeline) |
| `umbraco deploy init` | [Umbraco Deploy configuration](deploy.md#umbraco-deploy-configuration) and [Baseline connections](deploy.md#baseline-connections) |
| `umbraco deploy schema deploy\|show` | [Umbraco Deploy schema deployments](deploy.md#umbraco-deploy-schema-deployments) |

For complete pipelines, see the [CI/CD pipeline examples](../examples/README.md).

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
