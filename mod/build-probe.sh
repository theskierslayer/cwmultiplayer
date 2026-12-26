#!/bin/sh
# Usage: build-probe.sh <game Managed folder> <BepInEx core folder>
# Compiles the probe with Mono against your own copy of the game. No game files are stored in this repo.
set -eu
managed=$1
core=$2
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$here/../build"
mcs -nologo -target:library -langversion:6 -nostdlib -noconfig \
  -out:"$here/../build/CWMultiplayer.Probe.dll" \
  -r:"$managed/mscorlib.dll" -r:"$managed/System.dll" -r:"$managed/System.Core.dll" \
  -r:"$managed/UnityEngine.dll" -r:"$managed/UnityEngine.UI.dll" -r:"$managed/Assembly-CSharp.dll" \
  -r:"$core/BepInEx.dll" -r:"$core/0Harmony.dll" \
  "$here"/net/*.cs "$here"/probe/*.cs
echo "built build/CWMultiplayer.Probe.dll"
