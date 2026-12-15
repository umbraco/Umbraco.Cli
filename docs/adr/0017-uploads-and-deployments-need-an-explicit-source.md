> Superseded in part by [ADR 0018](0018-artifacts-are-created-once-and-deployments-only-deploy-them.md): `deployments create` now only deploys an uploaded artifact (`--artifact-id`), and `artifacts create` also takes `--project`.
>
> Amended: `artifacts create` without a source is now reported by the command, before anything is read, zipped or sent, rather than when the command line is parsed. That way its hint can suggest the command to run when the current directory has exactly one project file: `--project`, or `--path` for a Git deployment. A source is still never chosen by default, and more than one source is still a parse error.

# Uploads and deployments need an explicit source

`umbraco cloud deployments deploy` and `umbraco cloud deployments upload` zipped the repository they ran in when no source was given and the repository had a `.umbraco` file at its root, which is how a Git deployment's source code is recognised. When the Cloud commands were restructured into `deployments create` and `artifacts create`, that default went away:

- **`deployments create`** needs exactly one of `--artifact-id`, `--file` or `--path`.
- **`artifacts create`** needs exactly one of `--file` or `--path`.
- **Checked when the command line is parsed.** No source, or more than one, is a usage error (exit code 2) before anything is read, zipped or sent: "Specify one of --artifact-id, --file or --path." or "Specify only one of …".
- **A relative `--path` or `--file`** is taken from the directory the command runs in, the same one the project ID is looked up from, so `--path .` in the repository root deploys the repository's source code.

The CLI is a pre-release, so this ships as a breaking change without a deprecation period, as in [ADR 0012](0012-split-cloud-init-into-init-and-prepare.md).

## Considered Options

- **A. An explicit source on both create commands** (chosen): the two `create` commands behave the same, and what a pipeline deploys is in the pipeline, not in where its working directory happens to be.
- **B. Keep the repository default on `artifacts create` only**: less to type for a local upload, but the two `create` commands would differ, and `artifacts create` would still upload whatever repository it runs in.
- **C. Keep both defaults**: no change for existing pipelines, but the source stays implicit, so a step run from another directory (or a repository without a `.umbraco` file) fails or uploads something other than intended.

## Consequences

- A pipeline that relied on the default adds `--path .` (run in the repository root). `docs/examples/github-actions/git-deployment.yml` shows it.
- The error for a missing source is a parse error, so it doesn't explain how to publish. The help of `--path` gives the two cases instead (source code with `--path .`, or the published output).
