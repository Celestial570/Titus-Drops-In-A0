# DoW II Havok animation format (for the C# port)

Reference reader: `research/dow2/havok.py`. Run it with plain `py`, because it needs numpy. Examples:
`py havok.py clip gameart:art/race_ork/troops/boy/boy.hkanim melee_blade_range_pistol/fb_run_f`,
`py havok.py hkanim gameart:art/race_ork/troops/boy/boy.hkanim`, `py havok.py classes <file.hkx>`.

Everything below was checked on every `.hkanim` in `gameart`, `GameArt_DELTA`, `200_data`, `210_data` and `230_data`:
9408 packfiles and 9390 animations, with no decode errors. All numbers are little endian.

## 1. Where the clips are

- **`<unit>.hkanim`** sits next to `<unit>.model`, for example `art/race_ork/troops/boy/boy.hkanim`. Troops, vehicles, structures, projectiles and some wargear and world objects have one.
- The `.hkanim` is a **Relic Chunky v3** file (header 36 bytes, chunk header 28 bytes plus the name; see `chunky.py`):
  - `FOLDHAAS` v1
    - `DATAHAWS` v1, one per weapon stance. The chunk name is the stance (`melee_blade_range_pistol`, `range_burst`, `base`, ...). The first chunk has the name `''` and holds only `\ragdoll` entries.
- **DATAHAWS body:**
  - `u32 count`
  - `count × (u32 len, char name[len])`. Each name is `stance\clip`, e.g. `melee_blade_range_pistol\fb_run_f`.
  - then, in the same order, `count × (u32 size, byte packfile[size])`. A size of 0 means no clip (seen for `...\ragdoll`).
- Each embedded packfile is **byte-identical** to the loose file `<unit dir>/animations/<stance>/<clip>.hkx` when that file exists. This was checked on 5982 pairs. Many clips exist only inside the `.hkanim`, so read the `.hkanim`.
- The same `.hkanim` path appears in several archives: base `gameart`, `GameArt_DELTA` (33 files), `200_data` (Chaos Rising, 104), `210_data` (4) and `230_data` (7). Load order and override priority are **unverified**. The usual SGA rule would be that DELTA and the expansions win.
- **Lookup by name:** in `<unit>.motiontree` (Chunky `FOLDMODL > FOLDMTRE > FOLDNODE` tree), each `FOLDNODE` has a `DATAMOTN` v1 chunk. It starts `u32 len, char clip[len]`: the same `stance\clip` key used in DATAHAWS. `len = 0` means the node has no clip. After the name come playback parameters that are not decoded (`u32 1, u32 0, 3×f32 1.0, ...`, plus an optional named sync variable such as `thrown_fly_progress`).
- `DATACNBP` chunks hold the node conditions (variable name plus value, for example `animation_template = melee_blade_range_pistol`).
- `.action` files (`art/actions/**`, `DATAACTN`) are FX and sound event scripts. They do not reference clips.

## 2. Packfile (Havok-4.5.1-r1)

**Header (64 bytes):**

| Offset | Field | Value / meaning |
|---|---|---|
| 0 | `u32 magic0` | `0x57E0E057` |
| 4 | `u32 magic1` | `0x10C0C010` |
| 8 | `i32 userTag` | 0 |
| 12 | `i32 fileVersion` | 4 |
| 16 | `u8 layout[4]` | `{pointerSize 4, littleEndian 1, reusePadding 0, emptyBaseClassOpt 1}`. **32-bit pointers.** |
| 20 | `i32 numSections` | 3 |
| 24 | `i32 contentsSectionIndex` | 1 (`__data__`) |
| 28 | `i32 contentsSectionOffset` | 0: the root object, an `hkRootLevelContainer` |
| 32 | `i32 contentsClassNameSectionIndex` | |
| 36 | `i32 contentsClassNameSectionOffset` | |
| 40 | `char contentsVersion[16]` | `"Havok-4.5.1-r1"`, every file |
| 56 | `i32 flags` | |
| 60 | pad | |

**Section headers:** `numSections × 48` bytes from offset 64. Section order is `__classnames__`, `__data__`, `__types__`.

| Offset | Field |
|---|---|
| 0 | `char name[19]` |
| 19 | `u8 0xFF` |
| 20 | `u32 absoluteDataStart` (from the start of the packfile) |
| 24 | `u32 localFixupsOffset` |
| 28 | `u32 globalFixupsOffset` |
| 32 | `u32 virtualFixupsOffset` |
| 36 | `u32 exportsOffset` |
| 40 | `u32 importsOffset` |
| 44 | `u32 endOffset` |

- The offsets at 24..44 are relative to `absoluteDataStart`. The section's object data is `[0, localFixupsOffset)`.
- **Local fixups**, `[local, global)`: `(u32 src, u32 dst)` pairs. The pointer at `src` points to `dst` in the same section.
- **Global fixups**, `[global, virtual)`: `(u32 src, u32 dstSection, u32 dst)`.
- **Virtual fixups**, `[virtual, exports)`: `(u32 objOffset, u32 classNameSection, u32 classNameOffset)`. One per object; it gives the object's class name.
- In all three tables, an entry with `src == 0xFFFFFFFF` is padding. Skip it.
- Pointer fields in the data are 0. Resolve them through the fixup maps; a field with no fixup is null.
- **`__classnames__`** entries are `u32 signature, u8 0x09, char name[]\0`. A virtual fixup's `classNameOffset` points at the name.
- **`__types__`** holds the reflection (hkClass) for the classes in the file. The member offsets below were read from it. A port does not need to parse it.
  - `hkClass` (48 bytes): `name*, parent*, i32 objectSize, i32 numInterfaces, enums*, i32 numEnums, members*, i32 numMembers, defaults*, attributes*, u32 flags, i32 version`.
  - `hkClassMember` (20 bytes): `name*, class*, enum*, u8 type, u8 subtype, i16 cArraySize, u16 flags, u16 offset`.
- **Array types:** `SimpleArray<T>` = `{T* data, i32 size}` (8 bytes). `hkArray` would be 12 bytes, but none is used here. `cstring` = `char*`.

## 3. Object layouts (byte offsets, 32-bit)

**`hkRootLevelContainer` (8):** `SimpleArray<NamedVariant>` at 0.
- `NamedVariant` (16): `cstring name, cstring className, void* object, hkClass* class`.
- Variants seen: `"Environment Data"/hkxEnvironment` and `"Animation Container"/hkAnimationContainer`. Ragdoll packfiles carry `hkPhysicsData` and `hkRagdollInstance` instead.

**`hkAnimationContainer` (40):** five `SimpleArray<T*>` at 0, 8, 16, 24 and 32: skeletons, animations, bindings, attachments, skins. In practice there is 1 skeleton, 1 animation and 1 binding. A few files hold 2, 5, 6 or 13 animations.

**`hkSkeleton` (28):**
- 0 `cstring name`
- 4 `SimpleArray<i16> parentIndices` (-1 = root)
- 12 `SimpleArray<hkBone*> bones`
- 20 `SimpleArray<hkQsTransform> referencePose`

**`hkBone` (8):** `cstring name, bool lockTranslation`.

**`hkQsTransform` (48):** `f32 t[4], f32 q[4] (x,y,z,w), f32 s[4]`. The 4th float of `t` and of `s` is unused.

**`hkAnimationBinding` (16):** 0 `hkSkeletalAnimation* animation`, 4 `SimpleArray<i16> animationTrackToBoneIndices`, 12 `i32 blendHint` (0 NORMAL, 1 ADDITIVE). An empty index array means track i is bone i. Vehicles map a few tracks onto a large skeleton; for example, the wartrukk `wheel_drive` clip has 6 tracks on 101 bones.

**`hkSkeletalAnimation` base (32):**
- 0 vtable, 4 `u16 memSizeAndFlags`, 6 `i16 refCount`
- 8 `i32 type`: 1 interleaved, 2 delta, 3 wavelet
- 12 `f32 duration`
- 16 `i32 numberOfTracks`
- 20 `hkAnimatedReferenceFrame* extractedMotion`
- 24 `SimpleArray<hkAnnotationTrack*> annotationTracks`
  - `hkAnnotationTrack` (12): `cstring name, SimpleArray<{f32 time, cstring text}>`.

**`hkDeltaCompressedSkeletalAnimation` (100).** Used by 9233 of the 9390 clips.

| Offset | Field |
|---|---|
| 32 | `i32 numberOfPoses` (frame count) |
| 36 | `i32 blockSize` (8 nearly always; 2, 3 and 7 also seen) |
| 40 | qFormat: `u8 maxBitWidth`, `u8 preserved` (always 1), 2 pad, `u32 numD` (dynamic DOF count), `u32 offsetIdx`, `u32 scaleIdx`, `u32 bitWidthIdx` |
| 60 | `u32 quantizedDataIdx` |
| 64 | `u32 quantizedDataSize` |
| 68 | `u32 staticMaskIdx` |
| 72 | `u32 staticMaskSize`. **Garbage (a runtime pointer). Ignore it.** |
| 76 | `u32 staticDOFsIdx` |
| 80 | `u32 staticDOFsSize`. **Garbage. Ignore it.** |
| 84 | `u32 totalBlockSize` (bytes per full block) |
| 88 | `u32 lastBlockSize`. Wrong when `numberOfPoses % blockSize == 0`; do not rely on it. |
| 92 | `SimpleArray<u8> dataBuffer` |

All `*Idx` fields are byte offsets into `dataBuffer`.

**`hkInterleavedSkeletalAnimation` (40).** 157 clips.
- 32 `SimpleArray<hkQsTransform> transforms`: `frames × tracks`, frame-major. `frames = size / numberOfTracks`.

Never seen in DoW II: wavelet animation, spline compression (it does not exist in Havok 4.5), annotations (the tracks exist but are always empty), and `extractedMotion` (always null, and no `hkAnimatedReferenceFrame` objects).

## 4. Delta decoding (exact)

The 10 DOFs of a track, in this order: `tx ty tz qx qy qz qw sx sy sz`.

**Static mask.** One `u16 m` per track, from `staticMaskIdx`:
- Component kind, 2 bits each: translation `m & 3`, rotation `(m >> 2) & 3`, scale `(m >> 4) & 3`.
  - 1 = static: all DOFs of the component come from staticDOFs.
  - 2 = clear: identity, i.e. t = 0, q = (0,0,0,1), s = 1.
  - 0 = dynamic, per DOF.
- **Per-DOF dynamic flags. The first DOF is in the HIGH bit of each group:**
  - tx = bit 8, ty = bit 7, tz = bit 6
  - qx = bit 12, qy = bit 11, qz = bit 10, qw = bit 9
  - sx = bit 15, sy = bit 14, sz = bit 13
- In a dynamic component, a DOF whose flag is 0 is **static**: it takes the next staticDOFs value.

**Assigning DOFs.** Walk the tracks in order, and the DOFs in order within each track:
- A static DOF takes the next `f32` from `staticDOFsIdx`. The count is implied, so ignore staticDOFsSize.
- A dynamic DOF appends `(track, dof)` to list D. Check that `|D| == numD`.

**Per-dynamic-DOF tables** (D order):
- `f32 offset[numD]` at `offsetIdx`
- `f32 scale[numD]` at `scaleIdx`
- `u8 bitWidth[numD]` at `bitWidthIdx`. Always 8 in DoW II.

**Quantized data** starts at `quantizedDataIdx`:
- `nBlocks = ceil(numberOfPoses / blockSize)`. Block b covers frames `b*blockSize .. +nf-1`, where `nf = min(blockSize, poses - b*blockSize)`. Blocks do not overlap. Block b starts at byte `b * totalBlockSize`.
- Inside a block, for each d in D:
  - `preserved` (= 1) × `f32`: the exact value of the first frame.
  - then `(nf - preserved)` values of `bitWidth[d]` bits each. They are LSB-first in a little-endian bit stream that is byte-aligned per DOF: `ceil(bits/8)` bytes. With width 8 this is simply one byte per value.
- Reconstruct: `v[0] = float`, then `v[i] = v[i-1] + offset[d] + scale[d] * q / ((1 << bitWidth) - 1)`.
- Check: `totalBlockSize == numD * (4*preserved + ceil((blockSize-preserved)*bw/8))` holds on every clip, and the last block ends exactly at `quantizedDataSize`.

**After decoding.** Normalise each rotation quaternion. Errors are |q| within 0.03 of 1 on all clips and within 0.01 on 91% of them; this is the format's 8-bit delta drift. The reference decoder keeps the raw values.

How the bit and DOF order was checked:
- On partially dynamic tracks, the static values equal the reference-pose components at those positions, and the opposite bit order gives mismatches (also checked for scale, on 400+ tracks).
- On about half of all clips, frame 0 equals the skeleton's `referencePose` exactly for every track.
- Decoded quaternions are unit length.
- `q/255` and `(q+0.5)/256` cannot be told apart (the difference is under 0.2% of the scale). `q/255` is used.

## 5. Skeleton, FK, conventions

- **Every clip packfile embeds its own `hkSkeleton`.** Its bone count can differ between clips of the same unit (the Ork boy has 39 or 41 bones). **Map tracks → bone name**, through `trackToBone` and the embedded skeleton, never by index alone.
- Embedded bone names match the model's `FOLDSKEL`/`DATABONE` names **case-insensitively**. Havok uses `Bip01 L Calf`; the model uses `bip01 l calf`. The model also has extra bones (`skeleton_root`, `bip01 footsteps`), and a clip can have extras the model lacks (`bone01`, `bip01_banner`). Bones without a track keep their model bind pose.
- **Local transform** = T · R · S (hkQsTransform). **World** = parentWorld ∘ local, applied in index order (parents come before children).
- **Axes:** Y up, ground at Y = 0, units are metres. At rest an Ork boy's toes are at y ≈ 0.01 and its head at ≈ 1.9; a space marine is similar. Facing is +Z, since run cycles lean toward +Z and the feet swing along Z.
- **Frame rate** = `(numberOfPoses - 1) / duration`. It is 15 fps for 6608 clips and 30 fps for 2516. Troops are mostly 15 fps but about a fifth are 30; vehicles are mostly 30. A few hold clips use fewer frames, for example `death_idle` is 2 frames over 2 s. Always derive the rate from these two fields.
- **Root motion:** none is extracted (`extractedMotion` is always null). Locomotion clips run **in place**: the Ork run's pelvis Z moves by only 0.13 and the loop closes. The root bone `Bip01` carries vertical bob and in-clip displacement, such as falling back in a death. Vehicles use `bone_master`/`bone_chassis`. Movement speed must come from game data.

## 6. Verification done

- **Ork boy `fb_run_f`** (13 frames, 0.8 s): the left and right toes alternate. Each touches y = 0.00–0.01 and lifts to about 0.37. Frame 0 and the last frame differ by at most 0.0025. The body is upright.
- **Ork boy `fb_idle_stand_01`:** the toes stay planted at 0.01.
- **Ork boy `fb_melee_attack_01`:** the feet stay planted and the arm raises the weapon to y = 3.1.
- **Ork boy `fb_die_normal_b01`:** the body falls backward and ends lying flat.
- **Space marine and chaos marine `fb_run`:** both alternate correctly. The chaos marine reuses the same data.
- **Hormagaunt `run`** (digitigrade) and **guardian `fb_run`** (9 frames, 0.567 s) both alternate correctly.
- **Wartrukk `wheel_drive`:** 6 wheel tracks turn 22.5° per frame, one full turn per loop.
- **Predator `turret_lascannon_main_fire`:** the barrel recoils along Z.
- **Block boundaries:** across the corpus, the largest per-frame step lands on a block boundary only slightly more often than chance (608 versus about 520 per position). That is consistent with quantization drift, not a decode error.
- PNG plots are in the scratch folder `dow2/anims/plots/`.

## 7. Unknowns and risks

- The archive override order for `.hkanim` files present in several archives is unverified.
- The DATAMOTN playback fields and the motiontree blend logic are not decoded.
- Bit widths other than 8, and `preserved` values other than 1, never occur, so the packing for those cases is untested.
- The parent-scale × child-translation step in FK ignores shear. Non-uniform scale tracks are rare (946 tracks).
- A few structure and world-object packfiles hold several animations in one container. They decode, but the meaning of each animation was not checked.
- The 113 ragdoll packfiles (`\ragdoll` entries, holding `hkRagdollInstance` and `hkPhysicsData`) are not parsed.
