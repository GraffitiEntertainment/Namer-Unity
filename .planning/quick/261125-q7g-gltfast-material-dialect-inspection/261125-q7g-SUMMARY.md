---
phase: quick-261125-q7g
plan: 01
status: complete
subsystem: pipeline
tags: [unity, editor, source-inspection, gltfast, upload-remap, editmode-tests]

# Dependency graph
requires:
  - Phase 02 SourceInspector per-shader reader architecture (ReadUrpLit/ReadStandard/ReadGeneric + TryGet* guards)
  - Phase 02 NamerComputePipeline.Upload raw-copy contract (NamerRawCopy keyword variants)
provides:
  - NamerMaterialDialect enum + NamerMaterialInspection.Dialect field (inline Unity default — existing paths byte-identical)
  - SourceInspector.ReadGltf gated on HasProperty("baseColorTexture") — full gltfast property/factor mapping (base, MR, normal, occlusion, emissive, cutoff)
  - NamerUploadRemap enum + enum Upload overload; _GLTF_MR / _GLTF_AO NamerRawCopy variants; dialect-gated AO/MR upload call sites
  - Normal-path parity with gltfast pinned by test with ZERO shader changes (derived)
affects: [NamerComputePipeline uploads, SourceInspector material discovery, gltfast GLB processing end-to-end]

key-files:
  created:
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerGltfUploadTests.cs
  modified:
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/NamerSourceModel.cs
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/SourceInspector.cs
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/NamerRawCopy.shader
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/NamerComputePipeline.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/SourceInspectorTests.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerNormalUploadTests.cs

key-decisions:
  - "NamerUploadRemap is namespace-level in NamerComputePipeline.cs (NamerDipSource precedent), not nested — tests reference it unqualified"
  - "Smoothness = map ? 1f : 1f - roughnessFactor: the kernel map path multiplies alpha by the scalar so 1 is exact for the glTF default factor; the inexpressible (1-g)*f form for f != 1 is disclosed by ONE honest warning when an MR map meets non-default factors"
  - "The glTF branch adds no 'Unsupported shader' warning — it is a supported dialect; a bare glTF material still gets the D-07 'No PBR maps' notice"

# Metrics
duration: 7min
completed: 2026-11-26T03:30:02Z
task-commits:
  task1-red: 7737eee
  task1-green: 633a322
  task2-red: f3b4ef0
  task2-green: 8f24bc1
---

# Quick Task 261125-q7g: gltfast Material Dialect Inspection Summary

**The NAMER SourceInspector now reads the gltfast material dialect (glTF/PbrMetallicRoughness property names, glTF metallic-1/roughness-1 scalar defaults, factor conventions) and the uploads remap glTF channel layouts (metallic B -> R, roughness G -> smoothness A; occlusion R -> G) into the Unity layout the kernels already consume — a gltfast GLB keeps its color and PBR data instead of collapsing to the 256x256 white fill, with the Unity dialect byte-identical and the normal path pinned by a derived parity test with zero shader changes.**

## Root Cause (confirmed, locked decision 2)

`SourceInspector.ReadGeneric` scans only Unity property names (`_BaseMap`, `_MetallicGlossMap`, ...), so every glTF-named property (`baseColorTexture`, `metallicRoughnessTexture`, ...) read null; `ProcessCoreAsync` then fell to `DefaultBaseResolution` + `WhiteFill` — the 256x256 pure-white base.

## Gate Results (honest)

| Gate | Result | Detail |
|------|--------|--------|
| Task 1 RED | FAIL (by design, ran) | Bundled-Roslyn Tests compile: CS0103 `NamerMaterialDialect` not found + CS1061 no `Dialect` field — the dialect API cannot exist pre-GREEN. Behavioral RED is the confirmed root cause itself (ReadGeneric scans only Unity names) |
| Task 1 GREEN compile | PASS (ran) | Both assemblies 0 errors 0 warnings |
| Task 2 RED | FAIL (by design, ran) | Bundled-Roslyn Tests compile: CS0246 `NamerUploadRemap` not found in the new NamerGltfUploadTests |
| Task 2 GREEN compile | PASS (ran) | Both assemblies 0 errors 0 warnings |
| Normal parity math oracle | PASS (ran) | Float64 oracle of `PackSurface`/`UnpackSurface` over the composite `_UNPACK_NORMAL` upload texel for all 4 unit-shell AuthoredTexels: dot >= 1 - 1.5e-8 (tolerance 1e-3) — derivation verified as-derived, no re-derivation needed |
| Linkage greps | PASS (ran) | `HasProperty("baseColorTexture")` x1 in SourceInspector; `Gltf*Keyword` consts x6 in pipeline; `_GLTF_MR`/`_GLTF_AO` x4 in shader; both `NamerMaterialDialect.Gltf` call-site ternaries at the AO and MR uploads |
| Compile harness | PASS (ran) | Unity 6000.0.82f1 bundled Roslyn (csc.dll via NetCoreRuntime dotnet, DOTNET_ROOT set) against the csproj reference closure, REAL assembly names GraffitiEntertainment.Namer.Editor (36 sources) / GraffitiEntertainment.Namer.Tests.Editor (47 csproj + 1 new source) against the FRESH Editor dll. `Temp/quick-261125-q7g-compile/build.py` (Temp/ is gitignored) |
| Targeted EditMode run (SourceInspectorTests + NamerNormalUploadTests + NamerGltfUploadTests) | DEFERRED | No unity-mcp relay in this session (port probe negative) and the interactive editor holds the project lock — p9 / 04.2-P04 / 04.3-02 precedent; deferred to the orchestrator's live regression gate. NOT claimed as passed |
| Manual acceptance (Neo Astroflare GLB: colored 2048x2048 base; Neo-T-Pose byte-identical regression) | User-owned | The REAL gate per the plan's <verification> — the user's editor holds the project lock |

## What Was Done

### Task 1 — glTF dialect in the inspector — commits 7737eee (RED) + 633a322 (GREEN)

RED: `Gltf_RecordsMapsScalarsAndDialect` (full property mapping + factors + strength/scale/cutoff + Dialect assert + neither the "No PBR maps" nor the "Unsupported shader" warning) and `Gltf_NoMap_FallbacksUseGltfDefaults` (bare material: Metallic 1 / Smoothness 0 / Roughness 1 — glTF defaults, NOT Unity's 0/0.5 — and the D-07 notice DOES fire), plus a `HasWarning` helper in the file's existing style.

GREEN (minimal shape):
- `NamerMaterialDialect { Unity = 0, Gltf = 1 }` with a Doxygen header naming the channel conventions each selects; `public NamerMaterialDialect Dialect = NamerMaterialDialect.Unity;` — inline default per the AoStageEnabled field-initialization convention, so every existing construction path (window, NamerProcessor, tests) is byte-identical until the glTF reader sets it.
- `InspectMaterial`: `else if (material.HasProperty("baseColorTexture")) { ReadGltf(material, result); }` after IsStandard, before the generic fallback. The gate covers Built-In, URP and ShaderGraph variants (same reference names, verified in the plan). No "Unsupported shader" warning — supported dialect.
- `ReadGltf`: line-per-field mirror of ReadUrpLit, all reads through the guarded `TryGet*` helpers (unlit / specular-glossiness materials routing in through the same gate degrade to neutral defaults instead of throwing — documented in the method header). Mapping: baseColorTexture/factor -> BaseMap/BaseColor(white), normalTexture/_scale -> NormalMap/BumpScale(1), metallicRoughnessTexture -> MetallicGlossMap, metallicFactor -> Metallic(1), roughnessFactor -> Smoothness as `map ? 1f : 1f - roughnessFactor`(1), SmoothnessTextureChannel = 0, occlusionTexture/_strength -> OcclusionMap/OcclusionStrength(1), emissiveTexture/factor -> EmissionMap/EmissionColor(black), alphaCutoff -> Cutoff(0.5), SurfaceType keeps the opaque 0f prelude. ONE honest-disclosure warning when an MR map meets a non-default factor (Mathf.Approximately checks): glTF multiplies texels by factors, NAMER's map-wins kernel convention approximates them — the map still transfers (D-07 clause 0). Known limitation recorded in the doc header: transparent / alpha-tested glTF materials stay opaque-surface.
- ReadUrpLit / ReadStandard / ReadGeneric / FinalizeInspection untouched.

### Task 2 — glTF upload remaps — commits f3b4ef0 (RED) + 8f24bc1 (GREEN)

RED: new `NamerGltfUploadTests.cs` (GPU-guarded with the D-15 GraphicsDeviceType.Null Assert.Ignore pattern; UploadAndRead helper copied small — it is private to NamerNormalUploadTests; probe texel at (1,1) of an 8x8 Point-filtered source):
- `Upload_GltfMetallicRoughness_RemapsChannelsForKernel`: texel (0.3, 0.6, 0.8, 1) -> (0.8, 0, 0, 0.4) — r <- metallic(B), a <- smoothness(1-G).
- `Upload_GltfOcclusion_MovesRedIntoGreen`: texel (0.35, 0.9, 0.2, 1) -> (0.35, 0.35, 0.35, 1) — R replicated to RGB.
- `Upload_None_IsRawCopy_NoRegression`: the MR-shaped source through None stays verbatim.
Plus the GPU-FREE pure-C# parity pin appended to `NamerNormalUploadTests.cs`: `Upload_UnpackNormal_GltfTexel_DecodesToGltfastTangentNormal` — for every AuthoredTexels unit-shell texel, `PackSurface(float3(x, 1-y, z), ...)` -> `UnpackSurface` returns gltfast's NormalInTangentSpace normal (dot >= 1 - 1e-3), citing the derivation in its doc header.

GREEN (minimal shape):
- `NamerRawCopy.shader`: `#pragma multi_compile _ _GLTF_MR` + `#pragma multi_compile _ _GLTF_AO`, two additive fragment blocks after `_UNPACK_NORMAL` — `_GLTF_MR: c = float4(c.b, 0.0, 0.0, 1.0 - c.g);` (mirrors gltfast's own MetallicGloss `.bg` swizzle; G/B dead downstream; linear data map, never combines with _REENCODE_SRGB) and `_GLTF_AO: c = float4(c.rrr, c.a);` (every NAMER AO consumer reads G). Existing keywords' blocks byte-identical.
- `NamerComputePipeline.cs`: namespace-level `internal enum NamerUploadRemap { None = 0, UnpackNormal = 1, GltfMetallicRoughness = 2, GltfOcclusion = 3 }` (NamerDipSource precedent — tests reference it unqualified) + `GltfMetallicRoughnessKeyword` / `GltfOcclusionKeyword` consts. The core `Upload` body moved into the enum overload enabling/disabling all four keywords per the existing pattern; the bool overload delegates (`unpackNormal ? UnpackNormal : None`) so ProcessCoreAsync's normal upload and NamerNormalUploadTests compile unchanged; the 3-arg overload delegates None.
- ProcessCoreAsync (the ONLY pipeline edits): the authored AO upload and the MR upload gain the remap argument via `inspection.Dialect == NamerMaterialDialect.Gltf && inspection.<Map> != null ? NamerUploadRemap.Gltf<...> : NamerUploadRemap.None` — map-null MUST select None (neutral fills are Unity-layout/channel-uniform). Normal upload (unpackNormal: true), the WhiteFill fallback uploads, and the shouldExtract gate untouched.

## Why the normal path needed no change (derived, per <normal_derivation>)

gltfast renders its normal as `n.xy = texel.xy * 2 - 1` (both Built-In and ShaderGraph variants; no Y flip; plain RGB import). NAMER's RawCopy `_UNPACK_NORMAL` stores `g_up = 1 - g_src`, `r_up = r` (alpha 1 for plain RGB), z rebuilt; the composite decode un-flips green (`n.y = 1 - p.y * S`), so the net decoded `n.y = 2*g_src - 1` — exactly gltfast's — and `n.x = 2*r - 1`, z rebuilt identically. The "OpenGL convention" flip the forensics flagged lives in the UV/tangent-frame relationship gltfast reconciles at import; NAMER consumes the same mesh tangents and the same texture, so texel-level parity with gltfast's formula is the correct target and the existing variant delivers it. Pinned by `Upload_UnpackNormal_GltfTexel_DecodesToGltfastTangentNormal`; the float64 oracle confirmed the derivation as-written (dot >= 1 - 1.5e-8 on all four texels) — the test never went RED, so no re-derivation was required.

## Deviations from Plan

**1. [Rule 3 - Blocking] Compile harness needed EXTRA_TEST_SOURCES for the brand-new test file**
- Found during: Task 2 RED compile (first harness run compiled only the csproj-listed sources — NamerGltfUploadTests.cs is absent from the stale Unity csproj until the editor regenerates it).
- Issue: the p9 harness parses the csproj Compile list; a newly created file is invisible to it.
- Fix: added an EXTRA_TEST_SOURCES append (existence-filtered) to the Tests rsp — same harness pattern, one mechanism.
- Files modified: `Temp/quick-261125-q7g-compile/build.py` only (gitignored harness, not part of the repo diff).

No other deviations — the seven planned files are exactly what changed (`git diff --name-only` over the four commits lists precisely them).

## Follow-ups (not blockers)

- `NamerGltfUploadTests.cs` ships without a `.meta` (files_modified lists exactly seven files): Unity generates `NamerGltfUploadTests.cs.meta` on the next editor focus — commit it with the docs/artifact pass or the next code commit so the file joins the Tests asmdef cleanly.
- Targeted EditMode run of SourceInspectorTests + NamerNormalUploadTests + NamerGltfUploadTests deferred to the orchestrator's live regression gate (no relay, project lock held).

## Known Stubs

None — the dialect reader and remaps are fully wired end-to-end (inspection -> upload remap -> kernels); no placeholder data paths.

## Threat Flags

None — no new security-relevant surface beyond the plan's threat model (read-only property reads on trusted project assets, T-q7g-01/02 both accepted in-plan; no new input surface).

## Self-Check: PASSED

- Files: all seven files exist on disk; the four q7g commits contain exactly them (`git diff --name-only 3d6d74a..HEAD`).
- Commits: 7737eee (Task 1 RED), 633a322 (Task 1 GREEN), f3b4ef0 (Task 2 RED), 8f24bc1 (Task 2 GREEN) verified in `git log --oneline` on branch gsd/phase-05.3-reference-decomposition-merged-style-asset.
- Deletion check: `git diff --diff-filter=D --name-only HEAD~1 HEAD` empty for the GREEN commits; no commit deleted tracked files.
- Containment: working tree still shows only the pre-existing dirty user assets plus this SUMMARY; nothing staged; Temp/ harness is gitignored.
