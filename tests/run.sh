#!/bin/sh
# Tests the network code outside the game. Needs Mono, but not the game.
set -eu
cd "$(dirname "$0")/.."
mkdir -p build
mcs -nologo -langversion:6 -out:build/NetTests.exe mod/net/*.cs tests/NetTests.cs
mono build/NetTests.exe
