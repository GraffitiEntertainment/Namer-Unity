---
phase: quick-261125-m8n
plan: 01
status: complete
subsystem: shader-decode
tags: [unity, editor, roughness, decode-time-bias, uat-slider, editmode-tests]

# Dependency graph
requires:
  - D-06 _RoughnessOffsetMap additive compose in NamerSurface.hlsl InitializeNamerSurfaceData (the single saturate the bias joins)
  - NamerProcessorSettings EditorPrefs persistence + clamp-on-read precedent (CoverageTarget)
  - NamerMaterialInspection carrier convention (identity-default inline fields, AoUnmultiplyStrength settings copy in NamerProcessor)
  - AssetGenerator.WriteMaterial string-literal SetFloat cluster
  - NamerEditorWindow ApplyDebugGates transient no-SetDirty discipline + dip-switch immediate-apply precedent
provides:
  - half _RoughnessBias in UnityPerMaterial, composed as saturate(roughness + offsetMap.r + _RoughnessBias) BEFORE the _DbgEnableRoughness gate — the one owner of the decode+bias math
  - _RoughnessBias("Roughness Bias", Range(-0.5, 0.5)) = 0.0 visible shader property (legacy byte-identity)
  - NamerEditorConstants Default/Min/Max RoughnessBias (0 / -0.5 / 0.5)
  - NamerProcessorSettings.RoughnessBias EditorPrefs persistence with clamp-on-read
  - NamerMaterialInspection.RoughnessBias carrier (identity-0 inline default) + the single NamerProcessor settings copy (shared by Process and ProcessAsync)
  - AssetGenerator .mat persistence of _RoughnessBias beside _AoUnmultiplyStrength
  - Processor-window "Roughness Bias" slider in the Roughness Extraction section — live immediate apply (no MarkDirty, no debounce, no recompute)
affects: [NAMER runtime decode (all passes using InitializeNamerSurfaceData), generated .mat serialization, Processor window UX]

key-files:
  created:
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerRoughnessBiasTests.cs
  modified:
    - Packages/com.graffitientertainment.namer/Shaders/NamerSurface.hlsl
    - Packages/com.graffitientertainment.namer/Shaders/NAMER.shader
    - Packages/com.graffitientertainment.namer/Editor/NamerEditorConstants.cs
    - Packages/com.graffitientertainment.namer/Editor/Settings/NamerProcessorSettings.cs
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/NamerSourceModel.cs
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/NamerProcessor.cs
    - Packages/com.graffitientertainment.namer/Editor/Generation/AssetGenerator.cs
    - Packages/com.graffitientertainment.namer/Editor/UI/NamerEditorWindow.cs

key-decisions:
  - "Bias composes INSIDE the existing D-06 saturate (one clamp point, additive identity at 0), BEFORE the _DbgEnableRoughness gate so the debug bisect compares neutral vs effective roughness — plan design decision 1, implemented verbatim"
  - "No ChannelView/DebugView mirror: those shaders call NAMER_DECODE_SURFACE directly and stay bias-free exactly as they are offset-map-free; an undeclared material float reads 0 = neutral (plan decision 2, zero shader files beyond NAMER.shader/NamerSurface.hlsl touched)"
  - "Window apply is transient (no EditorUtility.SetDirty, no MarkDirty, no debounce): decode-time uniform, live like the metallic/emissive dip switches — the on-disk .mat keeps exactly what Process wrote until the next Process persists the slider value"
  - "Slider placed inside the Roughness Extraction disabled group (inspection == null || _busy) after the dip-source HelpBoxes; persists to EditorPrefs on change so the window and Process agree"

# Metrics
duration: 4min
completed: 2026-11-26T04:22:06Z
task-commits:
  task1-red: 560baf4
  task2-green-shader-settings: 5cd1baa
  task3-green-wiring-slider: ab865d8
---

# Quick Task 261125-m8n: Roughness Bias Control Summary

**A decode-time Roughness Bias control: a scalar offset composed into NamerSurface.hlsl's roughness decode inside the existing offset-map saturate (saturate(roughness + offsetMap.r + _RoughnessBias), before the debug gate), exposed as a live no-recompute slider in the Processor window's Roughness Extraction section (Range -0.5..0.5, positive = rougher = softer specular), persisted via EditorPrefs with clamp-on-read, and written onto the generated .mat by AssetGenerator — default 0 renders and serializes byte-identically, and the packed surface PNG is never re-baked for any bias value (pinned by test).**

## Gate Results (honest)

| Gate | Result | Detail |
|------|--------|--------|
| Task 1 grep (three named tests present) | PASS (ran) | Count == 3 for the test-name disjunction in NamerRoughnessBiasTests.cs |
| Task 2 grep (CBUFFER half decl, single saturate compose line, shader property, 3 constants, clamp-on-read getter) | PASS (ran) | All five sub-gates green |
| Task 3 grep (processor copy x1, generator SetFloat x1, window funnel x4, carrier field x1, no MarkDirty within 6 lines of the slider label) | PASS (ran) | All five sub-gates green |
| Bundled-Roslyn compile, GraffitiEntertainment.Namer.Editor | PASS (ran) | 36 sources, 272 refs, 125 defines — 0 errors, 0 warnings (exit 0) |
| Bundled-Roslyn compile, GraffitiEntertainment.Namer.Tests.Editor | PASS (ran) | 47 csproj sources + 1 extra new source (EXTRA_TEST_SOURCES per the plan's q7g-harness recipe) against the FRESH Editor dll — 0 errors, 0 warnings (exit 0). Harness at `Temp/quick-261125-m8n-compile/build.py` (Temp/ is gitignored) |
| Task 1 RED compile check | NOT RUN (plan: "after Task 1 ... if desired") | The RED commit 560baf4 references `DefaultRoughnessBias` / `RoughnessBias` / `MaxRoughnessBias` members that do not exist at that commit — structurally non-compiling RED by construction; the compile gate ran once over the finished tree instead |
| HLSL syntax (NamerSurface.hlsl + NAMER.shader) | DEFERRED | Roslyn cannot compile HLSL. Verification is the user's live editor recompile on project reopen. NOT claimed as passed |
| Targeted EditMode run (NamerRoughnessBiasTests) | DEFERRED | No unity-mcp relay in this session and the interactive editor holds the project lock — p9 / q7g / k4d precedent; deferred to the orchestrator's live regression gate. NOT claimed as passed |
| Test-file .meta | FOLLOW-UP | `NamerRoughnessBiasTests.cs.meta` does not exist yet — Unity generates it on the next editor focus. Orchestrator commits it as a chore (q7g precedent); never hand-written |

## What Was Done

### Task 1 — contract tests, RED — commit 560baf4

New `NamerRoughnessBiasTests.cs` (namespace GraffitiEntertainment.Namer.Tests), mirroring the AO round-trip test file's shapes:

- `ShaderRoughnessBias_DefaultsToNeutralZero` ([Test]): Shader.Find loads, FindPropertyIndex("_RoughnessBias") >= 0, a fresh `new Material(shader)` reads GetFloat == 0.0f — try/finally DestroyImmediate.
- `Settings_RoughnessBias_RoundTripsAndClampsOnRead` ([Test]): the one EditorPrefs key snapshotted (HasKey + saved value) and restored in try/finally; after DeleteKey the getter returns DefaultRoughnessBias; setter 0.3f round-trips through a fresh instance; a raw out-of-range SetFloat(key, 7f) reads back clamped to MaxRoughnessBias.
- `GeneratedMaterial_PersistsRoughnessBias_PackedSurfaceUntouched` ([UnityTest], ComputeAvailable-gated with Assert.Ignore): two full 64x64 generation runs (solid gray RGBA32 linear base) with RoughnessBias 0f vs 0.3f — distinct material names (NamerBiasNeutralPersist / NamerBiasValuedPersist) AND distinct Generate subfolders (BiasNeutral / BiasValued under Assets/NAMER_Tests_Temp, both created in EnsureTempFolder) so OverwriteGenerated=false never trips; each reloaded .mat asserts GetFloat("_RoughnessBias") == 0f / 0.3f; the two packed surface PNGs (asset.SurfaceTexturePath, File.ReadAllBytes) assert equal length AND CollectionAssert.AreEqual byte-identity — pinning that the bias never re-bakes the packed texture. try/finally with ReleaseResult per run, pipeline.Dispose + DeleteAsset(TempFolder) + Destroy in the outer finally.
- Named constants throughout (WorkingSize, RoughnessBiasValue, OutOfRangeBiasValue, the key string, folder/material names); Doxygen headers on every test and the class; verify-grep literals kept out of comment prose (p9 lesson).

### Task 2 — shader math + constants + settings — commit 5cd1baa

- `NamerSurface.hlsl`: `half   _RoughnessBias;` in UnityPerMaterial immediately after `_AoUnmultiplyStrength` (column-aligned); the D-06 compose line is now `roughness = saturate(roughness + SAMPLE_TEXTURE2D(_RoughnessOffsetMap, sampler_RoughnessOffsetMap, uv).r + _RoughnessBias);` with the comment block extended: additive composition inside the single saturate, default 0 = additive identity = byte-identical decode, applied BEFORE the _DbgEnableRoughness gate so the debug bisect compares neutral vs effective roughness. NAMER_DECODE_SURFACE and the Meta-pass call site untouched.
- `NAMER.shader`: `_RoughnessBias("Roughness Bias", Range(-0.5, 0.5)) = 0.0` after the _AoUnmultiplyStrength block, with a comment covering decode-time semantics, legacy byte-identity, packed-surface-never-modified, and who writes it.
- `NamerEditorConstants.cs`: DefaultRoughnessBias = 0f, MinRoughnessBias = -0.5f, MaxRoughnessBias = 0.5f beside DefaultRoughnessExtractStrength, each with Doxygen.
- `NamerProcessorSettings.cs`: `RoughnessBiasKey = "NamerProcessor.RoughnessBias"` const + `RoughnessBias` property — getter `Mathf.Clamp(EditorPrefs.GetFloat(RoughnessBiasKey, DefaultRoughnessBias), MinRoughnessBias, MaxRoughnessBias)` (CoverageTarget clamp-on-read precedent so the window preview and Process always agree), setter SetFloat.

### Task 3 — carrier, Process copy, .mat persistence, window slider — commit ab865d8

- `NamerSourceModel.cs`: `public float RoughnessBias = 0f;` beside RoughnessOffsetMap with the identity-default comment (shipped value arrives via settings, never SourceInspector).
- `NamerProcessor.cs`: `inspection.RoughnessBias = settings.RoughnessBias;` immediately after the AoUnmultiplyStrength copy — the single site shared by Process and ProcessAsync (window RunProcess covered).
- `AssetGenerator.cs` WriteMaterial: `material.SetFloat("_RoughnessBias", inspection.RoughnessBias);` immediately after the _AoUnmultiplyStrength write, one-line comment (decode matches preview; legacy materials keep the shader's neutral 0).
- `NamerEditorWindow.cs` (7 insertions): RoughnessBiasId property-to-ID beside AoUnmultiplyStrengthId; `_roughnessBias` field defaulting to DefaultRoughnessBias; `_roughnessBias = _settings.RoughnessBias;` in RebuildInspection's settings-load block; `inspection.RoughnessBias = _roughnessBias;` in RecomputePreview's inspection block; `ApplyRoughnessBias();` after the `_namerMaterial.SetFloat(AoUnmultiplyStrengthId, ...)` line in RecomputePreview and after ApplyPreviewPostLook() in ResolveGeneratedPreview (a loaded generated .mat reflects the current setting); the new private `ApplyRoughnessBias()` after ApplyDebugGates — null-guarded SetFloat on `_namerMaterial` and `_generatedMaterial`, Doxygen citing the ApplyDebugGates transient no-SetDirty discipline; and the "Roughness Bias" EditorGUILayout.Slider in DrawRoughnessExtractionSection after the dip-source HelpBoxes, before EndDisabledGroup — on change: update field, write `_settings.RoughnessBias`, call the apply funnel, `_afterPanelState.MarkTweaking()`, Repaint() — deliberately NO MarkDirty and NO debounce (decode-time uniform, live like the metallic/emissive dip switches; the full tooltip states positive/negative semantics, live+After-pane application, .mat write on Process, packed surface untouched, default-0 byte-identity).

## Deviations from Plan

**1. [Instruction mismatch, resolved in favor of the plan] files_modified count**
- Found during: pre-execution reconciliation.
- Issue: the launching instruction enumerated "8 files" (omitting NamerEditorWindow.cs), but the plan's `files_modified` frontmatter lists 9 and Task 3's action + verify gate require the NamerEditorWindow.cs insertions (the slider, the funnel, the x4 gate) — the feature cannot ship without them.
- Resolution: followed the plan exactly ("follow it exactly" is the pinned directive); all 9 plan-listed files and nothing else were modified (`git diff --stat 560baf4~1..ab865d8 -- Packages/` lists exactly them). Flagged here so the orchestrator can reconcile its file list before the docs commit.

**2. [Rule 3 - Blocking, pre-planned] Compile harness needed EXTRA_TEST_SOURCES**
- The q7g harness copy with EXTRA_TEST_SOURCES pointed at NamerRoughnessBiasTests.cs — exactly the recipe the plan's <verification> prescribes for brand-new test files absent from the stale Unity csproj. Not an unplanned change; recorded because the harness itself is the only non-repo artifact (Temp/, gitignored).

No other deviations — the nine planned files are exactly what changed.

## Follow-ups (not blockers)

- `NamerRoughnessBiasTests.cs.meta` does not exist yet: Unity generates it on the user's next editor focus — commit it as a separate chore (`chore(quick-261125-m8n): Unity-generated .meta for NamerRoughnessBiasTests`), q7g precedent. Never hand-write it.
- Targeted EditMode run of NamerRoughnessBiasTests deferred to the orchestrator's live regression gate (no relay; project lock held by the interactive editor).
- HLSL syntax verification deferred to the user's editor recompile on project reopen.

## REAL acceptance (user-owned, on editor reopen)

Processor window -> Roughness Extraction foldout -> drag "Roughness Bias" positive -> specular softens LIVE on the preview (and the After pane when generated assets exist) with no recompute churn; Process -> the generated .mat inspector shows Roughness Bias carrying the slider value; a default-0 session leaves renders and generated .mat values byte-identical to today.

## Known Stubs

None — the bias is fully wired end-to-end (slider -> EditorPrefs -> NamerProcessor copy -> inspection -> shader decode + .mat write -> live preview apply); no placeholder data paths.

## Threat Flags

None — no new network/auth/file-access surface; the change is a shader scalar, an EditorPrefs float, and in-memory material writes on project-local assets.

## Self-Check: PASSED

- Files: all nine plan-listed files exist on disk; `git diff --name-only 560baf4~1..ab865d8` lists exactly them (277-line new test file + 8 modified).
- Commits: 560baf4 (Task 1 RED), 5cd1baa (Task 2), ab865d8 (Task 3) verified in `git log --oneline` on branch gsd/phase-05.3-reference-decomposition-merged-style-asset.
- Deletion check: `git diff --diff-filter=D --name-only` empty for all three commits; no commit deleted tracked files.
- Containment: nothing staged; working tree still shows only the pre-existing dirty user assets (manifest.json / packages-lock.json / NAMERGenerated / models — untouched by this task); the Temp/ harness is gitignored.
