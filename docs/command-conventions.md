# Command conventions

How commands in the Umbraco CLI are named, what options they take, and how they behave. Follow these when you add a command, and update this document when a convention changes. The reasons for some of them are in the ADRs linked below.

## Names

These are the target conventions. The `umbraco deploy` commands don't follow them all yet; they are being aligned in #74435.

- **Command groups are plural nouns** (`environments`, `deployments`, `artifacts`). A group without a subcommand shows its help and exits with code 0; data comes from a verb such as `list`. So exit code 0 from a group only means its help was shown: a script that builds the subcommand from a variable must quote it (`umbraco cloud deployments "$ACTION"`), as an unset, unquoted variable leaves just the group, which succeeds without doing anything. A quoted empty value isn't a subcommand, so it's a usage error.
- **Standard verbs** are `list`, `show` (the details of a thing), `status` (the state of an operation), `create` and `delete`. Use a domain verb where it reads better: `swap`, `reject`, `pull`, `connect`.
- **IDs are options named `--{noun}-id`**, not positional arguments.
- **Options are kebab-case.** Use the shared names where they apply: `-e/--environment`, `--project-id`, `--take/--skip`, `--wait/--no-wait/--timeout`, `--non-interactive` and `--dry-run`.
- **Long option names are case-insensitive**: `--Description` is read as `--description`, as PowerShell users and pipeline tasks may write them. Only option names change, never their values. Short names (`-c`) stay case-sensitive, and the tokens after `--` are forwarded as typed.

## Behaviour

- **Every prompt has an option.** The prompt is skipped when the option is given, and in CI/CD (redirected input or `--non-interactive`) a command never prompts: it uses the default or fails when a required value is missing. All prompts come before anything is written.
- **Every command result goes through `IOutput`**, so it gets every `--output` format.
- **Secrets are never options** and are never printed ([ADR 0009](adr/0009-secrets-are-only-read-from-environment-variables.md)).

## Exceptions

- **`umbraco new`** is a top-level verb, not a group: it creates a new Umbraco project, optionally for Umbraco Cloud ([ADR 0015](adr/0015-umbraco-new-replaces-cloud-init.md)). `umbraco cloud init` and `umbraco cloud prepare` no longer exist as commands.
- The differences of `umbraco deploy` from these conventions are listed in #74435 until they are decided.

## Adding a command

1. Put the definition in `{Area}/{Name}Command(s).cs` and the handler in `{Name}CommandHandler.cs`.
2. Register the handler in `ServiceRegistration`.
3. Write the result through `IOutput`, with a type in `CliJsonContext`. A result that is a list of items implements `IListResult` explicitly, so `-o tsv` writes a row per item ([ADR 0022](adr/0022-every-output-format-is-derived-from-the-json-result.md)).
4. Write the help text in sentence case, ending with a full stop.
5. Add tests in `tests/Umbraco.Cli.Tests/{Area}/`.
6. Document it in the [command reference](commands/README.md), and add it to the command list in the [README](../README.md).
