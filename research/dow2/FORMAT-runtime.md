# Dawn of War II runtime groundwork (Dow2Files / Dow2Chunky / Dow2Dds)

Checked on the Anniversary Edition (Steam app 15620), 2026-12-17. All 26 `GameAssets/Archives/*.sga` files were read; nothing was written to the game folder.

## Install lookup (`Dow2Files.Locate`)
In this order: `dow2dir=` in `%LOCALAPPDATA%/TitusDropsIn/paths.ini`, the env var `TITUSDROPSIN_DOW2DIR`, `<RoR2 steamapps/common>/Dawn of War 2`, every library in `libraryfolders.vdf`, and finally the default Steam path. A folder is accepted when `GameAssets/Archives/GameArt.sga` exists. There is no BepInEx config entry, because adding one would have needed more than the single allowed edit to Plugin.cs.

## Override order (verified)
The game states its own mount order in `DOW2.module` (`[data:common]`, `[attrib:common]`, `[sound:common]`, with `archive.NN` lines where the lowest NN wins). Dow2Files reads that file. If the file can't be read, it falls back to the same order hard-coded.

`240_data > 230 > 220 > 210 > 200 > GameArt_DELTA > GameArt > GameArtEnvironment_DELTA > GameArtEnvironment > GameArtEnvironmentTextures_DELTA > GameArtEnvironmentTextures > GameMaps_DELTA > GameMaps > GameDefault_DELTA > GameDefault`, then `GameAttrib`, then `240_sound > ... > 200_sound > GameSoundContainers > GameSound_DELTA > GameSound`. Archives the module doesn't name go last: `GameAttrib_DELTA` and `GameSoundContainers_DELTA` hold 0 files each.

How the order was checked:
- No path occurs in more than one of the data, attrib and sound mounts, so one combined index is safe.
- 4178 paths occur in more than one archive. In 3938 of them the module's winner has the newest per-file timestamp. The other 236 are all 220_data against 200/210/GameDefault_DELTA, with identical sizes, so they are timestamp noise.
- The archive header's build time (u32 at byte 192) increases the same way: 2008 base archives, 2009 DELTA, 2010 for 200–230, 2014 for 240.
- The combined index holds 52,064 unique paths. Language speech archives (`GameAssets/Locale/<lang>`) are not indexed.

## SGA v5 details used
- Header: `_ARCHIVE`, u16 version 5 at byte 8, u32 table size at 172, data offset at 176, table offset at 180.
- Table: `u32 tocOff, u16 tocCount, u32 folderOff, u16 folderCount, u32 fileOff, u16 fileCount, u32 stringOff, u16 stringCount`.
- Every archive has exactly one TOC entry (`DATA`, `Attrib` or `SOUND`, root folder 0).
- Each folder's name string is already its full path (`art\race_ork\troops`), so a flat loop over the folders, each covering files `[firstFile, lastFile)`, gives exactly what sga.py's recursive walk gives (0 mismatches over all 52,064 paths).
- File record (22 bytes): `u32 nameOff, u32 dataOff (+ header data offset), u32 compressed, u32 size, u32 time, u16 storage`.
- **Storage:** only `0x100` and `0x200` occur, and every entry in every archive is zlib (header `78 DA`). Dropping the first 2 bytes and running raw deflate (`DeflateStream`) gives the exact bytes (849 entries sampled across all archives in Python, plus the C# check below). The code still handles storage 0 with compressed size equal to real size as stored.
- Indexing takes about 0.06 s in C# (0.08 s in Python), so no cache is needed. File streams are per thread (`[ThreadStatic]`), and the index sits behind one lock.

## Relic Chunky v3 (`Dow2Chunky`)
- File header: magic `Relic Chunky\r\n\x1a\0`, then `u32 version 3, platform 1, headerSize 36, chunkHeaderSize 28, flags 1`. All 996 sampled files had exactly these values.
- Chunk header: `type[4] id[4] u32 version, u32 size, u32 nameLen, u32 unknown, u32 0`, then `name[nameLen]` (NUL-terminated).
  - The unknown u32 is 0 on FOLD chunks and 0xFFFFFFFF or a small number on DATA chunks.
  - The last u32 was always 0 across 329,000 chunks.
- C# parsed every `.model`, `.action`, `.motiontree`, `.marker`, `.tmm`, `.nis` and `.scenario` file in the index: 6961 files, with sizes nesting exactly. The only failure is `art/defaults/missinglua.motiontree`, which is Chunky version 1 and gets a clear error.
- Paths: `Find("FOLDMODL/FOLDSKEL")`, `Find("FOLDMESH[healthy]")`, `FindAll("FOLDTRIM")`, `Child(tag, name)`, `Reader(chunk)`.

## DDS (`Dow2Dds`), surveyed over every .dds in the index
| format | count | Unity |
|---|---|---|
| DXT5 | 12,195 | `TextureFormat.DXT5` raw |
| DXT1 | 6,127 | `DXT1` raw |
| DXT3 | 22 (terrain grass) | decoded on the CPU to `RGBA32` (Unity has no DXT3) |
| fourCC 113 (A16B16G16R16F) | 6 sky domes | `RGBAHalf` raw |
| cubemaps (113 ×278, DXT1 ×1) | 279 environment maps | **NotSupported** (extension point) |

- No DX10 headers and no ATI1/ATI2 files. BC4/BC5 and uncompressed 24/32-bit are coded anyway, but untested.
- All art textures have sizes that are multiples of 4.
- Mip chains: 6353 full, 295 partial, and 2085 with a single level (the mip-count flag is clear). `new Texture2D(w, h, fmt, mipCount, linear)` takes the file's own count.
- All 18,350 non-cube textures pass a stub that checks the size Unity's `LoadRawTextureData` expects.
- Rows are top-first, as in DDS. Meshes should flip V (`v' = 1 - v`).
- Normal maps (`_nrm`) are plain RGB tangent space with blue ≈ 255, not DXT5nm. The alpha in DXT5 `_nrm` files is something else (average 0 or about 227). The green-channel convention (DirectX vs OpenGL) is **unverified**.

## Verification scripts (scratch, not in the fork)
Folder: `scratchpad/dow2/runtime/`
- `crosscheck.py`: re-implements the index logic and compares it with sga.py.
- `harness/`: a .NET 8 console app that compiles the three real .cs files against Unity stubs.
- `diffsample.py`: compares 1302 C#-read entries (winning archive, size, crc32) with sga.py, giving 0 mismatches. 8-thread parallel reads also gave 0 mismatches.
