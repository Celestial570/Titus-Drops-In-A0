# DoW II models in C#: `src/Dow2Model.cs`

This is a port of `model.py`. The byte layout is in `FORMAT-model.md`; this note covers the C# API and the final rules for Unity.
It reads files through `Dow2Files` (override order from `DOW2.module`: 2x0_data > *_DELTA > base) and `Dow2Chunky`, and loads textures through `Dow2Dds`.

## Parsing (plain data, no Unity types)
`Dow2Model.Load(path)` reads from the archives and caches. `Dow2Model.Parse(bytes, name)` parses bytes you already have.

| member | content |
|---|---|
| `Bones` (`Dow2Bone`) | `Name`, `Parent` (-1 = root), `Local`, `World` (bind pose, model space), `Extra` (always -1). `BoneIndex[name]` gives the index, and `Bone(name)` gives the bone. |
| `Markers` (`Dow2Marker`) | `Name`, `Bone` ("" = model space), `Local`, `Props`. `MarkerWorld(mk)` gives model space. |
| `Materials[name]` (`Dow2Material`) | `Shader`, `Vars` (`Dow2MaterialVar`: `Type`, `Int`/`Bool`/`Floats`/`Text`). `Textures()` maps var to archive path. `Texture(var)` gives the path. `ResolveTexture(var)` checks the archives and falls back to `art/defaults/defaulttexture_<suffix>.dds`. |
| `Trims` (`Dow2Trim`) | Every FOLDTRIM, with `State`, `Lod` and `FolderPath` (same rule as model.py). See the next table. |
| `Pieces(state = "healthy", lod = 0)` | The trims to draw. Falls back to the stateless trims, then the first state, and to the lowest LOD that exists. |
| `States()`, `MeshStates`, `Nodes`, `TextureSets` | Damage states, the FOLDMSBP state → groups map, DATANODE pairs and FOLDTSET. |

`Dow2Xform` holds `R` (9 doubles, rows) and `T` (3 doubles), using **row vectors**: `p' = p·R + T`.
- `a.Then(parent)` composes (`R·Rp`, `T·Rp + Tp`).
- `Apply(x, y, z)` transforms a point.
- `Inverse()` is a general 3×3 inverse.

`Dow2Trim` holds the data **exactly as stored**, in DoW II space:

| field | content |
|---|---|
| `Positions`, `Normals`, `Binormals`, `Tangents` | float[3n] |
| `Uv0`, `Uv1` | float[2n], raw stored v (0..−1) |
| `Colors` | byte[4n] RGBA, D3DCOLOR swizzle undone |
| `BoneIndices` | byte[4n], palette slots |
| `Weights` | float[4n], byte/255; weight k pairs with index byte k |
| `Indices` | int[], D3D winding |
| `Material` | |
| `Skin` | palette list (`Dow2SkinBone`: `Name`, `Bind`, `InverseBind`) |
| `Boxes` | DATABVOL |
| `Declaration`, `Stride`, `IndexFlag` | |

`BoneName(v, k)` resolves a vertex's blend slot to a skeleton bone name through the palette.
`Skinned` is false for rigid trims: they have no blend data, or an empty palette.

## Unity rules (final)
DoW II is right-handed with row vectors. Unity is left-handed with column vectors. Mirroring X maps one onto the other:
- **Points, normals, tangents, binormals:** `(x, y, z) → (−x, y, z)`.
- **Transforms:** `(R, T)` becomes the column matrix `S·Rᵀ·S` with translation `S·T`, where `S = diag(−1, 1, 1)`. `UnityMatrix(x)` gives a float[16] in Matrix4x4 index order (`m[row + 4*col]`).
- **Transform components:** `UnityRotation(x)` gives the quaternion and `UnityScale(x)` gives the scale, which is the length of each row of R.
  - 355 of 45,118 bones carry a scale, all on local X: power-fist fingers, the plasma pistol and rubble.
  - A few of those are also slightly **sheared**, which a Transform cannot hold. `UnityRotation` squares them up, keeping Z, then Y.
  - The builder folds `(Unity bone world)⁻¹ · (game bone world)` into those bindposes, so the bind pose stays exact. For every other bone this factor is the identity.
- **Winding:** reverse every triangle, `(a, b, c) → (a, c, b)` (`UnityTriangles`).
- **Tangent `.w`:** `sign(dot(cross(N, T), B))`, taken **after** the mirror (`UnityTangent`).
- **UV:** `uv_unity = (u, 1 + v_stored)` (`UnityUv`).
  - `Dow2Dds` uploads the DXT blocks in file order, so DDS row 0 (the image top) lands at Unity v = 0. Unity v therefore equals the D3D v, which is `1 + v_stored`.
  - If a texture were flipped to Unity's bottom-up order first, the rule would be `(u, −v_stored)`.
  - This matches the `1 − v` hint in Dow2Dds, applied to the OpenGL-style `−v_stored`.
- **Skinning:** each trim's SkinnedMeshRenderer uses `bones = palette`, mapped to Transforms by name, and `bindposes = UnityMatrix(InverseBind)`, the trim's own inverse bind. Its mesh GameObject sits at the root at identity.

## Builder
`Dow2Model.Build(skeletonModel, wargearModels, opt)` returns `Built`: `Root`, `Bones[name]`, `Renderers`, `Materials`, `Missing` and `Triangles`.
- **Bones:** every bone of the skeleton model becomes a GameObject named like the game's bone, at the bind pose.
- **Bones a wargear palette needs that the skeleton lacks** are added from that wargear model's own FOLDSKEL, under their parent by name, adding any missing ancestors too. A palette name that is in no skeleton is placed at its `Bind` on the root and listed in `Missing`.
- **Trims drawn:** the `Pieces(opt.State, opt.Lod)` trims of the skeleton model (vehicles keep their hull there) and of each wargear model.
  - A skinned trim becomes a SkinnedMeshRenderer. Weights are sorted heaviest first; the root bone is the skeleton root; localBounds are set at the bind pose and grown for reach.
  - A rigid trim becomes a MeshFilter and MeshRenderer on the root (`opt.Rigid`).
  - `MakeMesh(trim)` is public.
- **Materials** (`MakeMaterial`): the shader is `opt.Template` if set, else Unity "Standard" (gloss 0.25, metallic 0), else a copy of `Sm2Model.Template`.
  - `_dif` is the main texture (sRGB).
  - `_nrm` becomes `_BumpMap`, with `_NORMALMAP` on, **only when it is DXT1**. DoW II normals are plain RGB, not DXT5nm. Unity's UnpackNormal takes x from R·A, which is correct when A = 1. The DXT5 `_nrm` files carry something else in alpha, so they are left out.
  - `BuiltMaterial` exposes the `Diffuse`, `Normal`, `Team` and `Specular` paths. `TeamTexture()` loads `_tem` (linear) on demand; team colour is not applied yet.
- **Placement:** the result faces +Z like RoR2 bodies. Turn or scale it only from a parent above `Root`.

## Verification (offline .NET 8 harness)
The harness is in `scratchpad\dow2\modelport\harness`. It compiles `Dow2Files`, `Dow2Chunky`, `Dow2Dds` and `Dow2Model` against the real `UnityEngine.CoreModule.dll`; it runs only the pure-math paths. `compare.py`, next to it, recomputes everything with `model.py`.
- **Every model in the index:** all 2,219 of them, plus 25 shadowed or old copies taken from all the archives so that **all 12 vertex layouts** are covered (counting the middle-value 3 variants). That is 2,244 models, 4,799 trims, 5.70 M vertices and 3.99 M triangles, with **0 decode failures**.
  - Per-trim digests were compared with model.py: counts, declaration, index sums, sums of every attribute, per-bone-name weight sums (which test the palette → name mapping), skin palettes, bind sums and boxes. Materials, markers, bone names and parents, and world sums were compared too. **0 mismatching fields.**
  - A deliberately corrupted digest was flagged, so the comparison does catch errors.
- **Named models:** marine, ork, eldar, tyranid, chaos and IG base plus armour; the predator, dreadnought and wraithlord; and the terminator power fist. The checks covered 753 bone world matrices and 116 sample vertices: position, normal, Unity UV, Unity tangent and w, bone names and weights, and bind-pose skinning done the Unity way (`boneWorld_u · bindpose_u · v_u`) against model.py's `skin_to_world` mirrored. **0 mismatches.**
- **Unity math:**
  - `bindpose · boneWorld` stays within 2e-6 of the identity.
  - Local TRS composed down the hierarchy matches `UnityMatrix(World)` except for 2 sheared power-fist finger bones, with a worst error of 0.11. The bindpose correction above covers these.
  - After the mirror and the winding reversal, face normals agree with the vertex normals for 99.94% of triangles.
- **Fork build:** `py -I builder/package.py` gives 0 errors.

## Not verified
- **Nothing has been rendered in Unity or in the game.** The builder compiles, but it has never been run.
  - The UV rule rests on Unity's raw-DXT row order together with FORMAT-model.md's visual check.
  - Whether the normal map's green follows the game's binormal (+B) is unconfirmed. If the bumps look inverted, flip the tangent w.
- "Standard" may be stripped from the RoR2 build. The Sm2Model.Template fallback then has no normal map.
- The alpha of the `_dif` files (cutout or gloss?) is ignored. The fx shaders (additive or alpha) render as opaque Standard.
- There is no team-colour shader yet, and damage-state switching and LOD selection at runtime are not wired.
