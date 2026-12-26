#!/bin/sh
# Usage: installer/build.sh <game Managed folder> <BepInEx_win_x86_5.4.23.2.zip> <steam_api.dll> <.NET Framework zip>
# The last one is version 1.0.3 of the NuGet package Microsoft.NETFramework.ReferenceAssemblies.net45. Mono's own
# libraries have methods that Windows lacks, so the installer must not be built against those.
# Builds the mod and an installer that holds it, with Mono, python3 and unzip. Whether logging is on comes from
# mod/game/Log.cs, which is what the dev and public branches differ in.
set -eu
managed=$1
bepinex=$2
steam=$3
framework=$4
here=$(cd "$(dirname "$0")" && pwd)
root=$here/..
out=$root/build
files=$out/payload

# Third-party files are only accepted if they are the ones that were checked.
printf '%s  %s\n' \
  7dd51193587a86c11a58530aeeb4789b15763cc6cf2c55e71785cef4ef214253 "$bepinex" \
  df431862608823f54df423428296273e1ca65c9928fa93633b882fe1c3d7d153 "$steam" \
  23a9f94ea3e2cb88cd8341af75b811c6fb5cb82516fc696e95ed4620279128e3 "$framework" | sha256sum -c --quiet -

rm -rf "$files" "$out/bepinex" "$out/framework" "$out/payload.zip"
mkdir -p "$files/BepInEx/plugins/CWMultiplayer" "$out/bepinex"
unzip -q "$bepinex" -d "$out/bepinex"
unzip -q "$framework" -d "$out/framework"
lib=$out/framework/build/.NETFramework/v4.5
sh "$root/mod/build.sh" "$managed" "$out/bepinex/BepInEx/core"

version=$(sed -n 's/.*string Version = "\([0-9.]*\)";.*/\1/p' "$root/mod/game/MultiplayerPlugin.cs")
logging=$(sed -n 's/.*bool On = \(true\|false\);.*/\1/p' "$root/mod/game/Log.cs")
test -n "$version" && test -n "$logging"
name=CWMultiplayer-Installer-$version
if [ "$logging" = true ]; then name=$name-dev; fi

cp -r "$out/bepinex/BepInEx/core" "$files/BepInEx/"
cp "$out/bepinex/winhttp.dll" "$out/bepinex/doorstop_config.ini" "$out/bepinex/.doorstop_version" "$files/"
cp "$out/CWMultiplayer.dll" "$steam" "$files/BepInEx/plugins/CWMultiplayer/"
sed "s/@VERSION@/$version/; s/\$/\r/" "$here/README.txt" > "$files/CWMultiplayer-README.txt"

python3 - "$files" "$out" "$here/app.manifest" "$version" "$logging" <<'PY'
import os, struct, sys, zipfile
files, out, manifest, version, logging = sys.argv[1:]
with zipfile.ZipFile(os.path.join(out, 'payload.zip'), 'w', zipfile.ZIP_DEFLATED) as z:
    for folder, _, names in sorted(os.walk(files)):
        for name in sorted(names):
            path = os.path.join(folder, name)
            z.write(path, os.path.relpath(path, files).replace(os.sep, '/'))
# A resource file with one entry: the manifest, type 24, number 1. The first 32 bytes are the format's empty entry.
data = open(manifest, 'rb').read()
kind = struct.pack('<HHHH', 0xFFFF, 24, 0xFFFF, 1)
with open(os.path.join(out, 'manifest.res'), 'wb') as f:
    f.write(struct.pack('<II', 0, 32) + struct.pack('<HHHH', 0xFFFF, 0, 0xFFFF, 0) + bytes(16))
    f.write(struct.pack('<II', len(data), 32) + kind + struct.pack('<IHHII', 0, 0x30, 1033, 0, 0) + data)
    f.write(bytes(-len(data) % 4))
with open(os.path.join(out, 'BuildInfo.cs'), 'w') as f:
    f.write('[assembly: System.Reflection.AssemblyVersion("%s.0")]\n' % version)
    f.write('namespace CWMultiplayer.Setup\n{\n    internal static class BuildInfo\n    {\n')
    f.write('        internal static readonly string Version = "%s";\n' % version)
    f.write('        internal static readonly bool Logging = %s;\n    }\n}\n' % logging)
PY

mcs -nologo -target:winexe -langversion:6 -nostdlib -noconfig -out:"$out/$name.exe" -win32res:"$out/manifest.res" \
  -resource:"$out/payload.zip",payload.zip \
  -r:"$lib/mscorlib.dll" -r:"$lib/System.dll" -r:"$lib/System.Core.dll" -r:"$lib/System.IO.Compression.dll" \
  -r:"$lib/System.Windows.Forms.dll" -r:"$lib/System.Drawing.dll" \
  "$here"/*.cs "$out/BuildInfo.cs"
echo "built build/$name.exe"
