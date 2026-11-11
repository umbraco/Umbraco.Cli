# Local development values are pulled from Umbraco Cloud into a repository-local file

**Provisional:** the Umbraco Cloud endpoint isn't available yet, and how the values are stored hasn't been settled. The endpoint path (`GET /v2/projects/{projectId}/local-development/values`), its response (`{ "values": { "NAME": "value" } }`) and the storage below are a best guess, isolated in `CloudApiClient.GetLocalDevelopmentValuesAsync`, `LocalDevelopmentValuesResponse` and `LocalEnvironmentFile`, to be aligned when the endpoint is designed.

`umbraco cloud secrets pull` fetches the configuration values and secrets a Cloud project needs for local development from Umbraco Cloud, authenticated with the project's CI/CD API key, and writes them as environment variables to `.env.umbraco` at the root of the git repository. Configuration keys are written as environment variable names (`Umbraco:CMS:...` becomes `Umbraco__CMS__...`, as .NET configuration reads environment variables). The file is added to the repository's `.gitignore` before it's written, unless git already ignores it, and deployments leave it out (it matches `.env.*`). When the CLI runs in the repository, it reads the environment variables it needs from the file too, with variables set in the process environment taking precedence, so the same commands work locally and in CI/CD pipelines.

The project ID and CI/CD API key themselves can't be pulled: they come from the Umbraco Cloud Portal, and the pull needs them. `umbraco cloud secrets init` saves them in the same `.env.umbraco` (the key is asked for without echoing it, or read from `UMBRACO_CLOUD_API_KEY`, never an option, per ADR 0009), after checking them with Umbraco Cloud, and then pulls the rest. A pull replaces the pulled values but keeps the saved project ID and API key, and never takes them from Umbraco Cloud. So every repository has its own project and key, and a developer working on several Cloud projects doesn't set them again when switching between them. Run interactively, `secrets init` asks for the key again rather than reusing the saved one, so a regenerated key can be entered; switching the file to another project drops the values pulled for the old one, and a pull refuses to write one project's values into a file saved for another. The CLI refuses to write to a `.env.umbraco` that git tracks, as `.gitignore` doesn't stop a tracked file from being committed.

`umbraco cloud init` pulls the values when `UMBRACO_CLOUD_PROJECT_ID` and `UMBRACO_CLOUD_API_KEY` are set (or saved), and otherwise says to run `umbraco cloud secrets init`. A command that needs a value that can be pulled, and doesn't find it, says to run `umbraco cloud secrets pull`.

## Considered Options

- **.NET user secrets**: scoped to the project, outside the repository and loaded by ASP.NET Core in Development, but the CLI's own commands (such as `umbraco deploy schema`) wouldn't see them as environment variables, and they need a project file rather than a repository.
- **`appsettings.Local.json`** (gitignored): read by the site with an extra configuration source, but not by the CLI, and a settings file is easy to commit by mistake in repositories that don't ignore it.
- **Keep the project ID and CI/CD API key in user or machine environment variables**: nothing on disk in the repository, but they're shared by every repository, so working on several Cloud projects means setting them again on every switch, and a stale project ID points commands at the wrong project.
- **Print the values for the user to export**: nothing stored, but the values end up in terminal scrollback and logs, which ADR 0008 rules out.

## Consequences

- The values are on disk in plain text, like user secrets; the file must never be committed, which the CLI enforces only through `.gitignore`. Outside a git repository, the file is added to the `.gitignore` next to it, so it's still ignored after `git init`, and `umbraco cloud init` adds it to the root `.gitignore` of a new project.
- The Umbraco site doesn't read `.env.umbraco` by itself. How a locally running site gets the values (a dotenv configuration provider, `launchSettings.json`, or user secrets as well) is still open.
- The CI/CD API key is on disk in plain text too. It can deploy to every environment of the project, so it's checked with Umbraco Cloud before it's saved, and the file stays out of git.
- Until the endpoint exists, `umbraco cloud secrets pull` fails with a 404, and `umbraco cloud init` and `umbraco cloud secrets init` only warn.
