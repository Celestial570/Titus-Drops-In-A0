# Building Titus Drops In yourself
You need Python 3, the .NET SDK, both games and an r2modman profile (or game folder) with BepInEx.
First index Space Marine 2's archives once: in `research`, run `py index_paks.py "<Space Marine 2>\client_pc\root\paks"`. Then
`py -I builder/package.py [Space Marine 2 folder]` checks the sheets, generates `src/Generated.cs`, compiles and writes
`release/TitusDropsIn-<version>.zip`. It takes vgmstream from `../tools/vgmstream`. The version is in `release/mod.json`; pushing a tag
such as `v0.2.3` publishes that version's zip on the Releases page.

## Checking the mod
A whole-mod check runs one game by itself: create an empty file `%LOCALAPPDATA%\TitusDropsIn\forkcheck.flag` and start the
game with the mod on. It plays a run as Titus: each skill fired at a target, each skin and every Customize Titus
slot, every ally bought through the Vox Relay's own menu and filmed fighting, every enemy row spawned and filmed attacking
(drawn, animating, no broken bones, standing on the ground, the gun in Titus's hands under every skin and piece, no part of him adrift,
hits against the swing, and for each of its shots how many were fired, drawn and landed), then stage 2 with every faction artifact on
(the shared swarm rules, the monster cap, who spawns). It writes `%LOCALAPPDATA%\TitusDropsIn\forkcheck\report.txt` with
screenshots beside it (and the icons it made in `icons`), puts your own Customize Titus choices back and quits the game.
Words in the flag file run only those parts: `lobby titus skins shop enemies factions`, with `rows=ORK_NOB,WARRIOR` for
chosen enemies and `allies=Gadriel,Angelos` for chosen allies. The report also lists `pops`: bones that jump in a single frame.
