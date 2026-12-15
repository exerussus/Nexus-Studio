# Host, commands and the game bridge

The host `nexus` is one process per project. It keeps a registry of commands and serves it to people and agents on
every transport at once: the command line, a local HTTP API, an efc/1 file channel and MCP. A running game with the
bridge adds its own commands to the host's registry, so an agent drives the game the same way it drives the build.

```
nexus (CLI) ─┐                     ┌─ task.run, apk.install, app.start, logcat, device.screen …
HTTP API ────┼─▶ host (registry) ──┤
efc channel ─┤                     └─ game.*, ui.*, views.*, app.* ──▶ bridge (TCP, loopback) ──▶ game
MCP (stdio) ─┘
```

## Parts

| Part | Path | What |
| --- | --- | --- |
| Commands | `src/AppCore.Commands/` | `CommandSpec`, `CommandCall`, `CommandRegistry`, `CommandResult`, `Batch`, exit codes; no engine dependencies |
| Bridge | `src/AppCore.Bridge/` | `GameBridge` (TCP server inside the game), the game's commands, `Png` |
| Host | `src/Host/` | the `nexus` program: registry, calls, transports, games, host commands |

## Exit codes

The same on every transport; clients branch on the code and on `reason`, never on the text.

| Code | Meaning | | Code | Meaning |
| --- | --- | --- | --- | --- |
| 0 | ok | | 7 | cancelled |
| 1 | failed | | 8 | denied (no rights, the human did not confirm) |
| 2 | bad arguments | | 10 | no server (the host is not running) |
| 3 | no such command | | 11 | ambiguous target |
| 4 | crashed, or the server restarted | | 12 | no target (no game attached, the game does not answer) |
| 5 | time is up (the call may still run) | | 13 | the server is silent |
| 6 | busy | | | |

Codes 10 and 13 belong to clients: a command reports a missing game with 12 and `reason: "no-game"`.

## Running the host

```
nexus start                 start the host for the project in the current folder (returns at once)
nexus <command> [args…]     call a command; the host is started when it is not running
nexus help [command]        commands and their arguments
nexus --json <command> …    the whole result as JSON
nexus --no-wait <command>   print the call id and return; nexus wait <id> for the result
nexus batch <file.json>     several commands in one call (see Batches)
nexus mcp                   MCP server on stdio
nexus stop                  stop the host
nexus guard                 start the host whenever a request comes to the efc channel
nexus --version             the version of this build
```

Options before the command: `--project <folder>` (otherwise the folder with `nexus.tasks.json` or `.nexus` above the
current one), `--json`, `--no-wait`, `--wait <s>`, `--log` (the host's output to `.nexus/host.log`). The host keeps
its state in `.nexus/` (git-ignored): `host.json` (port, token, pid), `artifacts/`, `efc/`, `host.log`.

On Windows `nexus start` breaks away from the job of the process that started it, so a task runner that waits for
its children does not wait for the host.

The host runs from its own copy, `.nexus/bin/nexus.exe`: `nexus start` copies the build it was started from there
and remembers it (`.nexus/bin/source.txt`). A build can then write a new `nexus` while the host serves.

Tasks: `host.win` (publishes `artifacts/host/nexus.exe`), `host.start`, `host.stop`.

### Upgrading the running host

`host.upgrade [--build <task>] [--from <exe>] [--force]` runs the build task (e.g. `host.win`), checks that the new
build starts (`nexus --version`), renames the running exe to `.old`, puts the new one in place and starts it with
`--after <pid>`. The new host reports in (`.nexus/upgrade.json`), waits until the old one has answered the call and
exited, then takes the port and the efc channel; requests that come meanwhile wait in the channel. A new host that
does not report in 15 s is killed and the old exe is put back, so the host is never left down. With other calls
running it refuses (code 6) unless `--force`.

### The guard

The command line and MCP start the host when it is down; an efc client cannot. The guard does it for them: a small
process (`nexus guard`, one per project) that, while the host is down, keeps the channel's pulse with
`state: "busy"` and starts the host when a request appears; the host then takes the pulse over. So the host runs
only when asked for and comes back after a stop or a crash.

| Command | What |
| --- | --- |
| `guard.install` | copies the host's build to `.nexus/bin/guard/`, adds it to the user's autostart on Windows (HKCU Run) and starts it |
| `guard.status` | running or not, autostart |
| `guard.uninstall` | stops it and takes it out of autostart (the host keeps running) |

It writes what it does to `.nexus/guard.log`. Two hosts never serve one project: `.nexus/host.lock` is held for
the life of the host.

## Host commands

| Command | What |
| --- | --- |
| `ping`, `host.status`, `host.stop`, `host.upgrade` | the host itself |
| `guard.install`, `guard.status`, `guard.uninstall` | the guard that starts the host on demand |
| `task.list`, `task.run <name>` | tasks of `nexus.tasks.json` with the toolchain's environment |
| `project.start <folder>` | starts a host for a project outside the engine (a game on its SDK): it gets the engine's toolchain and `NEXUS_STUDIO_ROOT`, see [sdk.md](sdk.md) |
| `device.list`, `device.use <id>` | Android devices; the device the commands use without `--device` (kept in `.nexus/device.txt`) |
| `device.wake` | turns the screen on and takes away a lock screen without a PIN; fails when a person has to unlock it (an app behind a dark screen is paused). Some firmware (MIUI) does not let adb press keys: then it only checks |
| `apk.install <apk>`, `app.start <package> [--cold]`, `app.stop`, `app.meminfo`, `app.cpu <package> [--seconds]`, `logcat [--pkg] [--last]`, `device.screen` | the device (adb from the toolchain); `app.cpu` gives the % of a core an app used |
| `device.run <exe> [args…] [--with <paths>]` | pushes a console program built for Android (and the `--with` files or folders) to `/data/local/tmp/nexus/<name>`, runs it, returns its output and exit code |
| `game.list`, `game.launch <exe> [--env K=V] [--wait s]`, `game.attach [pid] [--android <package>] [--wait s]`, `game.detach [id] [--all]` | games with a bridge |
| `trash.clean` | empties the efc channel's trash |

A command that needs a person's yes (flag `Confirm`) asks in a window on Windows; elsewhere it needs
`NEXUS_CONFIRM=yes` in the host's environment. Files a command returns (screenshots) are artifacts: kept in
`.nexus/artifacts/` for 30 minutes and given by path.

## Transports

**HTTP.** `127.0.0.1`, the port and the token in `.nexus/host.json`, header `Authorization: Bearer <token>`.

| Request | What |
| --- | --- |
| `GET /v1/commands` | the catalog: names, summaries, arguments, flags |
| `POST /v1/call` `{command, args, wait, timeout, from}` | a call; with `wait` the answer is the result, otherwise the id |
| `POST /v1/batch` `{batch, onError, …}` | a batch |
| `GET /v1/calls/<id>?wait=<s>` | the state of a call (`running`, `waiting`, `done`), its phase, progress, questions and result |
| `POST /v1/calls/<id>/cancel` | cancel |

**efc/1.** The channel is `.nexus/efc`; `.efc-channels.json` in the project root names it, so `efc list` finds it.
Features: `cancel`, `batch`, `steps`, `artifacts`; artifacts come as project paths. An agent in a VM with the project
folder mounted calls the host without network:

```
efc --channel "<project>/.nexus/efc" call help
efc --channel "<project>/.nexus/efc" batch samples/AppDemo/flows/gate.batch.json
```

**MCP.** `nexus mcp` speaks JSON-RPC on stdio: `tools/list` gives every command as a tool (dots become `_`, the
arguments as an input schema, `readOnlyHint` for commands that change nothing), `tools/call` answers with the text
and, for PNG artifacts, the image. When a game attaches or goes away the tool list changes and the server sends
`notifications/tools/list_changed`.

## Batches

The efc format: steps run in order, each can read the results of the earlier ones and check its own.

```json
{ "onError": "stop", "batch": [
  { "id": "launch", "command": "game.launch", "args": ["artifacts/appdemo/win-x64-bridge/appdemo.exe"] },
  { "id": "ready",  "command": "game.ready" },
  { "id": "gold",   "command": "ui.text", "args": ["gold"], "expect": { "data": { "text": "Gold: 10" } } },
  { "id": "before", "command": "game.counts" },
  { "id": "again",  "command": "app.restart" },
  { "id": "after",  "command": "game.counts", "expect": { "data": { "textures": "${before.textures}" } } },
  { "id": "quit",   "command": "app.quit", "always": true } ] }
```

`${step.path}` reads the `data` of an earlier step (also `exitCode`, `output`, `ok`); a value made of one reference
keeps its type. `expect` takes `exit`, `output`, `notOutput`, `data`. `always` runs after a failure or a cancel.
`onError` and `timeout` work per step. The result has `items[]` with `status` (`ok`, `failed`, `skipped`,
`cancelled`) and `exitCode` for every step.

## Writing commands

```csharp
registry.Add(new CommandSpec
{
    Name = "math.add",
    Summary = "Adds numbers",
    Args = new[] { CommandArg.Pos("a", "first"), CommandArg.Pos("b", "second"), CommandArg.Flag("--round", "round the sum") },
    Flags = CommandFlags.ReadOnly,
    Handler = c =>
    {
        double sum = c.Number("a") + c.Number("b");
        c.Data["sum"] = c.Flag("--round") ? Math.Round(sum) : sum;
        c.Out.Append(sum).Append('\n');
    },
});
```

- A name is lower-case words with dots: `ui.click`, `app.restart`.
- Arguments are positional (`Pos`, optional with `required: false`), options (`Opt`, with `ArgKind`) and flags;
  `Rest` takes the rest of the line. The registry checks them before the handler runs (code 2).
- `Out` is the text for a person; `Data` is the result for a program; `Artifacts` are files.
- `Fail(code, error, reason)` ends the call with a failure; an exception becomes code 4.
- Flags: `ReadOnly` (changes nothing), `Long`, `Confirm` (asks a person first), `Idempotent`.
- A command that must wait for something (a frame, a restart) sets a continuation: `c.Continue(call => done)`; the
  registry polls it until it returns `true`. In a game it is polled once per update, so the game keeps running.

## The game bridge

A game built with `-p:NxBridge=true` (define `NX_BRIDGE`) opens a TCP server on `127.0.0.1` (port `NX_BRIDGE_PORT`
or a free one; `NX_BRIDGE=0` turns it off), prints a line `NXBRIDGE {"app","pid","port","token"}` to its log and, on
a desktop, writes `%LOCALAPPDATA%/NexusStudio/games/<pid>.json`. A request is one JSON line
`{token, command, args, timeout}`; the call runs on the game's main thread between updates.

```csharp
GameBridge.Start("appdemo");            // before the loop
GameBridge.Target.Surface = surface;   // what the commands look at
GameBridge.Target.Views = views;
GameBridge.Target.Boot = boot;
// in OnUpdate:
GameBridge.Update(); wake = Math.Min(wake, GameBridge.NextWake);
// in OnFrame, after the frame was submitted:
GameBridge.AfterFrame();
GameBridge.Stop();                      // after the loop
```

Without the define nothing of the bridge is compiled in (the app demo: 3.82 MB without it, 4.68 MB with it).
On Android the bridge build adds the `INTERNET` permission to the manifest; the host finds the game by its line in
logcat and forwards a local port with `adb forward`.

The game's commands:

| Command | What |
| --- | --- |
| `game.status`, `game.ready [--timeout s]` | the game's state (frames per second by reason, updates without a frame, fixed ticks); wait until nothing is booting, restarting or switching pages |
| `game.logs [--last N] [--since line] [--grep text] [--errors]` | the game's log (the last 2000 lines are kept; `data.next` is the line to continue from) |
| `game.counts` | event readers, textures, surfaces, managed bytes, restarts: for a leak check around a restart |
| `game.gc` | a full compacting collection: managed memory before and after (what is live, what was garbage), committed bytes |
| `ui.tree [--from name] [--depth N] [--all]`, `ui.find <query>`, `ui.inspect <name>` | the element tree |
| `ui.text <name>`, `ui.click <name>`, `ui.type <name> <text…> [--clear]`, `ui.set <name> [--text] [--add-class] [--remove-class] [--style]` | read and act on elements |
| `ui.pointer <down\|move\|up\|wheel\|tap\|drag> <x> <y> [--to x,y] [--steps N] [--button B] [--dy D] [--finger slot]` | raw pointer input at a point of the root (layout units): drags, the wheel, fingers of a touch screen (pinch with two) |
| `ui.shot` | a PNG of the next frame |
| `textures [--top N]` | images in video memory: size, format as uploaded, levels, bytes, totals by format ([textures.md](textures.md)) |
| `views.state`, `views.page <id> [--screen]`, `views.popup <id>`, `views.back`, `views.error <text>` | navigation |
| `app.restart [--reason]`, `app.quit` | restart in the same process (waits for the boot), quit |

`<name>` is an element's name, its type name, or classes (`.menu-option`, `.bf-cut.bf-play`: all of them), with `:N` for
the Nth match on screen (`.wk-tab:3`); elements made by code have no names, classes find them. Only elements on screen
count (not inside a hidden subtree). A click presses and releases the pointer at the middle of the element as it is
drawn (its own and its ancestors' transforms applied) and waits two updates, so the handlers have run when it answers. The host adds `--game <id>` to each of them when several games are attached.

## Gate of the app demo

`samples/AppDemo/flows/gate.batch.json` (Windows) and `gate.android.batch.json` (the phone) start the demo, enter the
world, take the bonus, read the gold, take a screenshot, restart and compare the counts before and after, and check
that the log has no errors. Tasks `gate.cli` and `gate.cli.android` run them through `nexus batch`; through efc:
`efc --channel <project>/.nexus/efc batch samples/AppDemo/flows/gate.batch.json`.
