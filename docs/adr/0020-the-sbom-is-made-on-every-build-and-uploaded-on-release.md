# The SBOM is made on every build and uploaded on release

The CLI's dependencies must be tracked in Dependency-Track before the closed beta. The pipeline had a stage for it that never ran: it made a CycloneDX SBOM with the `CycloneDX` tool, only for `release-*` tags, after the release to nuget.org, and needed the `sbom-configuration-live` variable group, which isn't in the "Umbraco CLI" Azure DevOps project. Its job had `continueOnError: true`, so a failed upload went unnoticed.

- **Made early, on every build.** A `Sbom` stage runs alongside `Build`, pull requests included, and publishes the SBOM as the `SBOM` artifact. `Prerelease` waits for it, so a dependency whose licence isn't allowed stops the push to MyGet and, with it, the release to nuget.org.
- **`umbraco-sbom`** (`Umbraco.Internal.Sbom`, on nuget.org) makes the SBOM and applies Umbraco's licence policy, as Umbraco's shared build templates do. It scans `src/Umbraco.Cli` only: the test projects aren't shipped. It's installed on every run, so its licence overrides are current. The CLI passes the policy without exceptions.
- **Uploaded at the end, on release tags only.** A `TrackDependencies` stage runs after `Release`, uploads the SBOM of the same run to project `Umbraco.Cli v<major>` with the release as its version, and flags it as that project's latest. Only versions customers install from nuget.org are tracked, not every MyGet pre-release.
- **A failed upload fails the run.** The package is already on nuget.org by then, so the run shows as failed and the stage is rerun once the cause is fixed.
- **Credentials.** The `sbom-configuration-live` and `sbom-configuration-dev` variable groups are created in the Umbraco CLI project by Umbraco's infrastructure configuration, which keeps the API key in step with where it's stored. Variable groups can't be shared between Azure DevOps projects, so the project has its own. `SBOM_API_URL` is the upload URL and `SBOM_API_KEY` the API key, which only the upload step gets, through its environment.
- **The group is a prerequisite for releasing.** The `TrackDependencies` stage is only part of `release-*` runs, and Azure DevOps doesn't start a run whose variable group is missing. Without `sbom-configuration-live`, a release tag's run fails before it builds, so nothing is released untracked.

## Considered Options

- **A. Copy the steps into this repository** (chosen): the pipeline doesn't depend on a private repository or a GitHub service connection with access to it, and the two short steps are easy to keep in line by hand.
- **B. Reference Umbraco's shared build templates**: fixes there reach the CLI without a change here, but it needs a GitHub service connection in the Umbraco CLI project that can read that private repository, and its upload step reads `DT_BASE_URL`/`DT_API_KEY`, which the `sbom-configuration-*` groups don't have.
- **C. Keep CycloneDX after the release**: no new tool, but no licence check, and a licence problem is only found once the package is public.

## Consequences

- A dependency with a licence that isn't allowed fails pull request builds. Add an exception with `--allow-package` in `devops/stages/generate-sbom.yaml` only after it's been agreed.
- Changes to `umbraco-sbom`'s options or exit codes, or to how Umbraco's shared build templates upload, aren't picked up automatically: compare with their SBOM steps now and then.
- A release whose upload fails has a package on nuget.org without a tracked SBOM until the stage is rerun.
