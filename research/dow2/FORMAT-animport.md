# DoW II animations in C# (`src/Dow2Havok.cs`)

This is a port of `havok.py`. The format itself is described in `FORMAT-havok.md`. The archives are read through `Dow2Files` (which uses the DOW2.module override order) and `Dow2Chunky`. The port is groundwork only: it is not wired to any unit or gameplay code.

## API

- **`Dow2Havok.Load(unit, key)`** returns a `Dow2HavokClip`, the first animation in the packfile, and caches it.
  - `unit` can be any of these:
    - the unit folder, `art/race_ork/troops/boy` (this uses `<folder>/<last folder name>.hkanim`);
    - the `.model` path;
    - the `.hkanim` path.
  - `key` is `stance\clip` or `stance/clip`. Case is ignored.
  - The clip is read from the `.hkanim` first. If it is not there, `<unit dir>/animations/<stance>/<clip>.hkx` is used.
  - If the clip is missing, `Load` throws `FileNotFoundException`. If the packfile holds no animation, it throws `InvalidDataException`.
- **`TryLoad(unit, key)`** returns null instead of throwing.
- **`LoadAll(unit, key)`** returns every animation in the packfile. A few structure packfiles hold more than one.
- **`Has(unit, key)`** tells whether the clip exists.
- **`ClipKeys(unit, includeNonAnimation = false)`** returns the sorted keys from the `.hkanim` plus any loose-only `.hkx` files.
  - By default it leaves out packfiles that hold no skeletal animation. It checks the class names from the virtual fixups, and does not decode anything. The skipped packfiles are the `\ragdoll` ones (`hkRagdollInstance`/`hkPhysicsData`) and two empty `chainsword_common` clips (`chainsword\attack`, `chainsword\idle`).
- **Lower-level calls:**
  - `GetBundle(unit)` parses the `.hkanim` and caches it. It returns `Entries`, each with `Stance`, `Key`, `Offset` and `Size`.
  - `ParseBundle(bytes)`
  - `Decode(bytes, off, size)` decodes any packfile.
  - `LoadHkx(path)` decodes a loose `.hkx` and does not cache it.
  - `HasAnimation(bytes, off, size)`
  - `ClearCache()`
- **Thread safety.** Bundle and clip caches are `Lazy<T>` instances under one lock: different files load in parallel, and the same file loads once. A load that fails is evicted, so a later call retries it. Clips are immutable, so share them freely.

### `Dow2HavokClip`

- **Header fields:**
  - `Key`, `Unit` (the source path) and `Class`
  - `Duration`, `Frames` and `Tracks`
  - `Fps = (Frames-1)/Duration` (15 or 30 for most clips; the guardian `fb_run` is 14.1)
  - `BlockSize` (delta clips only)
  - `BlendHint`, and `Additive` (true when `BlendHint` is 1)
- **Track mapping:**
  - `TrackToBone[t]` is the bone index in the clip's own `Skeleton`, or -1.
  - `TrackBone[t]` is the bone name, or null.
  - Match tracks to model bones **by name, case-insensitively**, using `TrackOf(name)` or `Skeleton.IndexOf`. Never match by index: bone counts differ between clips of the same unit.
- **`Skeleton`** (`Dow2HavokSkeleton`) has `Bones`, `Parents` and `RefPose`, and the helpers `RefTranslation`, `RefRotation` and `RefScale`.
- **`Data`** is laid out as `[(frame*Tracks + track)*10 + dof]` with the DOFs `tx ty tz qx qy qz qw sx sy sz`. The values are exactly as decoded, in Havok space; rotations are not renormalised (|q| can be off by up to 0.03).
- **Per-frame accessors:** `Translation(f, t, unity=true)`, `Rotation(f, t, unity=true)` (normalised) and `Scale(f, t)`.
- **`Sample(track, time, loop, out t, out r, out s, unity=true)`** blends between frames. Translation and scale are lerped. Rotation uses a normalised shortest-path slerp, falling back to lerp when the dot product is above 0.9995.
  - **`FrameAt(time, loop, …)`:** with `loop`, time wraps into [0, Duration). The last frame of a looping clip repeats the first, so the sample never blends from the last frame back to frame 0. Without `loop`, time is clamped to [0, Duration]. Clips with one frame, or a duration of 0, always return frame 0.

## Coordinate rule (Unity)

The space is the same as the model port's: **negate X everywhere**. Pass `unity: false` to get raw Havok values.

| Havok (Y up, +Z facing, metres) | Unity |
|---|---|
| translation (x, y, z) | (-x, y, z) |
| rotation quaternion (x, y, z, w) | (x, -y, -z, w) |
| scale (sx, sy, sz) | unchanged |

- **Why it is consistent.** The conversion is the mirror M = diag(-1, 1, 1). A rotation R becomes M·R·M, which as a quaternion keeps x and w and negates y and z. Because M·(T·R·S)·M = (M·T·M)(M·R·M)(M·S·M), the local transform stays T·R·S, and the world transform parentWorld∘local stays the same after mirroring.
- **What this means in Unity.** You can write `localPosition`, `localRotation` and `localScale` directly from the converted values, in bone-parent order. Unity's transform is also T·R·S. As in Havok, shear from non-uniform parent scale is ignored.
- **Bones with no track.** Keep the model bind pose. `Skeleton.Ref*` is the clip's own reference pose, which can be used instead.

## Verification (offline .NET 8 harness, with Unity stand-ins)

The harness is in the scratch folder `dow2/animport/harness`.

- **Same clips as `havok.py`.** All of these match `havok.py` **bit-exactly** (max abs difference 0 for t, q and s), and the per-track bone names are identical:
  - boy `fb_run_f`, `fb_idle_stand_01`, `fb_melee_attack_01` and `fb_die_normal_b01`
  - space marine `fb_run`
  - chaos marine `fb_run` (from 230_data)
  - hormagaunt `run`
  - guardian `fb_run`
  - wartrukk `wheel_drive` (6 tracks on 101 bones)
  - one interleaved clip (`chaos_heavy_bolter_turret` `base\aim`)

  Sampling at exact frame times reproduces the frames to 5e-7. The Unity conversion matches the rule exactly.
- **Whole mounted corpus.** The corpus is every `.hkanim` in the index, after overrides: 236 files and 4479 packfiles.
  - That gives 4474 animations: 4377 delta and 97 interleaved. There were 0 decode errors.
  - The SHA-1 of every decoded `Data` array, together with the class, shape, duration and track names, matches `havok.py` for all 4474.
  - Loose `.hkx` files decode identically to their `.hkanim` copies (17 sampled).
- **Speed.** Ork boy, cold cache: 448 clips (19,542 frames) in about 100–120 ms. That includes reading and inflating the 9 MB `.hkanim` and the `ClipKeys` scan, and it was measured on 3 runs. The space marine (459 clips) takes about 110–140 ms.
- **Threads.** 8 threads each loaded all 448 boy clips from a cold cache. Every result matched a serial decode.
- **Build.** The fork copy, built with gen.py and `dotnet build`, gives 0 errors and no warnings from `Dow2Havok.cs`.

## Not covered

- Wavelet animation throws `NotSupportedException`; it never occurs in DoW II.
- Ragdoll packfiles are not parsed.
- Annotations and extracted motion are not read; they are always empty or null.
- DATAMOTN and motiontree blend logic are not decoded.
- Bit widths other than 8 and `preserved` values other than 1 are implemented generically, but no file uses them, so that code is untested.
- Only the copy that wins the archive index is reachable. Shadowed copies in lower-priority archives are not.
