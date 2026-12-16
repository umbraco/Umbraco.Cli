# Starter pipelines are fitted to the project's environments

Customers in the closed beta need a CI/CD pipeline that builds their site and deploys it to Umbraco Cloud. Writing one means reading the samples ([umbraco/Umbraco.Cloud.Samples](https://github.com/umbraco/Umbraco.Cloud.Samples)), picking one, and changing its environment names, project path and slot steps to fit the project. The CLI already knows all of that, so `umbraco cloud pipelines create --provider github|azure-devops` writes the file: `.github/workflows/umbraco-cloud.yml` or `azure-pipelines.yml` at the root of the git repository. It's a starting point that users run once and then edit, not a configurator: it asks for nothing but the CI system.

- **Generated from the project's environments.** The command lists the environments from Umbraco Cloud (one request) and writes one deploy job (GitHub) or stage (Azure DevOps) per mainline environment a deployment can target, in promotion order. Each is named after the environment's alias and runs in a CI environment of the same name. Aliases can be renamed at will, so nothing in the file assumes `dev`, `stage` or `live`. Cloud's display names aren't used. An alias is made into a valid job ID by replacing the characters the CI system doesn't allow with `_` (Azure DevOps stage names don't allow `-`), while `--environment` and the CI environment keep the alias as it is.
- **All the way to Live.** A push to `main` deploys the same artifact through every mainline environment in turn, each job needing the one before. Approvals are added in the CI system (required reviewers on the GitHub environment, approvals and checks on the Azure DevOps environment), and the command's output says so. Branches, triggers and checks are for users to change in the file.
- **One run at a time, with nothing to set up.** Within a run, each stage only starts when the one before it succeeded. Across runs, GitHub's `concurrency` group and Azure Pipelines' batched trigger (`trigger: batch: true`) make a later push wait until the running run has completed, so two runs never deploy over each other. Azure's alternative, `lockBehavior: sequential`, only works once users add an exclusive lock check to every environment by hand. Either way, a run waiting for an approval holds back later pushes until it completes.
- **A rolling update where there's a slot.** An environment with a deployment slot gets: deploy to the slot without waiting (so the deployment ID is recorded first), wait until it awaits the swap, a verification step that does nothing until users add their own checks, then swap, or reject when a step failed or the run was cancelled. There's no smoke-check script, Live URL or basic-auth variable, as none of them can be detected.
- **The CLI publishes in the build job.** The build job runs `artifacts create --project`, which publishes, zips and uploads the site ([ADR 0018](0018-artifacts-are-created-once-and-deployments-only-deploy-them.md)), and passes the artifact ID to the deploy jobs. The CI/CD API key is a secret of the CI system, given only to the steps that run the CLI, and the CLI keeps it from `dotnet publish`. The project ID isn't a secret, so it's written into the file, and the API key is the only thing to set up.
- **Artifact deployments only.** The deployment type comes from the same environments response (`deploymentType`), not from a local `.umbraco` file, so a file can't be written for the wrong type. A Git deployment project is refused with a pointer to the [Git deployment example](../examples/github-actions/git-deployment.yml): a Git pipeline needs the changes made on Umbraco Cloud pulled in before each deployment, which the CLI can't do yet. Flexible environments are left out and named in a comment.
- **Pinned.** The pipeline installs the CLI at the version that wrote the file, and warns when that version isn't on nuget.org (a pull request or `develop` build). It installs the .NET SDK of the repository's `global.json`, or of the web project's target framework, and at least .NET 10 for the CLI. Actions are pinned to major tags.
- **Files are only replaced with `--force`.** `--dry-run` writes the pipeline to stdout instead.

## Considered Options

How the build job gets the published site:

- **A. The CLI publishes it with `artifacts create --project`** (chosen): the shortest file, and it uses what ADR 0018 built for this. The key is kept from the build by the CLI rather than by a job boundary.
- **B. The samples' shape: `dotnet publish` in a job without secrets, then `artifacts create --path` in an upload job**: it matches the samples line for line and keeps the key out of the build job, but adds a job and an artifact round-trip between jobs, and leaves `--project` unused.

How far a push goes:

- **C. All the way to the last mainline environment, with approvals added in the CI system** (chosen): it matches the samples, keeps the file short, and the one thing to add (an approval before Live) is named in the output.
- **D. Stop before Live, or ask which environments to deploy to**: safer by default, but it's a configurator, which isn't wanted for a starting point.

## Consequences

- The file is a snapshot: when environments are added or renamed, users edit it or run the command again with `--force`.
- The generated files aren't run in a real pipeline by the tests. The tests compare them with reviewed copies (`tests/Umbraco.Cli.Tests/Cloud/Pipelines/Expected`), which `UMBRACO_CLI_UPDATE_EXPECTED=1` rewrites after a deliberate change. Azure Pipelines' batched trigger is taken from the Azure DevOps documentation ("Batching CI runs") and hasn't been tried in a pipeline. It covers runs started by a push, not runs queued by hand.
- `ProjectEnvironmentList` carries the project's deployment type from the environments response, without adding it to `environments list -o json`.
