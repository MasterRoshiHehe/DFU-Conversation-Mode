#!/usr/bin/env python3
"""Pack Conversation Mode into a .dfmod without Unity.

Usage: build_dfmod.py --packer <path to dfmod_pack.py> [--version X.Y.Z] [--out dist]

Stages the repo files under Assets/Game/Mods/ConversationMode (the layout the manifest expects),
drops manifest entries whose file is not in the repo (see assets/audio/README.md), then runs
dfmod_pack.py from DFU-Weeberfall-Dev-Tool. The mod code is the committed, precompiled
mod/prebuilt/ConversationMode.dll.bytes (build it with mcs against DFU's Managed DLLs, see docs/BUILDING.md).
"""
import argparse, json, shutil, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ap = argparse.ArgumentParser()
ap.add_argument("--packer", required=True)
ap.add_argument("--version")
ap.add_argument("--out", default=str(ROOT / "dist"))
a = ap.parse_args()

# every shippable file, by name (voices keep their Voices/ subfolder)
pool = {}
for folder in ("data", "assets/icons", "assets/mouth", "assets/music", "mod", "mod/prebuilt"):
    for f in (ROOT / folder).glob("*"):
        if f.is_file():
            pool[f.name] = f
for f in [x for x in (ROOT / "assets/audio").rglob("*") if x.suffix in (".wav", ".bytes")]:
    pool["Voices/" + f.name if f.parent.name == "Voices" else f.name] = f

stage = ROOT / "stage"
modroot = stage / "Assets/Game/Mods/ConversationMode"
shutil.rmtree(stage, ignore_errors=True)
modroot.mkdir(parents=True)

manifest = json.loads((ROOT / "mod/ConversationMode.dfmod.json").read_text(encoding="utf-8"))
if a.version:
    manifest["ModVersion"] = a.version
keep, dropped = [], []
for entry in manifest["Files"]:
    rel = entry.split("ConversationMode/", 1)[1]
    src = pool.get(rel)
    if src is None:
        dropped.append(rel); continue
    dst = modroot / rel
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(src, dst)
    keep.append(entry)
manifest["Files"] = keep
mf = modroot / "ConversationMode.dfmod.json"
mf.write_text(json.dumps(manifest, indent=4), encoding="utf-8")
print("staged %d files, left out %d: %s" % (len(keep), len(dropped), ", ".join(dropped) or "-"))

out = Path(a.out); out.mkdir(parents=True, exist_ok=True)
subprocess.run([sys.executable, a.packer, str(mf), "--out", str(out), "--targets", "win,osx,linux"], check=True)
