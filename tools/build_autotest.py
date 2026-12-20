#!/usr/bin/env python3
"""Pack the optional CM Auto Test companion mod into a .dfmod without Unity.

Usage: build_autotest.py --packer <path to dfmod_pack.py> [--out dist-autotest]

Uses the committed, precompiled autotest/mod/prebuilt/CMAutoTest.dll.bytes (compile autotest/src/*.cs
with mcs against DFU's Managed DLLs, see autotest/README.md). Output: <out>/<platform>/cm auto test.dfmod.
"""
import argparse, shutil, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ap = argparse.ArgumentParser()
ap.add_argument("--packer", required=True)
ap.add_argument("--out", default=str(ROOT / "dist-autotest"))
a = ap.parse_args()

stage = ROOT / "stage-autotest"
modroot = stage / "Assets/Game/Mods/CMAutoTest"
shutil.rmtree(stage, ignore_errors=True)
modroot.mkdir(parents=True)
for f in ("autotest/mod/prebuilt/CMAutoTest.dll.bytes", "autotest/mod/CMAutoTest.dfmod.json", "autotest/mod/modsettings.json"):
    shutil.copyfile(ROOT / f, modroot / Path(f).name)

out = Path(a.out); out.mkdir(parents=True, exist_ok=True)
subprocess.run([sys.executable, a.packer, str(modroot / "CMAutoTest.dfmod.json"), "--out", str(out),
                "--targets", "win,osx,linux", "--name", "cm auto test"], check=True)
