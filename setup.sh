#!/usr/bin/env bash
# Nexus Studio setup - bootstrap: installs a local .NET SDK if needed, then runs tools/Setup.
set -euo pipefail
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
channel="$(python3 -c "import json,sys;print(json.load(open(sys.argv[1]))['dotnet']['channel'])" "$repo/toolchain.json" 2>/dev/null || echo 11.0)"
if [[ "$(uname)" == "Darwin" ]]; then base="$HOME/Library/Application Support/NexusStudio"; else base="${XDG_DATA_HOME:-$HOME/.local/share}/NexusStudio"; fi
root="${NEXUS_TOOLCHAINS:-$base/toolchains}"
dotnet_dir="$root/dotnet/$channel"
dotnet="$dotnet_dir/dotnet"
has_sdk() { [[ -x "$dotnet" ]] && "$dotnet" --list-sdks 2>/dev/null | grep -q "^$channel\."; }
if ! has_sdk; then
  echo ".NET SDK $channel not found - installing locally to $dotnet_dir"
  mkdir -p "$base/cache"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$base/cache/dotnet-install.sh"
  bash "$base/cache/dotnet-install.sh" --channel "$channel" --quality GA --install-dir "$dotnet_dir" --no-path
  has_sdk || { echo ".NET SDK $channel was not installed." >&2; exit 1; }
fi
export DOTNET_ROOT="$dotnet_dir" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export NEXUS_DOTNET_ROOT="$dotnet_dir" NEXUS_TOOLCHAINS="$root" NEXUS_REPO="$repo"
if ! log="$("$dotnet" build "$repo/tools/Setup/Setup.csproj" -c Release --nologo -v q 2>&1)"; then
  echo "$log"; echo "Setup tool failed to build." >&2; exit 1
fi
exec "$repo/tools/Setup/bin/Release/net11.0/nexus-setup" "$@"
