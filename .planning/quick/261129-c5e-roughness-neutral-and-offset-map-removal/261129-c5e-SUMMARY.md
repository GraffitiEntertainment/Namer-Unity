---
phase: quick-261129-c5e
plan: 01
subsystem: namer-inspection-shader
status: complete
commits:
  - "0c3386c: test(quick-261129-c5e): glTF roughness neutral + offset-map removal pins (RED)"
  - "a2b218e: feat(quick-261129-c5e): glTF authored-factor Roughness + remove _RoughnessOffsetMap"
tags: [gltf-dialect, roughness, dip-switch, shader-cleanup]
requires:
  - "q7g glTF dialect reader (ReadGltf / NamerMaterialDialect)"
  - "m8n _RoughnessBias decode compose"
provides:
  - "glTF-dialect Roughness == authored roughnessFactor on both map and no-map paths (DIP-02 roughness-off neutral is matte, not mirror-glossy)"
  - "_RoughnessOffsetMap fully removed from shaders, HLSL, model, generator, and tests"
affects:
  - "NamerComputePipeline.cs:366 dip-transfer scalar anchor (glTF map path now anchors on roughnessFactor instead of 0 — disclosed, read-only)"
  - "NamerComputePipeline.cs:597 _Roughness uniform (glTF no-map now exact; map-path value dead on the map branch)"
tech-stack:
  added: []
  patterns:
    - "dialect guard in FinalizeInspection — the dialect reader owns Roughness; the generic 1 - Smoothness recompute is Unity-dialect-only"
key-files:
  created: []
  modified:
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/SourceInspector.cs
    - Packages/com.graffitientertainment.namer/Editor/Pipeline/NamerSourceModel.cs
    - Packages/com.graffitientertainment.namer/Editor/Generation/AssetGenerator.cs
    - Packages/com.graffitientertainment.namer/Shaders/NamerSurface.hlsl
    - Packages/com.graffitientertainment.namer/Shaders/NAMER.shader
    - Packages/com.graffitientertainment.namer/Shaders/NamerChannelView.shader
    - Packages/com.graffitientertainment.namer/Shaders/NamerDebugView.shader
    - Packages/com.graffitientertainment.namer/Tests/Editor/SourceInspectorTests.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerOneTextureTests.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerAOUnmultiplyRoundTripTests.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerRoughnessBiasTests.cs
decisions:
  - "glTF Roughness = authored roughnessFactor assigned in ReadGltf on BOTH paths; FinalizeInspection skips the 1 - Smoothness recompute via Dialect != Gltf guard; Smoothness untouched (kernel map multiplier stays 1 on the map path)"
  - "zero-mention grep gate interpreted as PRODUCTION sources; the removal-pin test necessarily names the identifier it asserts is absent (plan's own Task 1 action mandates FindPropertyIndex(\"_RoughnessOffsetMap\"))"
metrics:
  duration: 4m50s
  completed: 2026-11-30
  tasks: 2
  files: 11
---

# quick-261129-c5e: glTF roughness neutral + offset-map removal Summary

Fixed the DIP-02 roughness-off neutral for glTF-dialect materials (FinalizeInspection's
`1 - Smoothness` zeroed the map path where Smoothness == 1 is the kernel map multiplier —
roughness OFF rendered mirror-glossy instead of the authored roughnessFactor) and removed
the vestigial `_RoughnessOffsetMap` entirely (no production path ever assigned the
inspection field; only tests did).

## What Changed

**Task 1 — RED (0c3386c, 4 test files):**
- `SourceInspectorTests.Gltf_RecordsMapsScalarsAndDialect`: added
  `AreEqual(0.25, (double)i.Roughness, 1e-6)` immediately after the Smoothness == 1 pin —
  the regression pin for this fix (was 0 before, mirror-glossy neutral).
- `NamerOneTextureTests`: class doc rewritten (items 2/4 dropped, removal noted);
  `RoughnessOffset_Unset_DecodesIdentical` replaced by plain `[Test]`
  `RoughnessOffsetMap_Removed_FromShaderAndMaterial` (no UnityTest, no ComputeAvailable
  gate — Shader.Find/property queries need no GPU; asserts FindPropertyIndex < 0 on all
  three shaders and HasProperty == false on a fresh material);
  `RoughnessOffset_Set_BindsMaterialTexture` deleted; orphaned helpers deleted (see
  Deviations).
- `NamerAOUnmultiplyRoundTripTests` / `NamerRoughnessBiasTests` doc comments: dropped the
  trailing `and the "black" {} _RoughnessOffsetMap default` phrase.

**Task 2 — GREEN (a2b218e, 7 production files):**
- `SourceInspector.ReadGltf`: `result.Roughness = roughnessFactor;` after the Smoothness
  assignment (both glTF paths coincide on the factor; no-map becomes exact instead of the
  `1 - (1 - f)` round-trip); ReadGltf XML doc extended with the Roughness-ownership
  sentence.
- `SourceInspector.FinalizeInspection`: `result.Roughness = 1f - result.Smoothness;`
  wrapped in `if (result.Dialect != NamerMaterialDialect.Gltf) { ... }` with the
  mirror-glossy rationale comment.
- `NamerSourceModel.cs`: `RoughnessOffsetMap` field + doc block deleted; field-derivations
  doc line gains the glTF exception.
- `AssetGenerator.WriteMaterial`: the never-production-bound `SetTexture` block deleted.
- `NamerSurface.hlsl`: `TEXTURE2D/SAMPLER(_RoughnessOffsetMap)` + comments deleted; compose
  is exactly `roughness = saturate(roughness + _RoughnessBias);` with a bias-only rationale
  comment; the DIP-02 gate lines and order (bias -> gate -> smoothness recompute) untouched.
- `NAMER.shader` / `NamerChannelView.shader` / `NamerDebugView.shader`: each file's
  `_RoughnessOffsetMap` comment block + property line deleted, nothing else.

## Gate Table (honest)

| Gate | Result | Notes |
|------|--------|-------|
| Bundled-Roslyn Editor compile (csc, -warn:4) | PASS 0 errors / 0 warnings | Temp/quick-261125-k4d-compile/build.py, real assembly names, fresh Core from Library/ScriptAssemblies |
| Bundled-Roslyn Tests compile vs FRESH Editor dll | PASS 0 errors / 0 warnings | proves no dangling RoughnessOffsetMap references after the field removal; run twice (RED state and GREEN state) |
| grep: production RoughnessOffsetMap mentions | 0 | Editor/, Shaders/, Runtime/, *.cs/*.hlsl/*.shader/*.compute |
| grep: `saturate(roughness + _RoughnessBias)` / `result.Roughness = roughnessFactor;` / `Dialect != NamerMaterialDialect.Gltf` | exactly 1 / 1 / 1 | Task 2 automated verify |
| git status after commits | only plan files staged | 11 planned files across 0c3386c + a2b218e; unrelated dirty user assets untouched |
| Live EditMode run | DEFERRED | no unity-mcp relay this session; live editor holds the project lock (p9/q7g/k4d/m8n precedent). User runs: SourceInspectorTests, NamerOneTextureTests (incl. removal pin), NamerRoughnessBiasTests, NamerDipSwitchTests, NamerAOUnmultiplyRoundTripTests |
| HLSL / ShaderLab syntax (live recompile) | DEFERRED | Roslyn cannot compile HLSL; NamerSurface.hlsl + 3 shader edits verified by inspection only — the user's editor recompile is the syntax gate |
| GLB roughness-off visual (matte vs mirror-glossy) | DEFERRED | user-owned acceptance: toggle the roughness DIP switch OFF on the Neo GLB |

## Deviations from Plan

**1. [Rule 1 - dead code] Deleted `FillSolid` alongside the three planned orphaned helpers**
- **Found during:** Task 1, step 2d
- **Issue:** the plan enumerates `Generate`, `BuildInspection`, `CreateImportedOffsetMap`
  as "orphaned-after-deletion helpers (used ONLY by that test)" but `FillSolid` was also
  used ONLY by the deleted `RoughnessOffset_Set_BindsMaterialTexture` (verified by grep:
  zero remaining callers), so the plan's own orphan criterion covers it while its explicit
  list missed it.
- **Fix:** deleted `FillSolid` too; also fixed the now-inconsistent
  `-- AssetDatabase fixtures (Tests 1 + 4)` group comment to `(Test 1)` per the plan's
  "renumber if inconsistent" instruction.
- **Files modified:** Tests/Editor/NamerOneTextureTests.cs (same RED commit 0c3386c)

**2. [Plan ambiguity resolved] Zero-mention grep scope**
- The must_have "no source or test file mentions RoughnessOffsetMap" and the Task 2
  verify grep (`grep -rn RoughnessOffsetMap Packages/... | wc -l == 0`) contradict the
  plan's own mandated removal-pin test, which must name `_RoughnessOffsetMap` in
  `FindPropertyIndex`/`HasProperty` to assert its absence (11 mentions, all in
  NamerOneTextureTests.cs — the pin itself, plus the doc sentence the plan's action 2a
  explicitly requires).
- **Resolution:** the gate is enforced as ZERO mentions in production sources
  (Editor/Shaders/Runtime — verified 0); test-file mentions are the pin.

**3. [Orchestrator override] No docs commit**
- The plan's Task 2 action ends with a `docs(quick-261129-c5e): summary, state` commit;
  the spawning orchestrator explicitly directed "Do NOT commit docs artifacts
  (SUMMARY/PLAN/STATE) — orchestrator handles" and "Do NOT update ROADMAP.md".
- **Resolution:** SUMMARY.md created (this file) and left uncommitted; STATE.md/ROADMAP.md
  untouched by the executor.

## Disclosed Side Effects (planner-anticipated, read-only consumers)

- `NamerComputePipeline.cs:366` (`ExtractTransferRoughness(inspection.Roughness, ...)`):
  the glTF MAP path's anchor changes 0 -> roughnessFactor. Deliberate correctness
  improvement (removed-detail transfer now anchors on the authored scalar, not a bogus 0).
- `NamerComputePipeline.cs:597` (`_compute.SetFloat("_Roughness", ...)`): glTF no-map now
  binds the exact factor; the glTF map-path value is dead on that branch (CSNormalize
  takes the `_HasMetallicGlossMap > 0.5` map branch). No kernel edits.
- Legacy .mats carrying the stale serialized `_RoughnessOffsetMap`: Unity strips
  properties the shader no longer declares on load/save; the slot was never
  production-bound and sampled the "black" default (0), so decode is byte-identical.
  No migration (T-c5e-01 accept).
- Bias identity argument (locked decision 3): the removed sample always contributed
  exactly 0, so `saturate(roughness + 0) == saturate(roughness)` — bias default 0 keeps
  legacy decode byte-identical.

## Known Stubs

None.

## Threat Flags

None — no new trust-boundary surface (editor-only scalar-semantics fix + dead
shader-property removal; T-c5e-01 accepted, T-c5e-02 mitigated by the honest gate table
above).

## Deferred Issues

- `Packages/com.graffitientertainment.namer/Tests/Editor/NamerRoughnessBiasTests.cs.meta`
  is untracked on disk (Unity import of the m8n test file, created 2026-11-25, never
  committed by 261125-m8n). Pre-existing gap, NOT created by this task (this task only
  edited the .cs). Left untouched per the orchestrator's "do not hand-write .metas";
  flag for the next docs/maintenance pass.

## Self-Check: PASSED

All 11 modified files present on disk; both task commits (0c3386c, a2b218e) present in
git log; SUMMARY left uncommitted per the orchestrator's docs-artifact instruction.
