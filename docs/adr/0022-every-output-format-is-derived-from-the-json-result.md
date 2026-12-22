# Every output format is derived from the JSON result

`-o/--output` took `text` and `json`. The team agreed on 01-12-2026 to add `tsv` (for shell scripts that shouldn't need `jq`), `yaml` (alias `yml`) and `none` (only the exit code). Every command writes its result through `IOutput.Write(result, jsonTypeInfo, formatText)`, so the new formats are made in one place, `ConsoleOutput`, from what the commands already pass: the result and its source-generated JSON metadata (`CliJsonContext`). No command changed.

- **One contract.** YAML and TSV are made from `JsonSerializer.SerializeToElement(result, jsonTypeInfo)`, so they have the JSON result's property names, order and values. There's no second set of names to keep in step, and `[JsonIgnore]` keeps a property out of every format.
- **YAML is written by the CLI.** `YamlWriter` (about 200 lines) writes a JSON value as a YAML block document. Strings are plain only when no YAML 1.1 or 1.2 parser could read them as another type (`true`, `no`, `null`, `1.5`, `0x1F`, `12:30`, a date…); otherwise they're double-quoted. Like JSON, YAML is written in printable ASCII: other characters are escaped (`\u00F8`, and `\U0001F680` for a character outside the Basic Multilingual Plane, as libyaml and go-yaml refuse escaped surrogates), so it reads the same whatever encoding stdout has. Multi-line ASCII strings, such as the pipeline of `pipelines create --dry-run`, are literal blocks.
- **TSV has a header row and fixed columns.** The first row has the JSON names of the columns, so the output explains itself and a script can find a column by name; scripts that read rows skip it (`tail -n +2`, `awk 'NR > 1'`). An empty list writes the header only. Nested objects and arrays are left out, as `az -o tsv` does. The columns are the scalar properties of the row's type, taken from its `JsonTypeInfo` rather than from the values, so a null (which JSON leaves out) is an empty field and the rows line up. Control characters in a value (tabs, line breaks, escape sequences) become spaces, as text output leaves them out.
- **List results are marked.** `environments list`, `deployments list` and `artifacts list` return a page object with paging values and one array; with `-o tsv` they write one row per item. Their result types implement `IListResult` (the item type and the items) explicitly, so it isn't serialized and the JSON doesn't change. Every other result is one row.
- **`none` writes nothing to stdout**, without formatting the text. Progress, warnings and errors still go to stderr, and the exit code is the same.
- YAML and TSV lines end in `\n` on every OS, so a script in Git Bash on Windows doesn't get a `\r` in its last field.

## Considered Options

How YAML is written:

- **A. A small JSON-to-YAML writer of our own** (chosen): no package, and trim/AOT safe, as it only reads a `JsonElement`. It only has to cover what JSON can express. Its quoting was checked by a round trip of about 100 tricky strings and nested values through three YAML parsers (the `yaml` package as YAML 1.2 and as 1.1, and `js-yaml`).
- **B. YamlDotNet with its static generator**: a well-known serializer, but a new package (which needs the team's approval), and a second source-generated context (`[YamlSerializable]` on every result type) that has to be kept in step with `CliJsonContext` by hand.

Whether TSV has a header row:

- **E. Always** (chosen): the output is the same in a terminal and in a pipe, so what you see when you try a command is what a script gets, and the columns are named. Scripts skip one line.
- **F. Never, as `az -o tsv`**: `read` and `cut` work on the output directly, but a row of bare values is hard to make sense of when trying a command. This was the first version, and was found confusing in use.
- **G. Only when stdout is a terminal, as `gh`**: plain rows for scripts and named columns for people, but a script then reads different output from what was tried by hand.

How TSV finds list results:

- **C. An explicit `IListResult`** (chosen): a list is what the result type says it is.
- **D. Guessing from the JSON's shape** (an object with one array of objects): no marker, but it would treat `pipelines create` (`environments`), `new` (`packages`) and `deployments status` (`deploymentStatusMessages`) as lists.

## Consequences

- A new scalar property of a result type is a new TSV column, and scripts read TSV by position. Add new properties at the end of a type where possible, and treat a property in the middle as a breaking change for TSV.
- A new list result type implements `IListResult`, or it writes a single row of its paging values with `-o tsv`.
- Nested values (such as an environment's deployment slot) are only in `-o json` and `-o yaml`.
- TSV can't escape, so its values are written as they are, like text output. On Windows, stdout uses the console's code page, which may replace characters outside it (such as `ø` in a display name); JSON and YAML, being ASCII, don't have this. Writing stdout as UTF-8 would fix it for TSV and text alike, and is left for a separate decision.
- TSV has no paging values (JSON and YAML have `totalItems`), so when a page of `deployments list` or `artifacts list` isn't the last, the paging note that text output ends with (`Use --skip 20 to see the next page.`) is written to stderr; stdout has only the rows. A handler passes the note to `IOutput.Write`.
- The columns of a type are the same for every command that returns it, so a column can always be empty for one command: `blobUrl` is set by `artifacts create`, but `artifacts list` and `artifacts show` leave it out.
