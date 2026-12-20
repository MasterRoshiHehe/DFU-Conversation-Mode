# Build CM Auto Test without Unity (Linux/WSL/cloud): compile, stage, pack.
# needs: mcs (mono-mcs), python3 + UnityPy numpy pillow, DFU Managed DLLs in $MANAGED, DfmodPacker in $PACKER
set -e
cd "$(dirname "$0")"
MANAGED=${MANAGED:-/mnt/project-files/tools/cm-build/Managed}
PACKER=${PACKER:-../../DfmodPacker}
refs=(); for f in "$MANAGED"/*.dll; do refs+=("-r:$f"); done
mcs -target:library -nostdlib -out:CMAutoTest.dll.bytes "${refs[@]}" *.cs
S=$(mktemp -d); M=$S/Assets/Game/Mods/CMAutoTest; mkdir -p "$M"
cp CMAutoTest.dll.bytes CMAutoTest.dfmod.json modsettings.json "$M/"
python3 -I "$PACKER/dfmod_pack.py" "$M/CMAutoTest.dfmod.json" --out "$S/out" --targets win --name "cm auto test"
mkdir -p ../Build && cp "$S/out/StandaloneWindows/cm auto test.dfmod" ../Build/
echo "built ../Build/cm auto test.dfmod"
