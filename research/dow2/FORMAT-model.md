# DoW II `.model` and texture format (for the C# port)

Reference decoders: `model.py` (models) and `dds.py` (texture headers). Both sit in this folder. Run them with plain `py`.
All values are little-endian. A "str" is a `u32 length` followed by that many bytes. A few strings count a trailing `\0` inside the length, so cut at the first `\0`.

**Verified on:** every `.model` in gameart, 200/210/230_data, GameArt_DELTA, gameartenvironment(+_DELTA), gamedefault(+_DELTA). That is 2432 models, with **0 failures**: 5403 trims, 6.18 M vertices and 4.40 M triangles. 220_data and 240_data contain no models.

## 1. File and chunk tree
The file is a Relic Chunky v3 file (see `chunky.py`). The root is `FOLDMODL v1 '<model name>'`. Its children are listed below; all of them are optional.

| chunk | content |
|---|---|
| `FOLDMTRL v1 'relic.material.<x>'` | one material (§5) |
| `FOLDMESH v3 ''` | mesh tree (§3) |
| `DATAMRKS v1` | markers (§6) |
| `FOLDSKEL v3` | skeleton (§2) |
| `FOLDMSBP v1` | mesh-state blueprint (§7) |
| `DATADTBP v3` | damage-state variables (§7) |
| `FOLDTSET v1 '<texture path>'` | rare (85 trees, environment only): `DATADATA v3` = str source `.tga` path + u32 0 |
| `FOLDLSBP v1` | rare: `DATALSD v2` = u32 0 |

**Base unit models have a skeleton but no meshes.** For example, `troops/boy/boy.model` has an empty FOLDMGRP. The meshes come from wargear models (armour, heads, weapons). Every wargear model also carries its own copy of the skeleton.

## 2. Skeleton
- **FOLDSKEL > DATAINFO v1** = `u32 boneCount`. This equals the number of DATABONE chunks; that was checked in every file.
- **DATABONE v7.** The bone name is in the chunk header name. The body is 64 bytes:

| off | type | meaning |
|---|---|---|
| 0 | i32 | parent index (-1 for the root `skeleton_root`). Parents always come before their children. |
| 4 | i32 | always -1 |
| 8 | f32[9] | local rotation, 3×3, **row-major rows** (orthonormal, det +1) |
| 44 | f32[3] | local translation |
| 56 | u32[2] | always 0 |

- **Convention: row vectors.** `p_parent = p_local · R + T`.
  World pose: `Rw = R · Rw_parent`, `Tw = T · Rw_parent + Tw_parent`.
- **Space:** Y is up and +Z is forward (the toes point +Z). The character's **left is −X** (`bip01 l *` bones have x < 0). Units are about 1 per metre: an Ork boy's head is at 2.10 and a space marine's at 2.54.
- **Check:** Ork boy, space marine, chaos marine, eldar guardian, guardsman, hormagaunt, tyranid warrior, weirdboy, dreadnought, wraithlord and predator were all tested. Each has its feet at y ≈ 0 (within 0.05), its head as the highest bone, and its l/r bone pairs mirrored in X (error 0.000–0.03). The weirdboy's error is 0.09, from its asymmetric extra bones.

## 3. Mesh tree
`FOLDMESH '' > FOLDMGRP (v3; v2 on 8 old props, which have an extra DATAFLGS v2 = u32 1)`, then:
- `FOLDMESH '<state>'`. The state is `healthy`, `light_damage`, `heavy_damage` or `wreck`.
  - `> FOLDIMDG v1 '<state>' > FOLDMESH '<state>:lod<N>'` with N = 0, 1 or 2.
    - `> FOLDIMOD v4` holds `DATADATA v9` = `u32 lod index`, which equals N; this was checked. `FOLDIMOD v1` (22 cases) has no DATADATA.
      - `> FOLDMESH '<piece>' > FOLDTRIM v7 '<piece>'`. The piece name is usually `merged material-[<model>,<material>]`. There is one FOLDTRIM per material.
        - `DATADATA v7` is the trim (§4).
        - `DATABVOL v2` × (skinCount + 1): bounding boxes (§4.6).
- `DATANODE` (inside MGRP): v3 = str, str (both the state name). v2 = the same two strings followed by 52 more bytes (unknown).

Trims by LOD: lod0 4315, lod1 542, lod2 546. Trims by state: healthy 3033, wreck 1152, light 739, heavy 479.
**Use `healthy` + `lod0`.**

## 4. FOLDTRIM / DATADATA v7
```
u32 nElems; nElems × { u32 semantic, u32 m (4; 3 in 12 old props, unknown meaning), u32 format }
u32 vertexCount, u32 stride                           // stride == sum of element sizes, in declaration order
vertexCount × stride bytes                            // interleaved
u32 iflag (1; 0 in the same 12 old trims), u32 indexTotal
  repeat until indexTotal is consumed: { u32 primType (always 3), u32 count, count × u16 }   // always exactly one run
str  material name                                    // = the FOLDMTRL chunk name, 'relic.material.<x>'
u32 skinCount; skinCount × { f32[12] bindWorld (3×3 rows + T), f32[12] inverseBind (3×3 rows + T), str boneName }
u8[8] zero tail
```
In the skin palette, the **96 bytes come before the name** in each record.

### 4.1 Vertex declaration (every variant in the game)
| semantic | meaning | format |
|---|---|---|
| 0 | position | 4 = float3 |
| 1 | blend indices (into this trim's skin palette) | 14 = ubyte4, no swizzle |
| 2 | blend weights | 2 = D3DCOLOR |
| 3 | normal | 2 = D3DCOLOR, or 4 = float3 (old) |
| 4 | **binormal** (follows −dP/dv_stored) | 2 or 4 |
| 5 | **tangent** (follows +dP/du) | 2 or 4 |
| 6 | vertex colour (old props only) | 2 |
| 8 | uv0 | 3 = float2 |
| 9 | uv1 (lightmap/2nd uv, buildings) | 3 |

Format sizes: 2 = 4 bytes, 3 = 8, 4 = 12, 14 = 4.

How common each layout is:

| stride | elements | trims |
|---|---|---|
| 40 | pos, bi, bw, n, b, t, uv0 | 2789 (all skinned units, wargear and vehicles) |
| 48 | the stride-40 layout + uv1 | 1665 |
| 32 | pos, n, b, t, uv0 (rigid) | 616 |
| 40 | the stride-32 layout + uv1 | 168 |
| 68 | pos, bi, bw, n, b, t, col, uv0, with float3 normals | 98+5 |
| 76 | the stride-68 layout + uv1 | 24+4 |
| 24 | pos, n, b, t (no uv) | 29 |
| 60 | pos, n, b, t, col, uv0 (float3) | 3+1 |
| 32 | pos, bi, bw, n, b, t (no uv) | 1 |

**D3DCOLOR decode:** the bytes are stored B, G, R, A. So `x = byte[2]`, `y = byte[1]`, `z = byte[0]`, `w = byte[3]`.
- Normal, tangent and binormal: `component = byte / 127.5 − 1`. The vector length is 1.004 ± 0.002. With the swizzle, normals agree with the face normals (mean dot 0.91, 100% positive); without it the mean dot is only 0.28.
- Blend weights: `w_k = byte / 255`, after the same swizzle. So **weight x pairs with index byte 0**, y with byte 1, z with byte 2 and w with byte 3. The four weights always sum to 1.
  - This pairing was checked on 2346 trims: with weight > 0.9, the vertex's dominant bone is among its 3 nearest joints in 90% of vertices (median 100%). The unswizzled pairing scores 36%.
- float3 normals and tangents have no swizzle.

**UV.** The stored v runs 0..−1. To get the DDS image row from the top (D3D order), use `1 + v`. Bottom-up (OpenGL/Unity) `v = −v_stored`. This was checked visually (banshee mask eyes, whole shoulder pads in one team-mask region) and agrees with the tangent frame.
- If C# uploads the DXT blocks raw, Unity puts DDS row 0 at v = 0, so the UV to use is `(u, 1 + v_stored)`.
- If the image is flipped to the normal orientation first, use `(u, −v_stored)`.

**Winding:** `cross(v1 − v0, v2 − v0)` points along the vertex normal (right-handed). For Unity, negate X on positions, normals, tangents and binormals, and on the bone and bind matrices (`M' = S·M·S` with `S = diag(−1, 1, 1)`), then reverse the triangle order (i0, i2, i1).
**Tangent `.w` for Unity:** `sign(dot(cross(N, T), B))`, computed per vertex. Mirrored UVs exist, so this value is not constant.

### 4.2 Skin palette
- `bindWorld` equals the model's own skeleton world matrix of `boneName`. This matched in 28988 of 28990 palette entries, to 1e-3; the 2 misses are environment debris bones.
- `inverseBind` is its inverse; checked for all entries.
- The blend index byte is an index into this palette, **not** into the skeleton. Map palette entries to skeleton bones **by name**.
- **Skinning** (row vectors): `v' = Σ w_k · ((v · invR_k + invT_k) · Rcur_k + Tcur_k)`. Here `Rcur, Tcur` is the animated world matrix of the bone with that name. Always use the trim's own `inverseBind`, because a few wargear files were authored on a slightly different skeleton than the base model:
  - `banshee_armour_common` vs `banshee.model`: bip01 is about 3 cm off;
  - `ig_armour` (200_data) vs gameart `guardsman.model`: 0.43 off. It matches the **200_data** guardsman exactly, so newer archives override older ones.
- **Placement test:** wargear was placed in bind pose on the base skeletons of 6 races (ork boy, space marine, banshee, termagaunt, chaos lord, guardsman). All palette names were found in the base skeleton. Every vertex weighted to an `l`/`r` bone fell on the correct side (5000+ vertices).
- Across all wargear, about 91% of palette bone names exist in some base skeleton of the same race. The rest are wargear-only bones, such as `bip01 r powerfist finger*`, hair and `bip01_banner`. These exist in the wargear model's own FOLDSKEL, so add them under their parent there.
- **Rigid trims** (no semantic 1/2) have `skinCount = 0`; there are 817 of them, mostly fx, props and buildings. Their vertices are in model space; attach them to the model root.
  - Single-bone weapons are still skinned, with 2 palette entries (`skeleton_root` + the weapon bone).
  - Vehicles (predator, dreadnought, wraithlord) are fully skinned.

### 4.6 DATABVOL v2 (61 bytes)
`u8 1, f32[3] center, f32[3] halfExtents, f32[9] rotation (rows, always identity)`, in model space.
- BVOL[0] is the AABB of the whole trim (exact).
- BVOL[k+1] is the AABB of the vertices that have weight > 0 on palette entry k. It is all zero when that bone has no vertices.

## 5. Materials
**FOLDMTRL v1 '<name>':**
- `DATAINFO v1` = str shader name. Counts: dow2_unit 723, dow2_wargear 410, dow2_building_brick 880, dow2_dynamic_world_object 740, dow2_static_world_object 260, dow2_fxmesh_additive/alpha, …
- `DATA '\0VAR' v1 'Material Variable'` rows: `str name, u32 type, u32 size, size bytes`.

| type | value |
|---|---|
| 0 | i32 |
| 1 | f32 |
| 3 | f32[2] |
| 4 | f32[3] |
| 5 | f32[4] |
| 8 | f32[16] matrix |
| 9 | texture path |
| 10 | bool (u8) |

**Texture paths** (type 9) are written like `art\race_ork\...\name_dif` with no extension and a trailing `\0`. To look one up in the archive: lower-case it, change `\` to `/`, and add `.dds`.

**Unit and wargear vars** (`dow2_unit`, `dow2_wargear`):
- textures: `diffuseTex` (_dif), `normalMap` (_nrm), `specularTex` (_spc), `glossTex` (_gls), `occlusionTex` (_ocl), `teamTex` (_tem), `dirtTex` (_drt), `emissiveTex` (often `art\defaults\defaulttexture_emi`), `badge1Tex` and `badge2Tex`;
- other values: `badge{1,2}MatrixRow1Row2` / `badge{1,2}Translate` (float4), `dirtVisibility`, `emissiveMultiplier`, `unitOcclusionFlag`, `bHighlight` and `World` (matrix).

**How a trim finds its textures:** `trim.material` → FOLDMTRL of the same name → its texture vars → DDS files.
- 99.5% of the texture vars resolve in the archives (searching all non-sound .sga files).
- `glossTex` is missing in 3034 of 3154 vars; the `_gls` files mostly don't exist.
- For anything else that is missing, fall back to `art/defaults/defaulttexture_<suffix>.dds`.

## 6. Markers (DATAMRKS v1)
```
u32 count; count × { str name, str bone, f32[9] rot (rows), f32[3] pos, u32 nProps, nProps × { str key, u32 type (always 11), str value } }
```
- The transform is local to `bone` (row vectors). An empty bone name means model space. For example, the Ork boy's `marker_footfall_left` on `bip01 l foot` lands at world y = 0.04.
- Prop keys: `marker_field_of_fire`, `marker_type`, `marker_destruction_level`, `marker_subtype`.

## 7. State blueprints (only partly decoded; needed later for assembly)
- **FOLDMSBP.**
  - `DATAMSD v1` = u32 (count?).
  - `DATAMSD v2` = `str state, u32 n, n × str meshGroupName` (the states visible in this group).
  - `DATACNBP v3` = conditions: u32 count, then { u32, u8, str var (`damage_state`), str value, … }. Not fully decoded.
- **DATADTBP v3.** It starts `u32 0, u32 nVars`. Then each var is `str name ('damage_state'), u32 nValues, nValues × str, str default`. Some files have more data after this, which is not decoded.

## 8. Textures (DDS)
All textures carry the standard 128-byte header (`'DDS '` + DDS_HEADER), with no DX10 header. This covers 18,000 textures over the art, expansion, environment and default archives, with 0 short or bad files.

| format | count | where |
|---|---|---|
| **DXT5** | 11,551 | |
| **DXT1** | 6,125 | |
| **DXT3** | 22 | environment only |
| **D3DFMT 113 (A16B16G16R16F) cubemaps** | 303 | environment and light probes; not needed for units |
| uncompressed | none | |

- C# needs **DXT1 and DXT5** for units; DXT3 is environment only.
- Mip chains: 62% are full, 34% have a single mip (mostly UI and splats), the rest are partial.
- Sizes are mostly 512² or 256²; some are 1024² or non-square.

| suffix | format | content (checked by decoding unit sets of ork, marine and eldar) |
|---|---|---|
| `_dif` | DXT1 (some DXT5 with alpha) | diffuse albedo |
| `_nrm` | DXT1 (some DXT5) | tangent-space normal in **RGB** (z = B ≈ 250, length ≈ 1), not DXT5nm. The alpha of DXT5 normals is unused or a mask. |
| `_spc` | DXT5 or DXT1 | specular colour in RGB. **Alpha is low (mean about 18/255) and is probably gloss/power; not confirmed.** |
| `_tem` | DXT5 | **team-colour mask**: R = primary, G = secondary, B = trim/tertiary, A = badge (decal) area. On marine armour the aquila on the chest is in A, and the shoulder pads are one G region. |
| `_drt` | DXT5 | dirt layer: RGB = dirt colour, A = dirt amount (scaled by `dirtVisibility`) |
| `_ocl` | DXT1 | ambient occlusion (grey) |
| `_emi` | DXT1 | emissive |

## 9. Unknowns and risks
- The meaning of the middle declaration value (4, or 3 in old files) and of `iflag`. They don't affect decoding.
- The index buffer always has exactly 1 run, so the multi-run layout is a guess. The reader handles it anyway.
- DATANODE v2's extra 52 bytes; CNBP and the rest of DTBP.
- `_spc` alpha meaning and the missing `_gls` fallback (the shader likely uses defaults).
- **Archive override order:** the same path can appear in gameart, 200_data and the DELTA archives, and the contents differ (for example, the guardsman skeleton). Load the newest copy: DELTA > 2x0 > base. The exact engine order is not checked here.
