# Split `umbraco cloud init` into `init` for new Umbraco projects and `prepare` for existing ones

`umbraco cloud init` used to do two jobs: with `--name` it created a new Umbraco project, and without it, it prepared an existing one. The options of both jobs were mixed in one command, so `--help` listed options that only applied to one of them. It is now two commands:

- **`umbraco cloud init`** only creates a new Umbraco project, in the current directory, which becomes the repository root (`src/<name>`, the solution, `Directory.Packages.props`, the Cloud scaffold files and `.gitignore` files, and `.umbraco` for a Git deployment). There is no `--output` and no `--project`: to create it somewhere else, run the command in another directory. It refuses to run in a directory that already contains a `*.csproj` (Umbraco or not), with a hint to run `umbraco cloud prepare` if it is an Umbraco project, and still refuses when a file it would write already exists.
- **`umbraco cloud prepare`** only prepares an existing Umbraco project (Umbraco 17 or later) for Umbraco Cloud. It finds the project from `--project` (a `.csproj`, or a directory containing exactly one) or from exactly one `.csproj` in the current directory. It does not search below the current directory, because there are too many repository layouts to guess right (`src/<name>/<name>.csproj` in a project created by `init`, or in a cloned Cloud repository). When there is no project file, the usage error first says to run it in the project's directory or use `--project`, and only then mentions `umbraco cloud init --name <name>`. Running it on a project that is already prepared adds only what is missing. It says that the project is already prepared only when nothing was missing: when an integration package has no compatible version, or an existing `.umbraco` file points at another project, it says that the project is only partly prepared.

Both commands make the project Cloud-ready through one shared service (`CloudReadiness`: Products, packages, licences, `umbraco-cloud.json`, restore and build, and the local development configuration pull), and write the same `-o json` result (`created` is `true` for `init` and `false` for `prepare`). What each command does on its own stays in its handler: creating the project and resolving `--version` in `init`; the SDK and CMS version checks, the lifecycle warning, `.umbraco` and the `.gitignore` hints in `prepare`. The next steps in the CLI beta plan (credentials and configuration for both commands) therefore have one place to go.

`--output` is removed from `init`, so it creates the project in the current directory (see Considered Options). The global `-o`/`--output` option selects the output format (`text` or `json`) on every command, and `init`'s own `--output` (the repository root) shadowed it: `--output a` was a directory, but `-o a` was a format. With it gone, `-o` means the same on `init` as everywhere else.

Only tokens after `--` are forwarded to `dotnet new umbraco`. `init` used to forward every token it didn't recognise, before or after `--`, so a mistyped or misplaced option (for example `--client-secret hunter2` typed on the wrong command) was passed on to `dotnet` and could be echoed into logs. This came out of the MVP security review (#73290). Now:

- **A token before `--` is refused.** A token that binds to the template options before `--` is a usage error (exit code 2), raised before anything is created.
- **The error never repeats a value.** It only names a token that is clearly a long option name (after cutting at the first `=` or `:`, lowercase letters, digits and dashes, starting with `--`, at most 40 characters), so a typo such as `--nme` is still easy to spot. Anything else (values, short options such as `-pHunter2`, a secret that starts with a dash) is not named.
- **Options the CLI sets itself are refused after `--` too.** `-n`, `--name`, `-o` and `--output` (and their `=` and `:` forms) would change the name and directory that the CLI passes to `dotnet new` and relies on to find the new project file. An attached short form such as `-nOther` or `-oelsewhere` is not recognised and not refused.
- **`dotnet new` errors are still shown.** When `dotnet new` itself fails, its error output is shown, because the user chose to pass those arguments.
- **`prepare` forwards nothing**, so any token that isn't one of its options is a usage error from the parser, which names it in the same way (see below).

The same finding led to three changes that apply to the whole CLI, in `CliApplication`:

- **Short-option bundling is off** (`EnablePosixBundling = false`). With bundling on, the parser split `-oHunter2` into `-o Hunter2` (an invalid output format, which the parse error then repeated) and `-hunter2` into `-h` (showing help), so a value typed on the wrong command still reached the output. Attached short forms such as `-ojson` or `-mMessage` no longer work; `-o json`, `-o=json` and `-o:json` do.
- **Response files are off** (`ResponseFileTokenReplacer = null`). With them on, `@hunter2` before `--` was echoed as "Response file not found 'hunter2'", and the contents of an existing file were spliced in as tokens. `-- @file` is still forwarded as it was typed to `dotnet new`.
- **The parser's errors don't repeat a token it didn't recognise.** `CliApplication` prints the parse errors itself, so it replaces the parser's "Unrecognized command or argument 'hunter2'" with an error that names only the clearly long option names among those tokens, as above (`Unrecognized option --client-secret.`), and counts the rest without repeating them. Any other parse error that quotes one of those tokens is dropped as well. This applies to every command, including a mistyped command name, which is no longer repeated either.

ADRs 0003, 0008 and 0010 mention `umbraco cloud init` as it was when they were decided, when it also prepared existing projects. They are left as they are: what they say about preparing a project (the identity secret is never embedded, the CLI never writes a secret for Umbraco Cloud, the local development configuration is pulled) now applies to `umbraco cloud prepare` as well as to `umbraco cloud init`.

## Considered Options

- **Two thin commands with a shared "make it Cloud-ready" step** (chosen): removes the `create` and `create is false` branches from the 438-line handler, and gives the next PBI one place to add credentials and configuration. The shared service has two entry points (packages and settings, then restore, build and pull), so `prepare` can still write `.umbraco` and give the `.gitignore` hints in between, as before.
- **Two command definitions in front of the old handler**, each building the settings with a mode flag: the smallest change, but the mixed logic stays and the next PBI would have to work around it.
- **`init` creates the project and then runs `prepare` on it**: `prepare` runs `dotnet package list` (which needs a restore) and an SDK check that are wasted on a project just created from a known template, and it would repeat the lifecycle warning and `.umbraco` handling that creation already does.
- **Keep `cloud init` working on existing projects as a deprecated alias**: the CLI is a pre-release (`0.1.x-alpha`), so a usage error that points to `prepare` is enough.
- **Search below the current directory in `prepare`**: rejected for the layouts above; `--project` is explicit.
- **Remove `init --output`, so `init` creates in the current directory** (chosen): you run `mkdir MySite && cd MySite` first. One option fewer, and `-o`/`--output` on `init` only ever means the output format, like on every other command.
- **Rename `init --output` to `--directory`**: keeps a way to create the project elsewhere, but adds another option.
- **Keep `init --output` and document the difference from `-o`**: nothing breaks, but the clash stays: on `init`, `--output a` is a directory while `-o a` is a format, and `dotnet new` users expect `-o` to be the directory.

## Consequences

- `umbraco cloud init` on an existing Umbraco project, and `umbraco cloud init --project` or `--output`, are now usage errors. Scripts must switch to `umbraco cloud prepare`, or run `init` in the target directory.
- Options for `dotnet new umbraco` must come after `--`. A misplaced option is refused instead of forwarded.
- The text output of both commands is unchanged apart from the "already prepared" and "partly prepared" first lines of `prepare`; tidying it is planned separately.
- Attached short option values (`-ojson`) and response files (`@file`) are not supported by any command.
- **Accepted residual:** a token the parser didn't recognise, or that `init` would have forwarded before `--`, is never repeated. A value given to one of the CLI's own options still can be:
  - the parser's error for an invalid value, in the space, `=` or `:` form (for example `-o hunter2` and `--deployment-type hunter2` print "Argument 'hunter2' not recognized");
  - the options' own validation messages that repeat the value (`--add`, `--version`, an invalid `--name`).

  These values are typed as the value of one of the CLI's own options, and none of them is forwarded to `dotnet`.
- The messages that name the command say `prepare` in the CMS version check for existing projects, and `init` in the `--version` check for new ones.
