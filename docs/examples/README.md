# CI/CD pipeline examples

To start a pipeline for your own site, run `umbraco cloud pipelines create` in its repository: it writes a GitHub Actions workflow or an Azure Pipelines file fitted to your project's environments (see [Starter CI/CD pipeline](../commands/cloud.md#starter-cicd-pipeline)). For more scenarios, such as baseline projects and scheduled upgrades, see [Umbraco Cloud Samples](https://github.com/umbraco/Umbraco.Cloud.Samples).

> [!NOTE]
> These examples are a starting point and haven't been validated in a real pipeline yet. They install the CLI from NuGet with `--prerelease`, which works once a beta is published.

Both examples use the secret `UMBRACO_CLOUD_API_KEY` and the project ID in `UMBRACO_CLOUD_PROJECT_ID`. The CLI reads both from the environment, so the key is never passed as an argument or written to the logs. A pipeline has no connected project, so both are required ([ADR 0019](../adr/0019-cloud-commands-only-use-a-connected-project.md)).

## GitHub Actions

| Example | Deployment type | Flow |
| --- | --- | --- |
| [`git-deployment.yml`](github-actions/git-deployment.yml) | Git (source code; Umbraco Cloud builds it) | The flow of the documented [`main-more-targets.yml` sample](https://github.com/umbraco/Umbraco.Cloud.CICDFlow.Samples/blob/main/V2/powershell/github/advanced/main-more-targets.yml): sync changes from Umbraco Cloud, then deploy `main` to the left-most environment and `flexible` to a flexible environment. |
| [`artifact-deployment.yml`](github-actions/artifact-deployment.yml) | Artifact (published output) | `artifacts create --project` publishes and uploads once, then `deployments create --artifact-id` deploys the same artifact to Development and Live, passing the artifact ID between jobs. |

`git-deployment.yml` still uses the sample's `cloud-sync.yml` workflow and its PowerShell scripts to get the changes made on Umbraco Cloud since the latest deployment, because the CLI has no command for that yet. Copy them from the samples repository (`V2/powershell/github/cloud-sync.yml` to `.github/workflows`, and `Get-LatestDeployment.ps1`, `Get-ChangesById.ps1` and `Apply-Patch.ps1` from `V2/powershell` to `.github/powershell`).
