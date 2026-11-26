using System.Collections.Generic;
using GraffitiEntertainment.Namer.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace GraffitiEntertainment.Namer.Tests
{
    /// <summary>
    /// Pins the glTF upload remaps of <see cref="NamerComputePipeline.Upload"/>.
    /// glTF packs roughness in G and metallic in B of the
    /// <c>metallicRoughnessTexture</c> (R holds occlusion when the ORM image is
    /// shared), and occlusion in R of the <c>occlusionTexture</c> — while NAMER's
    /// kernels consume the Unity layout (metallic = R, smoothness = A of
    /// <c>_MetallicGlossIn</c>; AO read from G everywhere). The
    /// <see cref="NamerUploadRemap.GltfMetallicRoughness"/> /
    /// <see cref="NamerUploadRemap.GltfOcclusion"/> variants perform that channel
    /// move in the upload blit (mirroring gltfast's own MetallicGloss <c>.bg</c>
    /// swizzle); <see cref="NamerUploadRemap.None"/> must stay a verbatim raw
    /// copy so the Unity dialect is byte-identical.
    /// </summary>
    public class NamerGltfUploadTests
    {
        private readonly List<Object> _cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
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
        public void Upload_GltfMetallicRoughness_RemapsChannelsForKernel()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("[NAMER] no graphics device — the remap blit requires a real device (D-15).");
                return;
            }

            // glTF texel: G = roughness 0.6, B = metallic 0.8 (R carries AO when the
            // ORM image is shared and is dead for the metallic/roughness read).
            Texture2D source = CreateProbeSource(new Color32(ToByte(0.3f), ToByte(0.6f), ToByte(0.8f), 255));
            Color[] read = UploadAndRead(source, NamerUploadRemap.GltfMetallicRoughness);
            Color got = read[ProbeIndex];

            Assert.AreEqual(ToByte(0.8f) / 255f, got.r, 1f / 255f,
                "R must carry metallic from the glTF blue channel");
            Assert.AreEqual(0f, got.g, 1f / 255f,
                "G is dead in the Unity layout and is zeroed");
            Assert.AreEqual(0f, got.b, 1f / 255f,
                "B is dead in the Unity layout and is zeroed");
            Assert.AreEqual(ToByte(1f - 0.6f) / 255f, got.a, 1f / 255f,
                "A must carry smoothness = 1 - roughness (glTF green)");
        }

        [Test]
        public void Upload_GltfOcclusion_MovesRedIntoGreen()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("[NAMER] no graphics device — the remap blit requires a real device (D-15).");
                return;
            }

            // glTF packs occlusion in R (0.35); every NAMER AO consumer reads G.
            Texture2D source = CreateProbeSource(new Color32(ToByte(0.35f), ToByte(0.9f), ToByte(0.2f), 255));
            Color[] read = UploadAndRead(source, NamerUploadRemap.GltfOcclusion);
            Color got = read[ProbeIndex];

            Assert.AreEqual(ToByte(0.35f) / 255f, got.r, 1f / 255f,
                "R must keep the occlusion value");
            Assert.AreEqual(ToByte(0.35f) / 255f, got.g, 1f / 255f,
                "R must be replicated into G — the channel every NAMER AO consumer reads");
            Assert.AreEqual(ToByte(0.35f) / 255f, got.b, 1f / 255f,
                "R must be replicated into B");
            Assert.AreEqual(1f, got.a, 1f / 255f,
                "alpha passes through verbatim");
        }

        /// <summary>
        /// Control for the remaps: the same MR-shaped source through
        /// <see cref="NamerUploadRemap.None"/> stays a verbatim copy — the Unity
        /// dialect's upload is byte-identical (existing raw-copy contract).
        /// </summary>
        [Test]
        public void Upload_None_IsRawCopy_NoRegression()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("[NAMER] no graphics device — the raw blit requires a real device (D-15).");
                return;
            }

            Texture2D source = CreateProbeSource(new Color32(ToByte(0.3f), ToByte(0.6f), ToByte(0.8f), 255));
            Color[] read = UploadAndRead(source, NamerUploadRemap.None);
            Color got = read[ProbeIndex];

            Assert.AreEqual(ToByte(0.3f) / 255f, got.r, 1f / 255f, "raw upload must copy R verbatim");
            Assert.AreEqual(ToByte(0.6f) / 255f, got.g, 1f / 255f, "raw upload must copy G verbatim");
            Assert.AreEqual(ToByte(0.8f) / 255f, got.b, 1f / 255f, "raw upload must copy B verbatim");
            Assert.AreEqual(1f, got.a, 1f / 255f, "raw upload must copy A verbatim");
        }

        private Color[] UploadAndRead(Texture2D source, NamerUploadRemap remap)
        {
            RenderTextureDescriptor descriptor = new RenderTextureDescriptor(8, 8,
                GraphicsFormat.R8G8B8A8_UNorm, 0);
            RenderTexture target = new RenderTexture(descriptor)
            {
                name = "NamerGltfUploadTarget",
                hideFlags = HideFlags.HideAndDontSave,
            };
            _cleanup.Add(target);

            NamerComputePipeline.Upload(source, target, null, remap);

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = target;
            Texture2D read = new Texture2D(8, 8, TextureFormat.RGBA32, false, true)
            {
                name = "NamerGltfUploadReadback",
                hideFlags = HideFlags.HideAndDontSave,
            };
            read.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
            read.Apply();
            RenderTexture.active = prev;

            Color[] pixels = read.GetPixels();
            Object.DestroyImmediate(read);
            return pixels;
        }

        /// <summary>An 8x8 Point-filtered source: the probe texel at pixel (1, 1), black elsewhere.</summary>
        private Texture2D CreateProbeSource(Color32 probe)
        {
            Texture2D texture = new Texture2D(8, 8, TextureFormat.RGBA32, false, true)
            {
                name = "NamerGltfUploadSource",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
            };
            _cleanup.Add(texture);

            Color32[] pixels = new Color32[8 * 8];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(0, 0, 0, 255);
            }

            pixels[ProbeIndex] = probe;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static int ProbeIndex
        {
            get { return 1 * 8 + 1; }
        }

        private static byte ToByte(float v)
        {
            return (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
        }
    }
}
