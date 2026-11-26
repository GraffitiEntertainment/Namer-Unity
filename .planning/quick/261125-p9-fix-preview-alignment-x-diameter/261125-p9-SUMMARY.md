---
phase: quick-261125-p9
plan: 01
status: complete
subsystem: ui
tags: [unity, editor-preview, orthographic-camera, framing, editmode-tests]

# Dependency graph
requires:
  - phase: 04.2-09 preview-framing rework (NamerPreviewRenderer pane/divider architecture)
provides:
  - Pane anchor derives from the yaw circumradius sqrt(extents.x^2 + extents.z^2) of the framed mesh's neutral AABB (widest screen-horizontal footprint under yaw orbit) — used for BOTH the pane anchor and the horizontal fit
  - Zoom scales each pane object about its own screen-space center (anchor exactly proportional to orthographic size, clamp regions included)
  - Neutral-zoom gap of exactly InnerMarginPx measured from the circumradius footprint to the divider
affects: [NamerPreviewRenderer framing/anchor/fit, NamerEditorWindow pan world-units-per-pixel (automatic via OrthographicSizeForAspect), NamerPreviewRendererTests]

key-files:
  created: []
  modified:
    - Packages/com.graffitientertainment.namer/Editor/UI/NamerPreviewRenderer.cs
    - Packages/com.graffitientertainment.namer/Tests/Editor/NamerPreviewRendererTests.cs

key-decisions:
  - "Field renamed _framedHalfWidth -> _framedYawCircumradius (all 4 code sites edited anyway; old name would be actively misleading)"
  - "PaneAnchorWorld clamps _zoomScale with the SAME Mathf.Clamp expression OrthographicSizeForAspect uses — orthoSize = maxFit * clampedZoom makes BOTH anchor terms scale with the clamped zoom, so anchor/orthoSize is constant under zoom including inside the clamp regions"

# Metrics
duration: 7min
completed: 2026-11-26T02:40:03Z
task-commits:
  task1: c569a91
  task2: 01838b9
---

# Quick Task 261125-p9: Fix Preview Alignment (X-Plane Diameter Anchor + Zoom-About-Center) Summary

**Preview pane objects now anchor at the yaw circumradius sqrt(extents.x^2 + extents.z^2) captured at Frame — the widest screen-horizontal footprint under yaw orbit — for both the pane anchor and the horizontal fit, and zoom scales each object about its own screen-space center (anchor exactly proportional to orthographic size, clamp regions included) instead of growing each object outward from the divider.**

## Gate Results (honest)

| Gate | Result | Detail |
|------|--------|--------|
| Task 1 grep gate | PASS (ran) | New names present (`PaneAnchor_ZoomScalesAboutObjectCenter_FixedUnderOrbit`, `PaneAnchor_UsesYawCircumradius_NotNeutralXExtent`, `Frame_FitsYawCircumradiusHoriz_VerticalExtents`); old names/constants/x-extent gap asserts absent (chain exit 0) |
| Task 2 grep gate | PASS (ran) | `_framedHalfWidth` gone from the whole package; `_framedYawCircumradius` at exactly the 4 code sites (decl 92, Frame 419, horizFit 479, PaneAnchorWorld 506); `zoomScale * _framedYawCircumradius` term present; package git diff confined to the two planned files |
| Compile | PASS (ran) — bundled-Roslyn compile-equivalence | Unity 6000.0.82f1 bundled Roslyn (csc.dll 4.3.1 via NetCoreRuntime dotnet, DOTNET_ROOT set) against the csproj reference closure, built to the REAL assembly names: GraffitiEntertainment.Namer.Editor (36 sources, 272+1 refs) then GraffitiEntertainment.Namer.Tests.Editor (47 sources) against the FRESH Editor dll. Zero errors, zero warnings in both. Harness: `Temp/quick-261125-p9-compile/build.py` (Temp/ is gitignored). Live-editor `CompilationPipeline.RequestScriptCompilation` NOT run — no unity-mcp relay in this session |
| Rider get_file_problems | NOT RUN | Rider MCP tools were not exposed to the executor's toolset in this session (only Read/Write/Edit/Bash); the csc `-warn:4` zero-warning compile covers the compilation error/warning gate |
| Targeted EditMode run (GraffitiEntertainment.Namer.Tests.NamerPreviewRendererTests) | DEFERRED | No unity-mcp relay in this session; per the plan's verify section and the 04.2-P04/04.3-02/05.2 precedent, the run is deferred to the orchestrator's live regression gate (interactive editor holds the project lock). NOT claimed as passed |
| Manual visual spot-check | Orchestrator/user-owned | Yaw-orbit a deep mesh (no divider sweep); scroll-zoom (each object magnifies about its own center) |

## What Was Done

### Task 1 — spec tests rewritten to the new contract (RED) — commit c569a91

1. Class-header doc: new contract sentence (anchor at the yaw circumradius captured at Frame; zoom scales each object about its own screen-space center).
2. `Frame_FitsTightAabbWithInnerMargin` renamed to `Frame_FitsYawCircumradiusHoriz_VerticalExtents`: wide-mesh expectations 4.2680f / 9.1457f (from C = sqrt(16.01), 1600.5/375 and 1600.5/175); tall-mesh 2.1622f assert unchanged with the circumradius horizFit (1.1926) in the comment; rotation-invariance block byte-identical.
3. `PaneAnchor_FixedCenter_InnerEdgePinnedAtNeutral_AcrossZoom` rewritten as `PaneAnchor_ZoomScalesAboutObjectCenter_FixedUnderOrbit`: (a) ratio0 = anchor/(ortho*aspect) at neutral; (b) 24-step Zoom(1f) sweep asserting ratio invariance within 1e-4f; (c) 20x Zoom(10f) to the MinZoomScale clamp, ratio still ratio0; (d) Frame reset + 20x Zoom(-10f) to the MaxZoomScale clamp, ratio still ratio0; (e) neutral gap from the circumradius footprint == InnerMarginPx within 1e-3f; (f) the old orbit-invariance block kept verbatim (anchor + both draw-offset components unchanged within 1e-6f after Orbit(35f, 20f)).
4. `GetPaneDrawOffsets_MirrorsDividerAnchor`: gap assert now `anchor - Mathf.Sqrt(4f*4f + 0.1f*0.1f)`; zoom sweep keeps the per-step mirror asserts and replaces the inner-edge-pin assert with the center-stability ratio assert (ratio0 captured before the sweep); GAP-4 AreNotEqual(orthoSize*aspect/2, anchor) guard and orbit block kept; block comments re-derived (clampedZoomScale * circumradius + margin).
5. New `PaneAnchor_UsesYawCircumradius_NotNeutralXExtent` (tall mesh): exact-formula assert (sqrt(1.25) + margin) within 1e-4f, value 1.2261f within 1e-3f, Greater than 1.1082f (the x-only anchor would be 1.1081 — the z depth must contribute); hand derivation in the doc header.

Render-path tests, zoom-clamp test, orbit/pan tests untouched. 10 test methods total in the class (9 [Test] + ... incl. 2 [UnityTest] render tests).

### Task 2 — renderer circumradius anchor + zoom-proportional PaneAnchorWorld (GREEN) — commit 01838b9

Code changes (exactly the four planned sites; everything else in the diff is doc prose):
- Field rename `_framedHalfWidth` -> `_framedYawCircumradius` (declaration, initialized 1f).
- Frame: `float yawCircumradius = Mathf.Sqrt(extents.x * extents.x + extents.z * extents.z);` then the existing degenerate-guard convention `_framedYawCircumradius = yawCircumradius > 0f ? yawCircumradius : 1f;` — `_framedHalfHeight` capture byte-identical.
- OrthographicSizeForAspect horizFit fits `_framedYawCircumradius` (worst-case yaw width); vertFit unchanged (extents.y).
- PaneAnchorWorld: `zoomScale = Mathf.Clamp(_zoomScale, MinZoomScale, MaxZoomScale);` then `return zoomScale * _framedYawCircumradius + InnerMarginPx * (2f * orthoSize / Mathf.Max(rectHeightPx, 1f));` — the SAME clamp expression OrthographicSizeForAspect uses keeps anchor/orthoSize constant under zoom, including inside the clamp regions.

Doc-comment rewrites (prose only): class header, Frame, Render interior comment block, OrthographicSizeForAspect, PaneAnchorWorld, GetPaneDrawOffsets — all state the circumradius anchor + zoom-about-center contract; the inner-edge-pinning/zoom-grows-outward sentences are gone.

Public signatures unchanged; `NamerEditorWindow.cs` untouched (Frame ~526 / OrthographicSizeForAspect ~2158 / Zoom ~2175 call sites signature-stable; its pan world-units-per-pixel conversion automatically tracks the new fit).

## Hand-Derived Number Cross-Check (vs the implemented formulas)

- wideMesh C = sqrt(16.01) = 4.0012498; horizFit 2:1 = 1600.4999/375 = 4.26800 (assert 4.2680f, delta ~2e-7); 1:1 = 1600.4999/175 = 9.14571 (assert 9.1457f).
- tallMesh ortho = vertFit 800/370 = 2.16216 (assert 2.1622f); anchor = 1.1180340 + 10*(2*2.1621622/400) = 1.2261421 (asserts 1.2261f; Greater 1.1082f).
- wideMesh neutral anchor = 4.2146500 = C + 0.2134000; gap assert (anchor - C)*(400/(2*ortho)) = 10 exactly.
- Ratio algebra: anchor(z) = z*C + InnerMarginPx*(2*maxFit*z/H), ortho(z) = maxFit*z => anchor/(ortho*aspect) independent of z (float deviation ~1e-7 << 1e-4 tolerance).
- RED state against the pre-Task-2 renderer is hand-provable: old horizFit 1600/375 = 4.26667 (off by 0.00133 > 1e-3), old tall anchor 1.1081 (fails 1.2261 and the 1.1082 Greater), old anchor's constant extents.x term breaks zoom proportionality, and the old gap from the circumradius measures 9.946 != 10.

## Deviations from Plan

**1. [Rule 1 - Bug] Task-1 grep-gate self-trip reworded**
- Found during: Task 1 verify (first gate run printed no "gate6 ok").
- Issue: my explanatory comment in the rewritten zoom test quoted the literal string `anchor - 4f` ("anchor - 4f would fail — ..."), which trips the plan's `! grep -q "anchor - 4f\|zoomAnchor - 4f"` gate even though the assertion itself was already circumradius-based.
- Fix: reworded the comment to "an extents.x-only gap would FAIL — the depth contributes to the footprint" (same note, no gate-tripping literal). Gate chain then exited 0.
- Files modified: Tests file only (pre-commit).

**2. [Rule 1 - Bug] Stale orbit-comment phrase corrected**
- Found during: Task 1 final review.
- Issue: the orbit-invariance comment in `GetPaneDrawOffsets_MirrorsDividerAnchor` still said "the anchor is the neutral X half-extent captured at Frame" — factually wrong under the new contract.
- Fix: reworded to "the yaw circumradius captured at Frame" (within plan item 4(c)'s "update the block comments" scope; the orbit ASSERTS themselves are untouched).
- Files modified: Tests file only (pre-commit).

**3. [Rule 3 - Blocking] Compile harness needed the Core project-reference**
- Found during: Task 2 compile gate (first csc run failed CS0234 — namespace GraffitiEntertainment.Namer.Core missing in 2 Editor files).
- Issue: the Editor csproj project-references GraffitiEntertainment.Namer.Core, which my first harness draft resolved only for the Tests assembly.
- Fix: resolve `Library/ScriptAssemblies/GraffitiEntertainment.Namer.Core.dll` (untouched by this task) into the Editor compile too; also dropped the response-file-ignored `-noconfig` flag. Both assemblies then compiled clean.
- Files modified: `Temp/quick-261125-p9-compile/build.py` only (gitignored harness, not part of the repo diff).

## Known Stubs

None — no data paths added; pure numeric change.

## Threat Flags

None — no new security-relevant surface beyond the plan's threat model (pure editor-side numeric change; both threats accepted in-plan).

## Self-Check: PASSED

- Files: both modified files exist on disk and are committed (`git log` shows them in the two task commits).
- Commits: c569a91 (Task 1, tests only) and 01838b9 (Task 2, renderer only) verified in `git log --oneline`; commit c569a91/01838b9 exist on branch gsd/phase-05.3-reference-decomposition-merged-style-asset.
- Deletion check: `git diff --diff-filter=D --name-only HEAD~1 HEAD` empty for Task 2; Task 1 deleted no tracked files.
- Containment: repo-wide `git status` shows only the pre-existing dirty user assets plus this SUMMARY; no staged files; Temp/ harness is gitignored.
