# CM Auto Test (optional)

A developer test companion for Conversation Mode. It is **optional**: players don't need it.

Tick **Test > RunTest** in its mod settings, save and resume. Ten seconds later it starts by itself:
god mode on, it spawns test NPCs, opens real talk windows, presses rows in every tone, runs every
system self-check (`TestRun()` methods), the Web self-test, save-data round trips and scenario tests
(witnesses, area opinion), then restores everything it touched. Live progress shows on the HUD
("CM test: step n/7 ..."), and when it is done a popup pauses the game with the counts.

Report: `CM-AutoTest-latest.txt` in the same folder as `Player.log`
(`%USERPROFILE%\AppData\LocalLow\Daggerfall Workshop\Daggerfall Unity`).

It never saves the game; a save attempt during the test restores everything first and stops the
test. Some vanilla state (map reveals, inventory, bank, game time) is not restored, so **reload your
save after a test and don't save over it**. Press End to stop a test early.

## Requirements

- Conversation Mode with the `CMTest` hooks (CMTest API 1, CM 0.75.1 or later; service buttons need CM 0.77.3 or later) for the full test.
  On older builds the parts that need the hooks are reported as SKIP.
- Optional: Daggerfall.Harmony (the save guard needs it).

## Building

Compile `autotest/src/*.cs` with `mcs` against DFU 1.1.1's `Managed` DLLs into
`autotest/mod/prebuilt/CMAutoTest.dll.bytes`, commit it, then pack:

```
python tools/build_autotest.py --packer DFU-Weeberfall-Dev-Tool/dfmod_pack.py
```

The Release workflow packs it next to Conversation Mode and attaches it as
`cm auto test (optional).dfmod`.
