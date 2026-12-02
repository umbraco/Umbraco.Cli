# `umbraco new` connects to the Umbraco Cloud project

A Cloud project only starts once its configuration has been pulled into the user secrets ([ADR 0013](0013-local-development-configuration-is-stored-in-user-secrets.md)), so after `umbraco new` a developer still had to run `umbraco cloud configuration connect`. In an interactive terminal, `umbraco new` now asks for the Umbraco Cloud project ID and CI/CD API key itself, checks them with Umbraco Cloud, and sets up the user secrets as part of creating the project, so the site runs with `dotnet run` straight away.

- **The step.** For a Cloud project, a connection step runs right after "Will it be hosted on Umbraco Cloud?" and before the Products question, so all questions still come before anything is written (`docs/command-conventions.md`): cancelling at any question writes nothing. A small service (`CloudConnector`) resolves the project ID and key and returns them, or nothing when the project isn't connected; `CloudReadiness` then sets up and pulls with that result instead of reading the environment itself.
- **`--project-id`.** A new option, the Umbraco Cloud project ID (Portal: Configuration > CI/CD Flow). It answers the project ID question, implies `--cloud` (with `--cloud false` it is a usage error), and takes precedence over `UMBRACO_CLOUD_PROJECT_ID`. A value that isn't a project ID is a usage error before any prompt. The key is still never an option (ADR 0009).
- **Interactive questions.** The project ID is `--project-id`, else `UMBRACO_CLOUD_PROJECT_ID`, else asked ("leave empty to set it up later"). The key is `UMBRACO_CLOUD_API_KEY`, else the key saved for that project ID (used without asking), else asked without echo ("leave empty to set it up later").
- **The check and the retry.** The project ID and key are checked with Umbraco Cloud (the latest deployment request `umbraco cloud configuration connect` makes). When they are rejected (401, 403 or 404), the developer is asked again (the project ID only when it was typed, with the previous answer as the default, and the key), at most three checks in total. A rejected key from the environment variable isn't asked again. Any other failure only warns.
- **Not connected.** An empty project ID or key, three rejections, a rejected environment key, an unreadable credentials file or another failure ends as if no project ID was given: no `UserSecretsId` is set, nothing is saved or pulled, `configuration` is `not-configured`, and the next steps say to run `umbraco cloud configuration connect`. This holds wherever the project ID came from. User secrets are only used for Cloud projects, so a project that isn't connected shouldn't get the ID. A failure in the Cloud step never fails the command: the project is still created, restored and built.
- **Saving the key.** A key that was typed, or one that was already saved, is saved in the CLI's credentials file (never in the repository or the user secrets), and `-o json` has `credentialsFile` with its path. A key from `UMBRACO_CLOUD_API_KEY` is never saved. The key is never printed or in `-o json`.
- **No request without prompts.** With `--non-interactive` or redirected input there is no question, no check and nothing saved, and no extra request to Umbraco Cloud: CI/CD flows are the main users of the command. `--project-id` or `UMBRACO_CLOUD_PROJECT_ID` sets the `UserSecretsId`, and with `UMBRACO_CLOUD_API_KEY` too the configuration is pulled, as before.
- **`umbraco cloud prepare`** (unregistered) keeps its environment-only behaviour: it uses the non-interactive path of the same service.

This refines ADR 0013, which said `cloud init` and `cloud prepare` never save credentials: `umbraco new` saves a key typed in an interactive run. The configuration pull, the `UserSecretsId` and what is stored where are unchanged.

## Considered Options

- **A. A shared "connect to Umbraco Cloud" step, asked with the other questions** (chosen): a small service resolves and checks the project ID and key before anything is written, and `CloudReadiness` uses its result. The questions come first, so the developer can answer them and walk away.
- **B. Ask in `CloudReadiness.SetUpUserSecretsAsync`, after the package installs**: no new service, but it breaks the rule that all prompts come before anything is written, and the developer comes back to a waiting prompt.
- **C. Run `umbraco cloud configuration connect` at the end of `umbraco new`**: reuses the existing steps, but its own project search, confirmation and output clash with those of `umbraco new`, and it would ask again for what `umbraco new` already knows.

## Consequences

- An interactive `umbraco new` for Cloud asks two more questions, and can make a request to Umbraco Cloud. That is a change for an interactive run with `UMBRACO_CLOUD_PROJECT_ID` set, where nothing was checked before: the project ID and key are now checked, and a project that isn't accepted gets no `UserSecretsId`.
- Pipelines are unchanged: without prompts the command makes no request, and a key from the environment is never saved.
- The `-o json` result has a new `credentialsFile` property (left out when no key was saved, and without Cloud).
- A developer who leaves the project ID empty, or whose key is rejected three times, gets a project without a `UserSecretsId`, and runs `umbraco cloud configuration connect` later.
