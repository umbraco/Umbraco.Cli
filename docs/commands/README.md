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

Results are written to stdout in the format of `-o/--output`; progress and diagnostics go to stderr. Live progress is shown in interactive terminals and replaced by plain lines when stderr is redirected, in CI, or with `--no-progress`. `--verbose` adds HTTP requests and error details, and lists the files `umbraco new` wrote. Short options take their value as a separate token or after `=` or `:` (`-o json`, `-o=json`), never attached (`-ojson`), and response files (`@file`) aren't supported.

| Format | Result on stdout |
|---|---|
| `text` (the default) | For people: sentences and tables, which may change between versions. |
| `json` | One JSON object. Its property names are a contract: values that aren't set are left out. |
| `yaml` (or `yml`) | The JSON object as YAML: the same keys, in the same order. Like JSON, it is ASCII: other characters are escaped (`"S\u00F8g"`). |
| `tsv` | Tab-separated values for shell scripts: a header row with the JSON property names, then one row per item for `environments list`, `deployments list` and `artifacts list`, and one row for every other command. The columns are the JSON object's properties in its order, without nested objects and lists (such as `deploymentSlot` or `deploymentStatusMessages`); a value that isn't set is an empty field, so the columns always line up. Control characters in a value (tabs, line breaks, escape sequences) become spaces. An empty list writes the header only. When `deployments list` or `artifacts list` has more items than it shows, stderr says which `--skip` gets the next page. Values are written as they are, so on Windows, characters outside the console's code page may be replaced; use `-o json` or `-o yaml` when values can have them. |
| `none` | Nothing. Progress, warnings and errors still go to stderr, and the exit code is the same, so a step can rely on the exit code alone. |

YAML and TSV lines end in a line feed on every OS. For example, the aliases of the environments a deployment can target:

```sh
umbraco cloud environments list -o tsv | awk -F'\t' 'NR > 1 && $6 == "true" { print $2 }'
```

| Exit code | Meaning |
|---|---|
| 0 | Success |
| 1 | Error |
| 2 | Invalid usage |
| 3 | The deployment or schema deployment failed |
| 4 | Timed out waiting (the deployment or schema deployment continues) |
| 5 | Umbraco Cloud or Umbraco Deploy rejected the credentials |
| 130 | Cancelled (a started deployment or schema deployment continues) |
