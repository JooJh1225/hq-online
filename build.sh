#!/usr/bin/env bash
# Builds HQOnline.dll against the game's own (stripped) libraries only, so any API the game build
# removed is a compile error, and installs it to <game>/HQOnline/. Doorstop (winhttp.dll +
# doorstop_config.ini, target_assembly=HQOnline\HQOnline.dll) loads it; BepInEx is not used.
# Set HQ_GAME to override the game folder.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
GAME="${HQ_GAME:-C:/Program Files (x86)/Steam/steamapps/common/Hellish Quart}"
M="$GAME/Hellish Quart_Data/Managed"
SDK="$(dotnet --list-sdks | tail -1 | sed -E 's/^([^ ]+) \[(.*)\]$/\2\/\1/')"
CSC="$SDK/Roslyn/bincore/csc.dll"

refs=()
for d in mscorlib System System.Core UnityEngine UnityEngine.CoreModule UnityEngine.PhysicsModule UnityEngine.IMGUIModule \
         UnityEngine.InputLegacyModule UnityEngine.UI UnityEngine.UIModule UnityEngine.AnimationModule UnityEngine.AudioModule UnityEngine.TextRenderingModule \
         PlayMaker Rewired_Core Assembly-CSharp-firstpass Assembly-CSharp com.rlabrecque.steamworks.net; do
  refs+=("-r:$M/$d.dll")
done

mkdir -p "$HERE/build"
# Keep this PC's folder names out of the DLL and PDB.
WIN_HERE="$(cygpath -w "$HERE" 2>/dev/null || echo "$HERE")"
# No -unsafe: the mod has no unsafe code (0.13.0). -deterministic: the same source and the same game
# assemblies always give the same HQOnline.dll, so anyone can rebuild a release and compare hashes.
dotnet exec "$CSC" -nologo -noconfig -nostdlib+ -deterministic -target:library -langversion:9 -optimize+ -debug:portable \
  -nowarn:CS0618,CS1701,CS1702 -pathmap:"$WIN_HERE=/hq-online" -out:"$HERE/build/HQOnline.dll" "${refs[@]}" "$HERE"/src/HQOnline/*.cs
if command -v sha256sum >/dev/null; then (cd "$HERE/build" && sha256sum HQOnline.dll); fi

# The running game keeps HQOnline.pdb open; install only while it is closed so dll and pdb match.
if tasklist //FI "IMAGENAME eq Hellish Quart.exe" //NH 2>/dev/null | grep -qi "Hellish Quart.exe"; then
  echo "built: $HERE/build/HQOnline.dll (game is running: not installed; run build.sh again after closing it)"
  exit 0
fi
mkdir -p "$GAME/HQOnline"
cp "$HERE/build/HQOnline.dll" "$HERE/build/HQOnline.pdb" "$GAME/HQOnline/"
echo "installed: $GAME/HQOnline/HQOnline.dll"
