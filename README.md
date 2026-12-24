# Titus Drops In

![Marneus Calgar, his Victrix Guard and a Dreadnought](media/06-final.jpg)

**Lieutenant Titus of the Ultramarines drops into Risk of Rain 2**: his own Space Marine 2 model, armour, animations, weapons
and voice. Enemy factions take over every stage, and Calgar, Dreadnoughts and your battle-brothers answer your call.

- **Titus**: four guns, five melee weapons, jump pack, grapnel and Space Marine 2's own executions, six armour sets with legion
  passives, and armour you can swap piece by piece.
- **Vox Relay**: one shrine per stage that calls every ally, from Sergeant Gadriel to Marneus Calgar.
- **Five enemy factions**, each with its own artifact: Tyranids, Thousand Sons, Black Crusade, Orks and Eldar. Every enemy that
  shoots fires its own weapon's round.

| | |
|---|---|
| ![Bolt Rifle](media/02-bolt-rifle.jpg) | ![Execution](media/04-execution.jpg) |
| ![Thunderhawk](media/05-thunderhawk.jpg) | ![Jump Pack Slam](media/08-slam.jpg) |

## Install
**You need**
- **Risk of Rain 2** and **Warhammer 40,000: Space Marine 2**, both installed through Steam on the same PC.
- Optional: **Warhammer 40,000: Dawn of War II** on Steam, with Chaos Rising, for the Orks, the Eldar, most of the Black Crusade,
  the Terminators and the Blood Ravens heroes. Without it they are left out and everything else works.

**With r2modman (easiest)**
1. In [r2modman](https://thunderstore.io/package/ebkr/r2modman/), choose Risk of Rain 2 and a profile, and install
   **BepInExPack** from the Online tab. **Risk of Options** is optional: it adds the mod's settings to the game's menu.
2. Download `TitusDropsIn-<version>.zip` from the [latest release](https://github.com/Celestial570/Titus-Drops-In-A0/releases/latest).
   Don't unpack it. (Not *Code > Download ZIP*: that is the source.)
3. In r2modman, open **Settings > Profile > Import local mod**, pick the zip and confirm.
4. Press **Start modded**.

**By hand**
1. Install [BepInExPack](https://thunderstore.io/package/bbepis/BepInExPack/) into the Risk of Rain 2 folder, as its page describes.
2. Unpack `TitusDropsIn-<version>.zip` into the same folder, so that `BepInEx/plugins/TitusDropsIn/TitusDropsIn.dll` is there.
3. Start the game.

The first start prepares the sounds in the background, which takes about a minute. If Space Marine 2 isn't found, set its folder in
`BepInEx/config/celestial570.titusdropsin.cfg` and start the game again.

**Updating:** remove the old version first, then install the new one the same way. If you have version 0.2.1 or older, remove it before
installing this one: the game must not load both.

**Something wrong?** [Open an issue](https://github.com/Celestial570/Titus-Drops-In-A0/issues) and attach `BepInEx/LogOutput.log`.

Everything from Space Marine 2 and Dawn of War II is read from **your own installs** each time the game starts. **No files from any of
the games are in the download.**

## Titus
- **Armour of Contempt** (passive): executions restore your armour as a barrier worth 30% of your maximum health.
- **Bolt Rifle** (primary): heavy 3-round bursts of mass-reactive bolts. Each bolt hits for 150% damage, then detonates
  for 100% to everything around where it struck. 30-round magazine; Titus reloads when it runs dry, after a pause in fire,
  or when you press **R** (the reload key is in the settings; the game's default controls also put the special skill on R,
  so change one of the two if yours do). He holds the rifle by its grip with his other hand on the handguard, keeps it
  shouldered between bursts, and runs forwards, backwards or sideways while firing.
- **Heavy Bolt Pistol** (primary, pick it in the Loadout instead of the rifle): one heavy bolt per pull for 340% damage,
  detonating for 160%; 12-round magazine, reloaded the same way. Picking it puts Titus in Space Marine 2's **pistol
  stance**: the pistol in his left hand and his melee weapon (whichever you picked) always in
  his right, with SM2's own pistol-and-blade idle, runs, aim, shot and reload. Swapping weapons blends into the new stance.
- **Heavy Bolter** (primary, Loadout choice): hold to fire about 9 heavy bolts a second, 100% damage each and 50% around where
  they burst. Every bolt heats the barrel: after 45 in a row it overheats and must vent.
- **Heavy Plasma Incinerator** (primary, Loadout choice): a bolt of plasma for 420% damage that bursts for 200% within 4 m and
  ignites; 10 shots and it overheats. Both heavy guns are carried two-handed, in SM2's Heavy stance.
- **Chainsword Flurry** (secondary): exactly one swing per press, 220% damage each; up to 3 swings per charge, and the third
  swing in a row stuns.
- **Combat Knife** (secondary, pick it in the Loadout instead of the chainsword): SM2's four knife slashes, exactly one per
  press, 260% damage each; up to 4 per charge, and the fourth in a row strikes for double.
- **Thunder Hammer** (secondary, Loadout choice): SM2's three hammer swings, one per press, 450% damage each;
  up to 3 per charge. The third in a row is an overhead slam whose shockwave hits everything within 7 m for 600% and stuns.
  At rest he holds the hammer at the middle of its haft; for a swing his hand slides down toward the pommel.
- **Power Sword** (secondary, Loadout choice): SM2's four cuts, 300% damage each, cutting through armor; the fourth is an overhead
  cut for double damage that stuns.
- **Power Fist** (secondary, Loadout choice): four punches, 420% damage each, that knock enemies back; the fourth lets go the
  fist's power field for triple damage in a stunning shockwave.
- Slashes flow into each other the way Space Marine 2's combos do, land as the blade passes, and keep his legs running
  when he slashes on the move.
- **Combat Roll** (utility): roll a short way; you can't be hit while rolling.
- **Jump Pack Dash** (utility, Loadout choice): his jump pack fires a burst over the ground the way you steer, still aiming
  (SM2's own dash for that direction, flame from the backpack's jets); untouchable in the air; 2 charges.
- **Grapnel Launcher** (utility, Loadout choice): SM2's grapnel from his left hand reels him up to 50 m to where you aim;
  hooked onto an enemy, he lands with a kick for 400% damage that stuns.
- **Execution** (special): grab the nearest enemy in front; executes it below 50% health (not bosses) and restores
  your armour, otherwise deals 900% damage. Each melee weapon has its own Space Marine 2 executions: on a Termagant,
  Hormagaunt or Tyranid Warrior, SM2's paired finisher plays, with the Tyranid playing its own half of it, pulled onto
  Titus; on anything else, the weapon's heavy strike.
- **Jump Pack Slam** (special, Loadout choice): a jump-pack leap up to 30 m toward where you aim and SM2's ground pound
  with your melee weapon: 900% damage to everything within 9 m and a stun; untouchable during the leap.
- **Seismic Stomp** (special, Loadout choice): a boot driven into the ground: 800% damage to everything within 8 m, stunned and
  thrown back.
- In the lobby, picking a skill in the Loadout plays it on Titus: the rifle's burst, the pistol stance and its shots,
  each melee weapon's combo, the roll and the execution.
- Titus speaks his own Space Marine 2 combat lines: rolling, slashing, executing, spotting and killing Tyranids, taking hits.

## Skins and legion passives
Six Space Marine 2 armour sets for Titus, each with SM2's **Mark VII** helmet, painted in their colours (from SM2's own
heraldry) through SM2's colour masks when the game starts. Each legion gives Titus its own passive (shown in the Loadout skin tooltip):

- **Ultramarines (default)**, *Codex Astartes*: +10% damage and +10 armor. The Ultramarines fight by the book, and the book is good.
- **Alpha Legion**, *Hydra Dominatus*: Combat Roll leaves you cloaked for 3 s. +10% critical chance.
- **Raven Guard**, *Strike from the Shadows*: +15% movement speed. Your first hit after a Combat Roll deals double damage.
- **Death Guard Plague Marine**, *Disgustingly Resilient*: +30 armor but -10% movement speed. Hits have a 20% chance to Blight.
- **Night Lord**, *Terror Tactics*: +30% damage against enemies below 50% health.
- **Salamanders**, *Promethean Cult*: Hits have a 25% chance to ignite. +15 armor.

Pick one in the lobby's Loadout tab. Each skin's icon carries its legion's insignia, and each skill's icon is made from
Space Marine 2's own weapon and ability art (both read from your install). After a skill's preview in the lobby, Titus
keeps holding what you picked: the gun for a primary, the melee weapon for a melee skill or Execution.

## Customize Titus
Swap Titus's armour piece by piece, with parts from **Space Marine 2** and **Dawn of War II** (both read from your own installs).

**Where:** at character select, with Titus picked, press **Customize Titus** (beside Ready). A window opens over the survivor's
description, clear of the game's own buttons (drag its title bar to move it): each slot has **<** / **>** to step through its pieces, with the game each comes from, and **Reset**;
**Turn** spins the lobby model (or **Front**); **Reset all** puts his own armour back. The same choices are dropdowns in the
settings (**08 Titus Armour**). Choices are saved in the config and in your Loadout, and apply at once, in the lobby and in a run.

| Slot | Space Marine 2 | Dawn of War II |
|---|---|---|
| **Helmet / head** (default: bare head) | Titus's own helmet; Tactical Mk X helmet; Sergeant's crested helmet; Transverse-crest veteran helmet; Mk VIII Errant helmet; Lieutenant's helmet; Assault helmet; Bulwark helmet; Bulwark flared helmet; Heavy skull-faced helmet; Vanguard helmet; Techmarine helmet; Bare head: Tactical veteran; Bare head: scarred Assault marine; Bare head with rebreather; Bare head with augmetic plate; Bare head: Techmarine bionic cranium | Force Commander, bare head; Sergeant helmet; Assault Marine helmet; Gabriel Angelos, bare head; Sergeant Tarkus, bare head; Sergeant Thaddeus, bare head; Sergeant Avitus helmet; Librarian, bare head (Chaos Rising) |
| **Torso** (default: torso) | Tactical cuirass; Assault cuirass; Bulwark cuirass; Sniper cuirass; Heavy cuirass; Techmarine cuirass | - (see below) |
| **Left pauldron** (default: left pauldron) | Tactical pauldron, studded; Tactical pauldron, heavy rim; Assault pauldron, raised rim; Assault pauldron, ornate; Bulwark pauldron; Heavy pauldron, ornate; Techmarine pauldron | Power armour pauldron; Veteran pauldron; Master-crafted pauldron; Force Commander's pauldron; Gabriel Angelos's pauldron |
| **Right pauldron** (default: right pauldron) | Tactical pauldron, studded; Tactical pauldron, heavy rim; Tactical pauldron, sculpted; Assault pauldron, raised rim; Assault pauldron, ornate; Bulwark pauldron; Heavy pauldron, ornate; Techmarine pauldron | Power armour pauldron; Veteran pauldron; Master-crafted pauldron; Force Commander's pauldron; Gabriel Angelos's pauldron |
| **Arms / gauntlets** (default: gauntlets) | Tactical vambraces and gauntlets; Assault vambraces and gauntlets; Bulwark vambraces and gauntlets; Heavy vambraces and gauntlets | - (see below) |
| **Backpack** (default: backpack) | Tactical backpack; Assault jump pack; Bulwark backpack; Vanguard backpack, twin vents; Sniper backpack; Techmarine backpack with servo mount | Space Marine backpack; Gabriel Angelos's backpack; Titus's backpack + Iron Halo; Titus's backpack + Laurels of Hadrian halo; Titus's backpack + winged-skull halo |
| **Legs / greaves** (default: greaves) | Tactical greaves; Assault greaves; Bulwark greaves | - (see below) |
| **Belt / tabard** (default: tabard) | No tabard (bare belt); Long front tabard; Front-and-back tabard; Side drape; Honour chains; Bulwark battle skirt; Techmarine robe skirt | - (see below) |

**Fit.** Every piece is checked offline against Titus's model at its bind pose before it is offered: how much of it sinks into
the armour he keeps (his own pieces score 0-15%), and how much of the surface it replaces is still covered. Pieces that failed
were left out rather than offered broken (listed below). The checks are in `research/armourfit/` (`fit.py`: SM2 pieces, `d2sim.py`:
DoW II pieces, with the same fitting as the mod).
- **Space Marine 2** pieces come from SM2's armour-customisation models, which use Titus's skeleton: each is bound bone for bone,
  so it moves exactly as in SM2. A torso brings its own upper-arm plates (Titus's upper arms are part of his torso); they step
  aside when the arms are swapped too, and always on a chapter skin, whose upper arms belong to its arms.
- **Dawn of War II** pieces sit on another skeleton, so only one-bone pieces are used: heads and helmets ride his head,
  pauldrons his pauldron bone, backpacks and halos his backpack. Each is fitted to the box of the piece it replaces; pauldrons are
  first turned about 40 degrees to his shoulder angle (DoW II rests its arms lower), halos sit over his backpack as they sit over
  the DoW II one. They are low-poly next to SM2 (a few hundred triangles against tens of thousands): that is how DoW II made them.
- **Chapter colours** come from the skin he wears: SM2 pieces are painted through SM2's colour masks, DoW II pieces through
  their team-colour masks, pauldrons get the chapter's decal. His own helmet has no colour mask: on a chapter skin its blue is
  repainted in the chapter colour.

**Not offered, and why:**
- DoW II torso, arms, legs and tabards: DoW II makes each armour one full-body mesh on its own Biped skeleton, with other
  proportions; cut apart and moved onto Titus's skeleton it would tear and stretch. Only one-bone pieces are clean.
- DoW II Force Commander jump pack: once fitted its thrusters and straps float about a metre behind him (SM2's Assault jump pack is offered instead).
- SM2 Sniper and Vanguard helmets other than the first: they are visors and face plates that sit on a helmet, not helmets.
- SM2 Heavy backpacks: they are ammunition feeds, not packs. SM2 Vanguard arms and torso, Sniper and Techmarine arms: they cut
  into his torso (up to 3 times what his own arms do) or leave gaps.
- Legs: the three SM2 greaves offered are slimmer at the waist than his own; about 1% of the old surface has nothing within 12 cm (a
  small gap may show at the crotch from some angles).

**Data:** `sheets/titusSlots.json` (the slots, and the name patterns that put each of his meshes in one) and
`sheets/titusArmour.json` (one row per piece: source game, model, object groups or DoW II bones, fit). A new SM2 piece is one row:
its model and object groups. Every row is checked by the builder's preflight.

**Multiplayer:** each choice is a hidden row of Titus's Loadout, which the game sends to every player, so everyone sees each
Titus as he chose. (Not yet tried with two players.)

**Cost:** the pieces are built at start-up from each SM2 armour model (read once, about 3.4 GB), which adds some seconds to
loading. *08 Titus Armour / Build armour pieces* turns it off (restart).

## The Vox Relay: every ally from one shrine
Each stage (while a player is Titus) has one **Vox Relay** near where you arrive: Space Marine 2's Imperial vox antenna under an
Ultramarines banner. Use it and the game's own pick-one panel opens with every ally you can call: portrait, name and price,
and on hover their current loadout (from the settings), how they arrive and how many you may have. Anything you can't afford,
or already have as many of as its cap, is greyed out. Pick one: you pay (only you), and it comes down its own way.

| Ally | Base price | Cap (per player) | Arrives by | In the shop |
|---|---|---|---|---|
| Sergeant Gadriel | $120 | 1 | drop pod | yes |
| Brother Chairon | $120 | 1 | drop pod | yes |
| Terminator Sergeant | $160 | 1 | teleport | yes |
| Terminator (Assault Cannon) | $170 | 1 | teleport | yes |
| Assault Terminator | $170 | 1 | teleport | yes |
| Terminator (Lightning Claws) | $160 | 1 | teleport | yes |
| Dreadnought | $240 | 1 | drop pod | yes |
| Venerable Dreadnought | $380 | 1 | drop pod | yes |
| Marneus Calgar | $520 | 1 | Thunderhawk | yes |
| Victrix Guard Aethon | $140 | 1 | drop pod | no (comes with Calgar) |
| Victrix Guard Cassius | $140 | 1 | drop pod | no (comes with Calgar) |
| Techmarine Martellus | $210 | 1 | drop pod | yes |
| Sergeant Avitus | $200 | 1 | drop pod | yes |
| Captain Diomedes | $320 | 1 | drop pod | yes |
| Librarian Jonah Orion | $300 | 1 | teleport | yes |
| Gabriel Angelos | $750 | 1 | drop pod | yes |

Prices scale with difficulty like the game's own. The relay can be used any number of times per stage, with no cooldown:
each ally's cap is the limit. Every ally you buy **follows you from stage to stage** until it falls. In multiplayer, one player
uses the relay at a time; the menu, the charge and the call are all handled by the host for the player using it.

## Heroes of the Blood Ravens and Ultramarines (Vox Relay)
- **Techmarine Martellus** (Dawn of War II): Techmarine armour, plasma pistol (or a bolter) and power axe. Deploys a
  **Tarantula sentry gun** (Space Marine 2's own model on the game's Engineer turret: a heavy bolter, or a lascannon beam) and,
  whenever a Dreadnought, Terminator or turret nearby is below 75%, **repairs** it with his servo-harness first.
- **Sergeant Avitus** (Dawn of War II): the Devastator, his own head, with a heavy bolter (or a plasma cannon, missile launcher or
  lascannon, each in its own Dawn of War II stance). **Brace** sets the weapon up with Dawn of War II's set-up and tear-down:
  rooted, +50% damage and tighter fire for 6 s. Krak grenades, and a bash for whatever reaches him.
- **Captain Diomedes** (Dawn of War II: Chaos Rising): commander armour and jump pack. Power sword and storm shield (or a thunder
  hammer and storm shield, a power fist, or his relic axe *Gift of Blackmane*), bolt pistol (or the relic *Coming Doom*).
  **Jump Pack Assault** into the fight, and a **Battle Cry** that gives every ally within 25 m armour, attack speed and move speed.
  (There is no Chaplain model in Dawn of War II or Chaos Rising.)
- **Librarian Jonah Orion** (Dawn of War II: Chaos Rising): **Smite** (warp lightning arcing on to more foes), force staff (or
  force sword and bolt pistol), **Force Barrier** on the most hurt ally nearby, and **Stasis Field** (or **Vortex of Doom**).
  Keeps to middle range, shields you when you're hurt. Arrives by teleport in a burst of warp lightning.
- **Gabriel Angelos** (Dawn of War II): his own armour and head, the veteran's cape, an iron halo and **God-Splitter**. Blows
  that fling everything struck, a charge, and **Hammer of Wrath** (a 10 m stunning shockwave); every ally within 20 m fights and
  moves faster while he stands. His drop pod lands with a shockwave. The strongest and dearest ally in the relay.

## Titus's squad
Call your battle-brothers from the Vox Relay, each in his own drop pod:
- **Sergeant Gadriel** with a bolt rifle and chainsword.
- **Brother Chairon** with a heavy bolt pistol and chainsword.

Both use their own SM2 models, portraits and combat voices, and fight with Titus's skills: bursts, chainsword combos,
combat rolls and executions. They follow you, catch up if left far behind, and come along to the next stage. If one
falls, call him again at a relay.

Gadriel and Chairon wear their own Ultramarines armour, always (with the Ultramarines passive, *Codex Astartes*).

## Dreadnought
Buy an Ultramarines **Dreadnought** at the Vox Relay and it comes down in a drop pod and steps out to
fight beside you, 5 m of SM2's own model, walking and fighting with SM2's own Dreadnought animations:
- **Assault cannon**: long bursts at anything in sight.
- **Flamer**: a cone of fire up close that sets the swarm alight.
- **Stomp**: a foot slammed down in front, stunning and flinging everything near it.
- **Icarus rockets**: a homing salvo at what it is fighting, from range.

It follows you from stage to stage and stays until it falls.

The relay also sells a **Venerable Dreadnought**: an ancient hero of the Chapter, woken only in dire need. The same SM2 Dreadnought, gilded and honoured (deeper blue, rich gold, bronze trim, purity seals, an aquila crest and the
banner of Ultramar), a little larger, tougher and slower, with a heavier, more deliberate walk and a slow sway as it stands:
- **Venerable assault cannon**: slower, heavier rounds that rock the hull.
- **Storm bolter**: hard double-taps from the fist-mounted gun.
- **Ancient's Wrath**: SM2's stomp gathered slowly, then a huge stunning shockwave (SM2 has no fist-slam clip for its Dreadnought).
- **Icarus rockets**.

## Terminator squad (Dawn of War II)
Four Blood Ravens Terminators can be called from the Vox Relay, each teleporting in with a flash and landing with his full weight: the **Sergeant** (storm bolter and power fist, gold trim, the Blood
Ravens banner), the **heavy weapon** (assault cannon and power fist, brass trim), the **Assault Terminator** (thunder hammer
and storm shield, iron trim) and the **claw Terminator** (lightning claws, gunmetal trim). Each fights with its own Dawn of War
II stance and animations. Needs Dawn of War II (Steam).

## Drop pod
Titus starts the run in Space Marine 2's **Imperial drop pod**: it comes down on Risk of Rain 2's pod path with its
fire trail, lands with SM2's landing sound, and its five doors fall open when you step out.

## Tyranids
Turn on the **Artifact of the Hive Fleet** (*Hive Fleet Leviathan have arrived*) in the lobby's artifact list and the Tyranids **replace every monster**: each
stage's monster pool, its bosses, family events and combat shrines hold only Tyranids. Each one is a Space Marine 2 creature
built on one of Risk of Rain 2's monsters, fighting with that monster's attacks:

| Tyranid | Plays like | Role |
|---|---|---|
| Termagant | Lemurian | basic |
| Hormagaunt | Beetle | basic |
| Spore Mine | Jellyfish (flies, bursts) | basic |
| Lictor | Imp (cloaks, blinks) | miniboss |
| Ravener | Beetle Guard | miniboss |
| Zoanthrope | Greater Wisp (flies) | miniboss |
| Biovore | Stone Golem | miniboss |
| Tyranid Warrior (Devourer) | Elder Lemurian | miniboss |
| Tyranid Warrior | Elder Lemurian | boss |
| Carnifex | Stone Titan | boss |
| Neurothrope | Wandering Vagrant (flies) | boss |
| Hive Tyrant | Imp Overlord | boss (from stage 3) |

Each Tyranid is hit where you see it (hurtboxes follow its Space Marine 2 skeleton), strikes when its blades do, and fires
from its own weapon: the Termagant's fleshborer, the Warrior's devourer or bonesword, the Biovore's gun, the jaws of the
Zoanthrope, Neurothrope and Carnifex. The teleporter bosses stand over Titus (2.15 m): Tyranid Warrior about 4.5 m,
Carnifex about 8 m, Neurothrope about 8 m, Hive Tyrant about 9.5 m.

The Hive Fleet comes as a swarm that never stops: while the artifact is on there are no waves and no lulls. The game
saves up and rests 4.5 to 9 seconds between waves; the swarm spends as the money comes in, never skips a cheap Termagant,
and sends the next Tyranid as soon as there is room, up to 70 alive at once (40 in the game). The teleporter boss and
combat shrines keep their own timing.

Turn the artifact off for Risk of Rain 2's own monsters.

## Thousand Sons
Turn on the **Artifact of the Thousand Sons** (*The Thousand Sons march from the warp*) and the Thousand Sons replace
every monster instead, each holding its own Space Marine 2 weapons and speaking with its own SM2 voice:

| Thousand Son | Plays like | Role |
|---|---|---|
| Cultist (lasgun) | Lemurian | basic |
| Tzaangor (blade and shield) | Beetle | basic |
| Rubric Marine (inferno bolter) | Elder Lemurian | miniboss |
| Scarab Occult Terminator (khopesh, soulreaper cannon) | Stone Golem | miniboss |
| Sorcerer (force stave, doombolts) | Lemurian | miniboss |
| Chaos Spawn | Beetle Guard | miniboss |
| Terminator Sorcerer (staff and khopesh) | Imp Overlord | boss |
| Vortex Beast | Stone Titan | boss |
| Lord of Change (flies) | Wandering Vagrant | boss (from stage 3) |

They come as the same never-ending swarm as the Hive Fleet (see below). Turn on **both** artifacts and the Hive Fleet and
the Thousand Sons share every stage. Rubric Marines and Scarab Terminators crumble to dust when they fall.

## The faction artifacts: one set of rules
Every enemy faction artifact (the Hive Fleet, the Thousand Sons, the Black Crusade, the Waaagh!, the Craftworld) uses the
same swarm rules, one shared system: while any of them is on, every combat director gets 5.5x its spawn budget and spends
it as it comes in (no waves, no lulls; waves of up to 40), up to **70 monsters alive at once** (40 in the game). The teleporter
boss and combat shrines keep their own timing. Turn on several and they share every stage and the one cap. Each can be
switched off on its own in the settings (*02*); the master switch turns them all off. Each artifact's lobby icon, and the portrait
of its enemies, is that faction's own emblem, read from your games.

## Black Crusade (Chaos)
Turn on the **Artifact of the Black Crusade** (*A Chaos Undivided warband of every traitor legion*) for a warband that is mostly
traitor marines and daemons, with a few cultists:

| Unit | From | Plays like | Role |
|---|---|---|---|
| Cultist | Space Marine 2 | Lemurian | basic (few) |
| Chaos Space Marine (Black Legion) | Dawn of War II | Lemurian | basic |
| Plague Marine (Death Guard) | Dawn of War II | Lemurian | basic |
| Bloodletter (daemon of Khorne) | Dawn of War II | Imp | basic |
| Havoc (Iron Warriors) | Dawn of War II | Elder Lemurian | miniboss |
| Aspiring Champion (Word Bearers) | Dawn of War II | Beetle Guard | miniboss |
| Chaos Sorcerer (Word Bearers) | Dawn of War II | Elder Lemurian | miniboss |
| Chaos Dreadnought (Iron Warriors) | Dawn of War II | Stone Golem | miniboss (from stage 2) |
| Rubric Marine, Scarab Occult Terminator, Sorcerer, Chaos Spawn | Space Marine 2 | as in the Thousand Sons | miniboss |
| Chaos Lord (Black Legion) | Dawn of War II | Imp Overlord | boss |
| Great Unclean One (greater daemon of Nurgle) | Dawn of War II | Stone Titan | boss (from stage 3) |
| Terminator Sorcerer, Vortex Beast, Lord of Change, Helbrute | Space Marine 2 | as in the Thousand Sons | boss |

## Waaagh! (Orks, Dawn of War II)
Turn on the **Artifact of the Waaagh!** (*Da Orks are here ta krump ya*), Evil Sunz red:

| Unit | Plays like | Role |
|---|---|---|
| Shoota Boy, Slugga Boy, Tankbusta | Lemurian / Beetle / Lemurian | basic |
| Stormboy, Kommando | Imp (rokkit-pack leaps, sneaking) | basic |
| Loota, Mekboy | Elder Lemurian | miniboss |
| Nob | Beetle Guard | miniboss |
| Weirdboy | Stone Golem (a psychic blast) | miniboss |
| Warboss | Imp Overlord | boss |
| Deff Dread | Stone Titan | boss |

## Craftworld (Eldar, Dawn of War II)
Turn on the **Artifact of the Craftworld** (*Craftworld Ulthwé moves against you*), in Ulthwé black and bone:

| Unit | Plays like | Role |
|---|---|---|
| Guardian, Ranger | Lemurian | basic |
| Howling Banshee | Beetle | basic |
| Warp Spider | Imp (warp jumps) | basic |
| Warlock | Elder Lemurian | miniboss |
| Wraithguard | Stone Golem | miniboss |
| Wraithlord | Stone Golem | miniboss (from stage 2) |
| Farseer | Imp Overlord | boss |
| Avatar of Khaine | Stone Titan | boss (from stage 3) |

The Dawn of War II units are built from your own copy of the game (found through Steam, or set its folder in the settings):
each one wears the wargear its Dawn of War II unit data names, painted in its faction's colours, scaled to its true height
beside the Space Marine 2 units, and moves and fights with its own Dawn of War II animations, its blows timed to land with its
attacks. Not in Dawn of War II or Chaos Rising (they came with Retribution, or not at all) and so not here: Gretchin, Dire
Avengers, Striking Scorpions, Noise Marines, Chosen (the Aspiring Champion stands in) and Plaguebearers.

## What the enemies shoot
Every enemy that shoots fires its own weapon's round, in place of the fireball, laser or spikes of the Risk of Rain 2 monster it
is built on. The pictures, models and sounds are read from the game the unit comes from (`sheets/projectiles.json`: one row per
enemy and attack; the attack keeps its damage and cooldown).

| From Space Marine 2 | Shot |
|---|---|
| Termagant / Tyranid Warrior (Devourer) | fleshborer rounds / devourer rounds, one shot or held fire |
| Zoanthrope / Neurothrope | warp blast / warpfire orb, warp bolts, psychic scream |
| Biovore / Spore Mine | flying spore mine / bio-acid burst |
| Carnifex / Hive Tyrant | stream of thorns / psychic arcs |
| Cultist / Rubric Marine | lasgun / inferno boltgun and warpflamer |
| Scarab Terminator / Helbrute | soulreaper cannon / plasma cannon |
| Lesser Sorcerer / Terminator Sorcerer | doombolt / soul bolts |
| Lord of Change / Vortex Beast | warp fireball, firestorm, nova / warp ray |

| From Dawn of War II | Shot |
|---|---|
| Shoota Boy / Tankbusta / Loota / Mekboy | shoota / rokkit / deffgun / kustom shoota |
| Deff Dread | twin big shootas |
| Guardian / Ranger / Wraithguard / Wraithlord | shuriken catapult / long rifle / wraithcannon / shuriken cannon |
| Warlock / Farseer | Destructor / psychic blast |
| Chaos Marine / Plague Marine / Havoc | bolter / plague bolter / heavy bolter |
| Chaos Lord / Chaos Dreadnought | storm bolter / twin autocannon |

Neither game has a true shot for these, so they use the nearest thing in the unit's own game (the row's `fallback` says what):
Tyranid Warrior (Bonesword), Ravener, Chaos Spawn, Nob, Warboss, Weirdboy, Avatar, Chaos Sorcerer's doombolt, Great Unclean One and
Aspiring Champion. The rest fight hand to hand.

Shots from units built on the Stone Golem now fly to where its aiming line pointed, instead of hitting at once: they can be dodged.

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

## Good to know
- The first start converts the Space Marine 2 sounds it uses into `%LOCALAPPDATA%\TitusDropsIn\sound-cache`.
- Made and tested for one player. The code for several is there (allies, pods, loadouts and armour choices are sent to every
  player), but it has not been tried with two.

## Settings
In `BepInEx/config/celestial570.titusdropsin.cfg`, and, with **Risk of Options** installed (optional), on the mod's own page of the
game's Settings menu:
- **01-05**: the Space Marine 2 and Dawn of War II folders and model detail (*restart needed*), the faction master switch and
  each faction artifact's own switch (*next stage*), Titus's voice and the reload key (*at once*).
- **06. 40K Allies - Loadouts**: for every AI ally (the Terminators, the Dreadnoughts, Titus's battle-brothers and the Victrix
  Guard), a choice per skill slot, from the skills that ally can use. *Default* keeps its own kit. Applies to the next one
  called down.
- **07. 40K Allies - Vox Relay Shop**: for every ally, whether the relay offers it and its base price. Applies the next time the
  relay's menu opens.
- **08 Titus Armour**: a dropdown per armour slot (the same choices as Customize Titus; *at once*), and *Build armour pieces*
  (*restart needed*).

New allies appear in 06, 07 and the relay's menu by themselves once registered (`src/AllyRegistry.cs` explains how; their price and cap go in `sheets/shop.json`).

## Building it yourself
You need Python 3, the .NET SDK, both games and an r2modman profile (or game folder) with BepInEx.
First index Space Marine 2's archives once: in `research`, run `py index_paks.py "<Space Marine 2>\client_pc\root\paks"`. Then
`py -I builder/package.py [Space Marine 2 folder]` checks the sheets, generates `src/Generated.cs`, compiles and writes
`release/TitusDropsIn-<version>.zip`. It takes vgmstream from `../tools/vgmstream`. The version is in `release/mod.json`; pushing a tag
such as `v0.2.2` publishes that version's zip on the Releases page.

## Credits
Sounds are decoded with [vgmstream](https://github.com/vgmstream/vgmstream): see [THIRD_PARTY.md](THIRD_PARTY.md).

*Unofficial fan-made mod. Not affiliated with or endorsed by Games Workshop, Saber Interactive, Focus Entertainment, Relic
Entertainment, SEGA, Hopoo Games or Gearbox.*
