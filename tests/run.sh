#!/bin/sh
# Tests the network code and the installer outside the game. Needs Mono, but not the game.
set -eu
cd "$(dirname "$0")/.."
mkdir -p build
mcs -nologo -langversion:6 -out:build/NetTests.exe mod/net/*.cs tests/NetTests.cs
mono build/NetTests.exe
mcs -nologo -langversion:6 -out:build/InstallerTests.exe -r:System.IO.Compression.dll \
  installer/GameFolder.cs installer/ModFiles.cs installer/DotMod.cs installer/SubPack.cs tests/InstallerTests.cs
mono build/InstallerTests.exe
