---
phase: quick-261125-k4d
plan: 01
status: complete
subsystem: editor-asset-generation
tags: [unity, asyncgpureadback, edit-mode, harvest-window, race-fix]

# Dependency graph
requires:
  - NamerComputePipeline.RequestReadbackAsync seam (EditorApplication.update pump, probe r17 contract 2026-10-02)
  - 05.3 threading architecture (GenerateCoreAsync delegate injection, completed-task contract in Generate)
provides:
  - AssetGenerator pair seam (ReadBackPairSync / ReadBackPairAsync / FinishReadBackPair) returns OWNED managed (byte[] surface, byte[] encodedBase) harvested inside each request's own await continuation — no AsyncGPUReadbackRequest struct crosses a continuation boundary
  - Single baseEncodeRt release site (GenerateCoreAsync try/finally) owning the temporary on success, pair failure, and residual failure
  - Single home for the pair error gate + "GPU readback failed while generating NAMER assets; no files were written." message (FinishReadBackPair)
affects: [AssetGenerator.Generate/GenerateAsync consumers (NamerProcessor.cs — signatures unchanged, compiles untouched), NamerAsyncEquivalenceTests]

key-files:
  created: []
  modified:
    - Packages/com.graffitientertainment.namer/Editor/Generation/AssetGenerator.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerAsyncEquivalenceTests.cs

key-decisions:
  - "Each request is harvested in its OWN await continuation (FinishReadBackPair(await surfaceTask) then FinishReadBackPair(await baseTask)) — NOT check-both-after-both-awaits, which would still read surface's disposed struct at 2048² where the fulfillments straddle editor updates"
  - "Both requests stay ISSUED together before the first await (locked decision 2 — GPU-side pairing and output bytes unchanged); only the harvest timing moved"

# Metrics
duration: 2min
completed: 2026-11-26T04:02:58Z
task-commits:
  task1: 2658ebb
  task2: 222648a
---

# Quick Task 261125-k4d: Readback Pair Harvest Window Summary

**The AssetGenerator pair seam no longer hands AsyncGPUReadbackRequest structs across continuation boundaries: each of the surface/base requests is hasError-gated and copied to owned managed bytes inside its own await continuation (the only window a fulfilled edit-mode request is still alive — Unity 6 disposes it on the next editor update), eliminating the spurious "GPU readback failed while generating NAMER assets; no files were written." at 2048² while keeping outputs byte-identical.**

## Gate Results (honest)

| Gate | Result | Detail |
|------|--------|--------|
| Task 1 grep gate | PASS (ran) | Request-tuple delegate type gone; FinishReadBackPair at exactly the 5 code sites (decl + 2 sync + 2 async calls); pair message exactly once (shared tail only); ReleaseTemporary(baseEncodeRt) exactly once (the finally); GetData&lt;byte&gt; exactly twice (pair tail + residual tail); LoadRawTextureData(surfaceData/baseData) intact; residual message still present (reader untouched); internal widening present; package diff confined to AssetGenerator.cs — chain exit 0 |
| Task 2 grep gate | PASS (ran) | New test present; AssetGenerator.ReadBackPairAsync x2 (call site + the pre-existing accurate doc-list mention) and ReadBackPairSync x2 (call site + doc); bytesPerRgba32Texel named constant; no sleep; package diff confined to the two planned files — chain exit 0 |
| Compile | PASS (ran) — bundled-Roslyn compile-equivalence | Unity 6000.0.82f1 bundled Roslyn (csc.dll via NetCoreRuntime dotnet, DOTNET_ROOT set) against the csproj reference closure INCLUDING the Core project reference (Library/ScriptAssemblies/GraffitiEntertainment.Namer.Core.dll), built to the REAL assembly names: GraffitiEntertainment.Namer.Editor (36 sources, 272+1 refs) then GraffitiEntertainment.Namer.Tests.Editor (47 sources) against the FRESH Editor dll. Zero errors, zero warnings (-warn:4, empty csc output) in both. Harness: `Temp/quick-261125-k4d-compile/build.py` (p9 recipe adapted; Temp/ is gitignored) |
| Targeted EditMode run (GraffitiEntertainment.Namer.Tests.NamerAsyncEquivalenceTests) | DEFERRED | No unity-mcp relay in this session and Unity batch instances are forbidden (the interactive editor holds the project lock); per the plan's verify section and the 04.2-P04 / 04.3-02 / 05.2 / p9 / q7g precedent, the run is deferred to the orchestrator's live regression gate. NOT claimed as passed |
| Manual 2048² acceptance | User-owned | Re-run Process on the Neo Astroflare GLB at 2048² in the open editor: generation must complete, files written, no spurious readback failure (the suite cannot force the race deterministically at 64² test sizes) |

## What Was Done

### Task 1 — pair seam harvests owned bytes (GREEN) — commit 2658ebb

AssetGenerator.cs only:

1. New shared tail `FinishReadBackPair(AsyncGPUReadbackRequest request)` placed immediately after ReadBackPairAsync (mirroring FinishReadBackResidual's placement): hasError gate throwing the byte-identical existing pair message, GetData&lt;byte&gt; view copied into a managed byte[] via CopyTo, view disposed in a finally. Its doc references the "no files were written" contract without quoting the full literal (message stays single-sourced for the grep gate).
2. ReadBackPairSync: widened private → internal (test observability; InternalsVisibleTo in Editor/AssemblyInfo.cs), return type `Task<(byte[] surface, byte[] encodedBase)>`. Issue-both + forcePlayerLoopUpdate + WaitForCompletion-both structure kept; then in-tick harvest via FinishReadBackPair on each request; Task.FromResult of the owned tuple. Completed-task contract comment in Generate stays valid untouched.
3. ReadBackPairAsync: widened to internal, same owned return type. Both requests still ISSUED together before the first await (GPU-side pairing preserved), then `byte[] surfaceBytes = FinishReadBackPair(await surfaceTask); byte[] baseBytes = FinishReadBackPair(await baseTask);` — each check+copy runs inside that request's own continuation, never deferred until after both awaits (deferring reproduces the 2048² race: surface's struct would be read after its next-update disposal). Doc comment states the probe r17 contract, the straddled-updates reason, and the accepted surface-error-throws-before-base-await nuance.
4. GenerateCoreAsync: delegate parameter became `Func<RenderTexture, RenderTexture, Task<(byte[] surface, byte[] encodedBase)>>` (both method-group injection sites adapt automatically and stayed textually unchanged); the consumption block now declares byte[] surfaceData/baseData, deconstructs the awaited seam result inside a try, and releases baseEncodeRt in the finally — the SINGLE release site (was two) covering success, pair failure, and residual failure. Inline hasError gate and both GetData view lines deleted (the gate lives in FinishReadBackPair). D-08 comment block gained the owned-bytes/continuation-window sentence.
5. LoadRawTextureData(surfaceData)/(baseData) now receive the byte[] arrays (byte[] overload — same raw copy, byte-identical texture contents). Doc accuracy pass on the touched members; Generate/GenerateAsync public signatures and "issued together then awaited together" phrasing untouched; ReadBackResidual*/FinishReadBackResidual/kernels/pipeline core byte-untouched.

### Task 2 — contract-pinning coverage — commit 222648a

NamerAsyncEquivalenceTests.cs only: new `ReadBackPairAsync_ReturnsOwnedBytesMatchingBlockingPair` inserted after the ReadBackBytesAsync helper, before the ProcessAsync end-to-end test's doc comment. ComputeAvailable guard with the neighbors' Assert.Ignore message; const size = 64 and const bytesPerRgba32Texel = 4; rtA = CreateGradientBase, rtB = UploadBase with the inverted gradient (1f - v, v, 0.25f, 1f) so the arrays are distinguishable (swapped-tuple guard); async side awaited with the suite's wait-condition pattern and IsFaulted assert with the exception-printing convention; sync side consumed directly via the completed-task contract; CollectionAssert.AreEqual on both tuple elements plus length asserts size * size * bytesPerRgba32Texel; try/finally releases and destroys both RTs per file convention; trailing yield return null. Every existing test, helper, and the doc list at ~line 176 untouched — ProcessAsync_ProducesByteIdenticalTexturesToProcess remains the end-to-end regression pin.

## Deviations from Plan

None — plan executed exactly as written. Both grep gate chains exited 0 on first run; the compile gate passed on the first harness invocation (the p9 Core-project-reference lesson was already baked into the copied recipe).

## Known Stubs

None — no data paths added or mocked.

## Threat Flags

None — no security-relevant surface beyond the plan's threat model (editor-side timing fix only; both register entries accepted in-plan).

## Self-Check: PASSED

- Files: both modified files exist on disk and appear in exactly the two task commits (`git diff --name-only HEAD~2 HEAD` lists only them).
- Commits: 2658ebb (Task 1, AssetGenerator.cs only) and 222648a (Task 2, tests only) verified on branch gsd/phase-05.3-reference-decomposition-merged-style-asset.
- Deletion check: `git diff --diff-filter=D --name-only HEAD~1 HEAD` (and HEAD~2) empty — no tracked files deleted.
- Containment: package tree clean post-commits; repo-wide status shows only the pre-existing unrelated dirty user assets plus this SUMMARY's untracked directory; Temp/ harness is gitignored; docs artifacts intentionally left uncommitted for the orchestrator.
