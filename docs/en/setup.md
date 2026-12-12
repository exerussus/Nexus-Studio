# Setup

Nexus Studio installs its own toolchain. Nothing goes to system folders and no administrator rights are needed (except the MSVC build tools on Windows, which setup only checks).

## Two ways to run it

- **Installer** — `NexusSetup` from the Releases page of the repository. A single file; it does not need .NET. Started without arguments, it opens a wizard: platforms → licenses → plan → install.
- **In the repository** — `setup.cmd` / `setup.ps1` (Windows) or `./setup.sh`. The script installs .NET if it is missing, builds the setup tool and runs it. Without arguments it opens the same wizard.

## Commands

| Command | What it does |
| --- | --- |
| `install` | checks, shows the plan, installs what is missing |
| `check` | shows what is installed and what is missing; changes nothing |
| `licenses` | lists the licenses of the tools to be installed |
| `env` | rewrites `.nexus/toolchain.props` and `.nexus/toolchain.env.json` |

Options: `--platform windows,android,web|all`, `--yes` (no prompt before downloading), `--accept-licenses` (accept the Android SDK license without a prompt — only after you have read it), `--json` (for `check`).

Exit codes: 0 ok, 1 failed, 2 bad arguments, 3 something is missing, 4 needs a person (a license or a manual step).

## What is installed

The list lives in [`toolchain.json`](../../toolchain.json):

| Tool | Platforms |
| --- | --- |
| .NET SDK 11 | all |
| MSVC build tools (checked only) | Windows |
| .NET `android` workload | Android |
| JDK 21 (Eclipse Temurin) | Android |
| Android SDK packages (versions chosen by the workload) | Android |
| Android NDK r28c | Android |
| CMake 4.5 | Windows, Android, Web |
| Ninja | Android, Web |
| sokol-shdc (shader compiler) | Windows, Android, Web |

## Where

| What | Windows | Linux | macOS |
| --- | --- | --- | --- |
| tools | `%LOCALAPPDATA%\NexusStudio\toolchains` | `~/.local/share/NexusStudio/toolchains` | `~/Library/Application Support/NexusStudio/toolchains` |
| downloads | `...\NexusStudio\cache` | same pattern | same pattern |

`NEXUS_TOOLCHAINS` overrides the tools folder.

## Licenses

The Android SDK is distributed by Google under the [Android Software Development Kit License Agreement](https://developer.android.com/studio/terms). The wizard shows its full text and installs Android packages only after you accept it. If you do not, everything else is still installed.

## Build settings

Inside a project, setup writes `.nexus/toolchain.props` (SDK, JDK and NDK paths; `Directory.Build.props` imports it) and `.nexus/toolchain.env.json` (environment for tools that run builds). Both are local and ignored by git.

## Interrupted downloads

Run setup again: downloads continue where they stopped, every file is checked against its published checksum, and finished steps are skipped.
