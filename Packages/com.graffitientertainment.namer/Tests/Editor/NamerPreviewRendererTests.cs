using System.Collections;
using System.Collections.Generic;
using GraffitiEntertainment.Namer.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace GraffitiEntertainment.Namer.Tests
{
    /// <summary>
    /// Pins the 04.2-09 preview-framing rework of <see cref="NamerPreviewRenderer"/>: one
    /// orthographic camera for both panes, one shared yaw+pitch rotation (pitch clamped to
    /// [-89, 89]), zoom as orthographic size, ctrl+drag pan as a camera view-plane strafe,
    /// and a
    /// divider-anchored fit where each pane's object is anchored at the yaw circumradius
    /// sqrt(extents.x^2 + extents.z^2) captured at Frame (the widest screen-horizontal
    /// footprint under yaw orbit), with zoom scaling each object about its own screen-space
    /// center. The render-path test is
    /// graphics-capability-gated (D-15); the framing/zoom/orbit tests are pure logic.
    /// </summary>
    public class NamerPreviewRendererTests
    {
        private const float ZoomSensitivity = 0.05f;
        private const float MinZoomScale = 0.05f;
        private const float MaxZoomScale = 10f;
        private const float MinPitch = -89f;
        private const float MaxPitch = 89f;

        private NamerPreviewRenderer _renderer;
        private readonly List<Object> _cleanup = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            _renderer = new NamerPreviewRenderer();
        }

        [TearDown]
        public void TearDown()
        {
            if (_renderer != null)
            {
                _renderer.Dispose();
                _renderer = null;
            }

            for (int i = _cleanup.Count - 1; i >= 0; i--)
            {
                if (_cleanup[i] != null)
                {
                    Object.DestroyImmediate(_cleanup[i]);
                }
            }

            _cleanup.Clear();
        }

        [Test]
        public void Construction_PreviewCameraIsOrthographic()
        {
            Assert.IsNotNull(_renderer, "renderer must construct");
            Assert.IsTrue(_renderer.IsOrthographic, "the preview camera must be orthographic from construction");
        }

        [Test]
        public void Orbit_AccumulatesYawAndPitch_ClampsPitch_ResetsOnFrame()
        {
            _renderer.Orbit(10f, 5f);
            _renderer.Orbit(-25f, 3f);

            Assert.AreEqual(-15f, _renderer.YawDegrees, 1e-4f, "yaw accumulates unclamped");
            Assert.AreEqual(8f, _renderer.PitchDegrees, 1e-4f, "pitch accumulates within the clamp");

            _renderer.Orbit(0f, 200f);
            Assert.AreEqual(MaxPitch, _renderer.PitchDegrees, 1e-4f, "pitch clamps at +89");

            _renderer.Orbit(0f, -200f);
            Assert.AreEqual(MinPitch, _renderer.PitchDegrees, 1e-4f, "pitch clamps at -89");

            Mesh mesh = CreateBoundsMesh(1f, 2f, 0.5f);
            _renderer.Frame(mesh);
            Assert.AreEqual(0f, _renderer.YawDegrees, 1e-4f, "Frame resets yaw");
            Assert.AreEqual(0f, _renderer.PitchDegrees, 1e-4f, "Frame resets pitch");

            // Orbit(float, float) is the sole rotation API — a Rotate(float) overload is
            // pinned at compile time by its absence (no such member exists on the type).
        }

        [Test]
        public void Pan_AccumulatesOffset_ResetsOnFrame()
        {
            _renderer.Pan(1f, 2f);
            _renderer.Pan(-0.5f, 1f);
            Assert.AreEqual(0.5f, _renderer.PanOffset.x, 1e-4f, "pan x accumulates");
            Assert.AreEqual(3f, _renderer.PanOffset.y, 1e-4f, "pan y accumulates");

            _renderer.Frame(CreateBoundsMesh(1f, 2f, 0.5f));
            Assert.AreEqual(Vector2.zero, _renderer.PanOffset, "Frame resets pan");
        }

        [Test]
        public void Zoom_ClampedScaleFactor_SameWheelDirection()
        {
            _renderer.Zoom(1f);
            Assert.AreEqual(1f / (1f + ZoomSensitivity), _renderer.ZoomScale, 1e-4f,
                "positive scroll (zoom in) must shrink the ortho size by the exponential zoom step");

            // Zoom accumulates multiplicatively (the retired distance zoom's curve), so the
            // opposite wheel direction is probed from a fresh neutral scale via Frame.
            _renderer.Frame(CreateBoundsMesh(1f, 2f, 0.5f));

            _renderer.Zoom(-1f);
            Assert.AreEqual(1f + ZoomSensitivity, _renderer.ZoomScale, 1e-4f,
                "negative scroll (zoom out) must grow the ortho size by the exponential zoom step");

            for (int i = 0; i < 20; i++)
            {
                _renderer.Zoom(10f);
            }

            Assert.AreEqual(MinZoomScale, _renderer.ZoomScale, 1e-4f, "zoom-in must clamp at MinZoomScale");

            for (int i = 0; i < 20; i++)
            {
                _renderer.Zoom(-10f);
            }

            Assert.AreEqual(MaxZoomScale, _renderer.ZoomScale, 1e-4f, "zoom-out must clamp at MaxZoomScale");
        }

        [Test]
        public void Frame_FitsYawCircumradiusHoriz_VerticalExtents()
        {
            // Tight neutral-AABB fit: extents (1, 2, 0.5) -> the vertical half-extent ey=2
            // dominates (horizFit is now the circumradius fit C = sqrt(1.25) = 1.1180 ->
            // 1.1926, still dominated by vertFit 800/370 = 2.1622).
            Mesh tallMesh = CreateBoundsMesh(1f, 2f, 0.5f);
            _renderer.Frame(tallMesh);
            Assert.AreEqual(2.1622f, _renderer.OrthographicSizeForAspect(2f, 400f), 1e-3f,
                "tight AABB: vertical ey=2 dominates (800/370)");

            // extents (4, 0.5, 0.1): the horizontal fit now fits the yaw circumradius
            // C = sqrt(4^2 + 0.1^2) = sqrt(16.01) = 4.0012 — the wide mesh's worst-case
            // screen-horizontal width under yaw orbit — dominating at 2:1 (horizFit
            // 1600.5/375); at 1:1 the pane is 200px wide so the horizontal fit dominates
            // harder (1600.5/175).
            Mesh wideMesh = CreateBoundsMesh(4f, 0.5f, 0.1f);
            _renderer.Frame(wideMesh);
            Assert.AreEqual(4.2680f, _renderer.OrthographicSizeForAspect(2f, 400f), 1e-3f,
                "yaw circumradius fit: wide mesh at 2:1 (1600.5/375)");
            Assert.AreEqual(9.1457f, _renderer.OrthographicSizeForAspect(1f, 400f), 1e-3f,
                "yaw circumradius fit C=sqrt(16.01) in a 200px pane (1600.5/175)");

            // Fit rotation invariance: the neutral-AABB fit is fixed at Frame — anchoring,
            // not fitting, absorbs rotation.
            float before = _renderer.OrthographicSizeForAspect(2f, 400f);
            _renderer.Orbit(45f, 30f);
            Assert.AreEqual(before, _renderer.OrthographicSizeForAspect(2f, 400f), 1e-6f,
                "the neutral-AABB fit is fixed at Frame — anchoring, not fitting, absorbs rotation");
        }

        /// <summary>
        /// Zoom scales each pane's object about its OWN screen-space center: the anchor is
        /// exactly proportional to the orthographic size (anchor / (orthoSize * aspect) is a
        /// zoom invariant), so the object's on-screen x,y center never moves while zooming —
        /// including inside the MinZoomScale/MaxZoomScale clamp regions, which is why
        /// PaneAnchorWorld must clamp _zoomScale with the same expression
        /// OrthographicSizeForAspect uses. At neutral zoom the gap from the yaw circumradius
        /// footprint to the divider is exactly InnerMarginPx. The anchor stays fixed under
        /// orbit (GAP-5).
        /// </summary>
        [Test]
        public void PaneAnchor_ZoomScalesAboutObjectCenter_FixedUnderOrbit()
        {
            Mesh wideMesh = CreateBoundsMesh(4f, 0.5f, 0.1f);
            _renderer.Frame(wideMesh);

            float ratio0 = _renderer.PaneAnchorWorld(2f, 400f)
                / (_renderer.OrthographicSizeForAspect(2f, 400f) * 2f);

            for (int i = 0; i < 24; i++)
            {
                float ortho = _renderer.OrthographicSizeForAspect(2f, 400f);
                float anchor = _renderer.PaneAnchorWorld(2f, 400f);
                Assert.AreEqual(ratio0, anchor / (ortho * 2f), 1e-4f,
                    "zoom must scale the object about its own center — the anchor/orthoSize ratio is invariant");
                _renderer.Zoom(1f);
            }

            // Deep zoom-in drive: 20x Zoom(10f) from the sweep's end clamps zoomScale at
            // MinZoomScale — the ratio must hold in the clamped region too.
            for (int i = 0; i < 20; i++)
            {
                _renderer.Zoom(10f);
            }

            float minClampOrtho = _renderer.OrthographicSizeForAspect(2f, 400f);
            Assert.AreEqual(ratio0, _renderer.PaneAnchorWorld(2f, 400f) / (minClampOrtho * 2f), 1e-4f,
                "the anchor/orthoSize ratio must survive the MinZoomScale clamp");

            // Deep zoom-out drive: 20x Zoom(-10f) (x1.6289 per call) from a fresh Frame
            // clamps zoomScale at MaxZoomScale — the ratio must hold here as well.
            _renderer.Frame(wideMesh);
            for (int i = 0; i < 20; i++)
            {
                _renderer.Zoom(-10f);
            }

            float maxClampOrtho = _renderer.OrthographicSizeForAspect(2f, 400f);
            Assert.AreEqual(ratio0, _renderer.PaneAnchorWorld(2f, 400f) / (maxClampOrtho * 2f), 1e-4f,
                "the anchor/orthoSize ratio must survive the MaxZoomScale clamp");

            // Neutral gap: measured from the CIRCUMRADIUS footprint, not extents.x
            // (an extents.x-only gap would FAIL — the depth contributes to the footprint).
            _renderer.Frame(wideMesh);
            float neutralAnchor = _renderer.PaneAnchorWorld(2f, 400f);
            float neutralOrtho = _renderer.OrthographicSizeForAspect(2f, 400f);
            float circumradius = Mathf.Sqrt(4f * 4f + 0.1f * 0.1f);
            Assert.AreEqual(NamerPreviewRenderer.InnerMarginPx,
                (neutralAnchor - circumradius) * (400f / (2f * neutralOrtho)), 1e-3f,
                "at neutral zoom the gap from the circumradius footprint to the divider is InnerMarginPx");

            _renderer.Frame(wideMesh);
            float anchorBefore = _renderer.PaneAnchorWorld(2f, 400f);
            Vector2 offsetsBefore = _renderer.GetPaneDrawOffsets(2f, 400f);
            _renderer.Orbit(35f, 20f);
            Assert.AreEqual(anchorBefore, _renderer.PaneAnchorWorld(2f, 400f), 1e-6f,
                "the anchor must NOT change under orbit — the center is the first positioning");
            Assert.AreEqual(offsetsBefore.x, _renderer.GetPaneDrawOffsets(2f, 400f).x, 1e-6f,
                "the before offset must NOT change under orbit (fixed first positioning)");
            Assert.AreEqual(offsetsBefore.y, _renderer.GetPaneDrawOffsets(2f, 400f).y, 1e-6f,
                "the after offset must NOT change under orbit (fixed first positioning)");
        }

        [Test]
        public void GetPaneDrawOffsets_MirrorsDividerAnchor()
        {
            // GAP-4 acceptance term: Render draws each pane's object center at ±anchor,
            // where anchor = clampedZoomScale * yawCircumradius + InnerMarginPx * (2*orthoSize/H).
            // The offsets Render consumes are (-anchor, +anchor) — NOT the retired
            // center-anchored placement (±orthoSize*aspect/2). For the wide mesh at 2:1 the
            // divider anchor is ~4.2146 while center-anchored would be ~4.2680, so pinning
            // the returned values here fails if Render (or this method) regresses to
            // centering each pane instead of anchoring at the circumradius.
            const float aspect = 2f;
            const float rectHeightPx = 400f;

            Mesh wideMesh = CreateBoundsMesh(4f, 0.5f, 0.1f);
            _renderer.Frame(wideMesh);

            Vector2 offsets = _renderer.GetPaneDrawOffsets(aspect, rectHeightPx);
            float orthoSize = _renderer.OrthographicSizeForAspect(aspect, rectHeightPx);
            float anchor = _renderer.PaneAnchorWorld(aspect, rectHeightPx);

            Assert.AreEqual(-anchor, offsets.x, 1e-4f, "before pane must draw left of the divider at -anchor");
            Assert.AreEqual(anchor, offsets.y, 1e-4f, "after pane must draw right of the divider at +anchor");
            Assert.AreEqual(-offsets.x, offsets.y, 1e-6f, "the pane draw offsets must be exact negatives");

            Assert.AreEqual(
                NamerPreviewRenderer.InnerMarginPx * (2f * orthoSize / rectHeightPx),
                anchor - Mathf.Sqrt(4f * 4f + 0.1f * 0.1f),
                1e-3f,
                "the anchor must leave exactly InnerMarginPx of world space between the yaw circumradius footprint and the divider");
            Assert.AreNotEqual(
                orthoSize * aspect / 2f,
                anchor,
                "the divider anchor must differ from the retired center-anchored placement (GAP-4 regression guard)");

            // Orbit must NOT change the divider anchor — the anchor is the yaw circumradius
            // captured at Frame (the first positioning), so the draw offsets stay
            // fixed under rotation (GAP-5).
            Vector2 offsetsBefore = _renderer.GetPaneDrawOffsets(aspect, rectHeightPx);
            _renderer.Orbit(35f, 20f);
            Vector2 offsetsAfter = _renderer.GetPaneDrawOffsets(aspect, rectHeightPx);
            float anchorAfter = _renderer.PaneAnchorWorld(aspect, rectHeightPx);

            Assert.AreEqual(offsetsBefore.x, offsetsAfter.x, 1e-6f,
                "orbit must NOT change the before divider anchor (fixed first positioning, GAP-5)");
            Assert.AreEqual(offsetsBefore.y, offsetsAfter.y, 1e-6f,
                "orbit must NOT change the after divider anchor (fixed first positioning, GAP-5)");
            Assert.AreEqual(anchor, anchorAfter, 1e-6f,
                "orbit must NOT change the divider anchor (fixed first positioning, GAP-5)");

            // Zoom sweep: the anchor is proportional to the orthographic size, so each
            // pane object's screen-space center — zoomAnchor / (zoomOrtho * aspect) — must
            // stay fixed at every zoom: zoom magnifies each object about its own center
            // (never centered in the pane, GAP-4).
            _renderer.Frame(wideMesh);
            float ratio0 = _renderer.PaneAnchorWorld(aspect, rectHeightPx)
                / (_renderer.OrthographicSizeForAspect(aspect, rectHeightPx) * aspect);
            for (int i = 0; i < 24; i++)
            {
                float zoomOrtho = _renderer.OrthographicSizeForAspect(aspect, rectHeightPx);
                Vector2 zoomOffsets = _renderer.GetPaneDrawOffsets(aspect, rectHeightPx);
                float zoomAnchor = _renderer.PaneAnchorWorld(aspect, rectHeightPx);

                Assert.AreEqual(-zoomAnchor, zoomOffsets.x, 1e-4f,
                    "before offset must mirror the anchor at every zoom");
                Assert.AreEqual(zoomAnchor, zoomOffsets.y, 1e-4f,
                    "after offset must mirror the anchor at every zoom");
                Assert.AreEqual(ratio0, zoomAnchor / (zoomOrtho * aspect), 1e-4f,
                    "zoom must scale the object about its own center — the anchor/orthoSize ratio is invariant");

                _renderer.Zoom(1f);
            }
        }

        /// <summary>
        /// The pane anchor derives from the yaw circumradius sqrt(ex^2 + ez^2) of the framed
        /// mesh's neutral AABB — not the neutral X half-extent. Hand derivation for extents
        /// (1, 2, 0.5): C = sqrt(1.25) = 1.1180; ortho = 2.1621622 (the vertical fit
        /// 800/370 — independent of the circumradius, so ortho is the same as before);
        /// margin term = 10 * 2 * 2.1621622 / 400 = 0.1081; total anchor = 1.2261.
        /// </summary>
        [Test]
        public void PaneAnchor_UsesYawCircumradius_NotNeutralXExtent()
        {
            Mesh tallMesh = CreateBoundsMesh(1f, 2f, 0.5f);
            _renderer.Frame(tallMesh);

            float ortho = _renderer.OrthographicSizeForAspect(2f, 400f);
            float anchor = _renderer.PaneAnchorWorld(2f, 400f);

            Assert.AreEqual(Mathf.Sqrt(1f * 1f + 0.5f * 0.5f) +
                NamerPreviewRenderer.InnerMarginPx * (2f * ortho / 400f), anchor, 1e-4f,
                "anchor must be the yaw circumradius plus the InnerMarginPx world margin");
            Assert.AreEqual(1.2261f, anchor, 1e-3f,
                "anchor derives from sqrt(x^2 + z^2), not extents.x");
            Assert.Greater(anchor, 1.1082f,
                "the z depth must contribute: the x-only anchor would be 1.1081");
        }

        [UnityTest]
        public IEnumerator Render_OrthoCamera_OneSharedRotation_SizeMatchesFit()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("[NAMER] no graphics device — preview render requires a real device (D-15).");
                yield break;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                Assert.Ignore("[NAMER] URP Lit shader not found — preview render requires the URP package.");
                yield break;
            }

            Mesh cube = CreateCubeMesh();
            Material material = CreateUrpLitMaterial(shader);

            // Frame first so Render's EnsureFramed sees the same mesh and does not re-frame
            // (which would reset the rotation); this isolates the claim that Render consumes
            // the one shared rotation without mutating it.
            _renderer.Frame(cube);
            _renderer.Orbit(30f, 20f);

            PreviewRenderResult result = _renderer.Render(cube, cube, material, material, new Rect(0, 0, 512, 256));

            Assert.IsNotNull(result.Before, "Render must return a non-null before pane texture");
            Assert.IsNotNull(result.After, "Render must return a non-null after pane texture");
            Assert.AreNotSame(result.Before, result.After,
                "each pane must be its own persistent render target");
            Assert.IsTrue(_renderer.IsOrthographic, "the camera must stay orthographic across the render");
            Assert.AreEqual(
                _renderer.OrthographicSizeForAspect(2f, 256f),
                _renderer.OrthographicSize,
                1e-4f,
                "Render must apply the rect-aspect fit (512/256 = 2) as the camera orthographic size");
            Assert.AreEqual(30f, _renderer.YawDegrees, 1e-4f, "Render must not mutate yaw");
            Assert.AreEqual(20f, _renderer.PitchDegrees, 1e-4f, "Render must not mutate pitch");

            yield return null;
        }

        /// <summary>
        /// Pins the wireframe occlusion contract: the After-pane triangle wire must be
        /// depth-tested against the opaque preview mesh (ZTest LEqual against the solid
        /// pass's depth), so edges geometrically behind the visible surface — back faces
        /// and X-ray bleed-through — are dropped. Lines have no winding, so GPU face
        /// culling cannot do this; occlusion by the solid pass's depth buffer is the
        /// mechanism. The wire submesh carries two segments straddling the solid quad in
        /// depth (z=+0.25 top band, z=-0.25 bottom band): whichever sign of Z points at
        /// the camera, exactly one segment is in front of the surface and one behind, so
        /// exactly one band may contain wire pixels.
        /// </summary>
        [UnityTest]
        public IEnumerator Render_Wireframe_DepthOccluded_DropsEdgesBehindSolidSurface()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("[NAMER] no graphics device — preview render requires a real device (D-15).");
                yield break;
            }

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            Shader wireShader = Shader.Find("GraffitiEntertainment.Namer/NamerPreviewWire");
            if (litShader == null || wireShader == null)
            {
                Assert.Ignore("[NAMER] URP Lit / NamerPreviewWire shader not found — wire occlusion requires the URP package and a compiled wire shader.");
                yield break;
            }

            // Solid quad at z=0 spanning the pane plus a line submesh with one segment
            // at z=+0.25 in the top band and one at z=-0.25 in the bottom band. The
            // quad renders double-sided (_Cull=0) so it writes depth whichever way the
            // preview camera looks, making the straddle direction-proof.
            Mesh mesh = new Mesh { name = "NamerPreviewWireOcclusionMesh", hideFlags = HideFlags.HideAndDontSave };
            _cleanup.Add(mesh);
            mesh.vertices = new[]
            {
                new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f),
                new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f),
                new Vector3(-0.9f, 0.5f, 0.25f), new Vector3(0.9f, 0.5f, 0.25f),
                new Vector3(-0.9f, -0.5f, -0.25f), new Vector3(0.9f, -0.5f, -0.25f),
            };
            mesh.subMeshCount = 2;
            mesh.SetIndices(new[] { 0, 1, 2, 0, 2, 3 }, MeshTopology.Triangles, 0);
            // RecalculateNormals/Bounds must run while only the triangle submesh
            // exists — they log "Failed getting triangles" on line topology.
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.SetIndices(new[] { 4, 5, 6, 7 }, MeshTopology.Lines, 1);

            Material solid = CreateUrpLitMaterial(litShader);
            solid.SetFloat("_Cull", 0f);
            Material wire = new Material(wireShader)
            {
                name = "NamerPreviewWireOcclusionWire",
                hideFlags = HideFlags.HideAndDontSave,
            };
            _cleanup.Add(wire);

            PreviewRenderResult result = _renderer.Render(mesh, mesh, solid, solid, new Rect(0, 0, 512, 256), mesh, wire, 1);
            Assert.IsNotNull(result.After, "the after pane must render");

            Color32[] pixels = ReadPanePixels(result.After);
            int width = result.After.width;
            int height = result.After.height;
            int topCyan = CountCyan(pixels, width, height, height / 2, height);
            int bottomCyan = CountCyan(pixels, width, height, 0, height / 2);

            Assert.Greater(topCyan + bottomCyan, 0,
                "the wire segment in front of the solid surface must draw");
            Assert.AreEqual(0, Mathf.Min(topCyan, bottomCyan),
                "the wire segment behind the solid surface must be depth-occluded (exactly one of the two straddling segments may draw)");

            yield return null;
        }

        private Color32[] ReadPanePixels(Texture pane)
        {
            RenderTexture rt = (RenderTexture)pane;
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D read = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true)
            {
                name = "NamerPreviewWireOcclusionReadback",
                hideFlags = HideFlags.HideAndDontSave,
            };
            read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            read.Apply();
            RenderTexture.active = prev;

            Color32[] pixels = read.GetPixels32();
            Object.DestroyImmediate(read);
            return pixels;
        }

        /// <summary>Counts near-cyan wire pixels in one vertical band of the after (right) pane.</summary>
        private static int CountCyan(Color32[] pixels, int width, int height, int yMin, int yMax)
        {
            int count = 0;
            for (int y = yMin; y < yMax; y++)
            {
                for (int x = width / 2; x < width; x++)
                {
                    Color32 p = pixels[y * width + x];
                    if (p.g > 200 && p.b > 200 && p.r < 100)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private Mesh CreateBoundsMesh(float halfX, float halfY, float halfZ)
        {
            Mesh mesh = new Mesh
            {
                name = "NamerPreviewBoundsMesh",
                hideFlags = HideFlags.HideAndDontSave,
                bounds = new Bounds(Vector3.zero, new Vector3(halfX * 2f, halfY * 2f, halfZ * 2f)),
            };
            _cleanup.Add(mesh);
            return mesh;
        }

        private Mesh CreateCubeMesh()
        {
            Mesh mesh = new Mesh { name = "NamerPreviewCube", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f),
            };
            mesh.triangles = new[]
            {
                0, 2, 1, 0, 3, 2,
                4, 5, 6, 4, 6, 7,
                4, 7, 3, 4, 3, 0,
                5, 1, 2, 5, 2, 6,
                7, 6, 2, 7, 2, 3,
                0, 1, 5, 0, 5, 4,
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _cleanup.Add(mesh);
            return mesh;
        }

        private Material CreateUrpLitMaterial(Shader shader)
        {
            Material material = new Material(shader)
            {
                name = "NamerPreviewUrpLit",
                hideFlags = HideFlags.HideAndDontSave,
            };
            _cleanup.Add(material);
            return material;
        }
    }
}
