<div align="center">

# Nexus Studio

**A fast, data-oriented 2D & 3D game engine for .NET**

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Status](https://img.shields.io/badge/status-pre--alpha-orange.svg)
![.NET](https://img.shields.io/badge/.NET-11-512BD4.svg)
![Platforms](https://img.shields.io/badge/platforms-Android%20%7C%20Windows%20%7C%20iOS%20%7C%20Web-lightgrey.svg)

**English** · [Русский](README.ru.md)

</div>

---

> **Status: early design.** There is nothing to run yet. This repository is where the engine is being built in the open.

Nexus Studio is an engine for 2D and 3D games written in C# on top of a small native core. It is built around three priorities, in this order:

1. **Performance.** Data-oriented code without OOP: structs in arrays, handles, static systems, zero allocations per frame.
2. **Small builds.** Only what a game uses ends up in the package; assets are prepared offline in GPU-ready formats.
3. **A small editor.** The editor is a thin shell over the project host, not a monolith.

### What is being prepared

| Part | What it is |
| --- | --- |
| **AppCore** | The runtime: app loop, UI (UXML/USS-style markup compiled at build time, flexbox layout), navigation, world, 2D and 3D rendering. |
| **Native core** | A thin C layer: SDL3 (window, input, text input, audio), sokol_gfx (graphics), Box2D and Jolt (physics), Basis Universal (textures). |
| **Project host** | A single registry of commands. Every editor action is a command available through CLI, HTTP, a file channel and MCP — people and tools work the same way. |
| **Studio** | The editor on top of the host: live game inspector, UI preview with hot reload, scenes, builds. |

**Platforms:** Android and Windows first; iOS and the web later.

### Roadmap

| # | Stage |
| --- | --- |
| 1 | Risk prototype: native core + NativeAOT on Android and Windows |
| 2 | UI core |
| 3 | AppCore runtime |
| 4 | Project host, commands, live game bridge |
| 5 | First game ported to the engine |
| 6 | 3D renderer |
| 7 | Studio: scenes and 2D/3D viewport |

The architecture is designed for 3D from day one; the engine is developed and validated on 2D first.

## Getting started

Download `NexusSetup` for your system from [Releases](../../releases) and run it: it asks which platforms you need, shows the licenses and installs everything into your user folder. Working in the repository, run `setup.cmd` (Windows) or `./setup.sh` instead. Details: [docs/en/setup.md](docs/en/setup.md).

## Repository

| Path | Contents |
| --- | --- |
| `docs/` | specs and decisions |
| `native/` | C core and third-party libraries |
| `src/AppCore.*` | runtime |
| `src/Host/` | project host: command registry and transports |
| `src/Studio/` | editor |
| `commands/` | command libraries |
| `samples/` | samples and prototypes |
| `tools/` | setup and build tools |
| `tests/` | tests |

Documentation: [docs/en](docs/en).

## License

[MIT](LICENSE) © Nexus Studio contributors
