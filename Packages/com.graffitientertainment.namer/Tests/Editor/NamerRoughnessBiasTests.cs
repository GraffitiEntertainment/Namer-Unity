using System.Collections;
using System.IO;
using GraffitiEntertainment.Namer.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace GraffitiEntertainment.Namer.Tests
{
    /// <summary>
    /// Pins the decode-time roughness-bias contract. The bias is a scalar offset
    /// composed into the runtime shader's roughness decode (positive = rougher =
    /// less specular), NOT a bake-time transform: the packed surface texture is
    /// never re-baked for any bias value. The shader property defaults to 0 — the
    /// additive identity — so legacy materials render and serialize byte-identically
    /// to today. The setting persists via <see cref="NamerProcessorSettings"/>
    /// (EditorPrefs) with clamp-on-read so the window preview and Process always
    /// agree, and <see cref="AssetGenerator"/> writes the shipped value onto the
    /// generated material so the runtime decode matches the preview. GPU tests are
    /// capability-gated (D-15).
    /// </summary>
    public class NamerRoughnessBiasTests
    {
        private const int WorkingSize = 64;
        private const float RoughnessBiasValue = 0.3f;
        private const float OutOfRangeBiasValue = 7f;
        private const string RoughnessBiasKey = "NamerProcessor.RoughnessBias";
        private const string TempFolder = "Assets/NAMER_Tests_Temp";
        private const string NeutralSubfolderName = "BiasNeutral";
        private const string ValuedSubfolderName = "BiasValued";
        private const string NeutralMaterialName = "NamerBiasNeutralPersist";
        private const string ValuedMaterialName = "NamerBiasValuedPersist";

        private static bool ComputeAvailable =>
            SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback;

        // --------------------------------------------------------------------
        // 1. Legacy neutrality: the shader property defaults to 0.
        // --------------------------------------------------------------------

        /// <summary>
        /// A freshly created NAMER material must read _RoughnessBias as exactly 0 —
        /// the additive identity of the decode compose — so legacy materials that
        /// never persisted the value render exactly as they do today, mirroring the
        /// neutral-default pattern of the _DbgEnable* gates and the "black" {}
        /// _RoughnessOffsetMap default.
        /// </summary>
        [Test]
        public void ShaderRoughnessBias_DefaultsToNeutralZero()
        {
            Shader shader = Shader.Find("GraffitiEntertainment.Namer/NAMER");
            Assert.IsNotNull(shader, "NAMER shader must load");
            Assert.IsTrue(shader.FindPropertyIndex("_RoughnessBias") >= 0,
                "NAMER shader must declare _RoughnessBias");

            Material material = new Material(shader);
            try
            {
                Assert.AreEqual(0.0f, material.GetFloat("_RoughnessBias"),
                    "a fresh material must default _RoughnessBias to 0 so legacy "
                    + "materials never persisted render exactly as they do today");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --------------------------------------------------------------------
        // 2. Settings round-trip: default, persistence, clamp-on-read.
        // --------------------------------------------------------------------

        /// <summary>
        /// The EditorPrefs-backed setting must read the neutral default when the key
        /// is absent, round-trip the setter through a fresh instance, and clamp an
        /// out-of-range persisted value to the slider maximum on read — so a stale
        /// pref can never make the window preview and Process disagree.
        /// </summary>
        [Test]
        public void Settings_RoughnessBias_RoundTripsAndClampsOnRead()
        {
            bool hadKey = EditorPrefs.HasKey(RoughnessBiasKey);
            float savedValue = EditorPrefs.GetFloat(RoughnessBiasKey);
            try
            {
                EditorPrefs.DeleteKey(RoughnessBiasKey);
                NamerProcessorSettings settings = new NamerProcessorSettings();
                Assert.AreEqual(NamerEditorConstants.DefaultRoughnessBias, settings.RoughnessBias,
                    "an absent pref must read the neutral default so a fresh session is byte-identical");

                settings.RoughnessBias = RoughnessBiasValue;
                Assert.AreEqual(RoughnessBiasValue, new NamerProcessorSettings().RoughnessBias,
                    "the setter must persist a value readable by a fresh settings instance");

                EditorPrefs.SetFloat(RoughnessBiasKey, OutOfRangeBiasValue);
                Assert.AreEqual(NamerEditorConstants.MaxRoughnessBias, settings.RoughnessBias,
                    "an out-of-range persisted value must clamp to the maximum on read");
            }
            finally
            {
                if (hadKey)
                {
                    EditorPrefs.SetFloat(RoughnessBiasKey, savedValue);
                }
                else
                {
                    EditorPrefs.DeleteKey(RoughnessBiasKey);
                }
            }
        }

        // --------------------------------------------------------------------
        // 3. Persistence + packed-surface neutrality of the generation run.
        // --------------------------------------------------------------------

        /// <summary>
        /// Two full generation runs of the same base texture — one at the neutral 0
        /// bias, one at a positive bias — must reload their generated materials from
        /// disk carrying exactly their bias values, while the two packed surface
        /// PNGs stay byte-identical: the bias is decode-time only and never re-bakes
        /// the packed texture. Distinct material names and distinct Generate
        /// subfolders keep the no-overwrite preflight from tripping.
        /// </summary>
        [UnityTest]
        public IEnumerator GeneratedMaterial_PersistsRoughnessBias_PackedSurfaceUntouched()
        {
            if (!ComputeAvailable)
            {
                Assert.Ignore("[NAMER] compute/async-readback unavailable — skipping GPU generator persistence test (D-15: Metal is the verified target).");
                yield break;
            }

            EnsureTempFolder();
            NamerComputePipeline pipeline = new NamerComputePipeline();
            AssetGenerator generator = new AssetGenerator();
            Texture2D baseMap = new Texture2D(WorkingSize, WorkingSize, TextureFormat.RGBA32, false, true);
            Material neutralSource = null;
            Material valuedSource = null;
            try
            {
                FillSolid(baseMap, new Color(0.5f, 0.5f, 0.5f, 1.0f));

                Shader shader = Shader.Find("GraffitiEntertainment.Namer/NAMER");
                Assert.IsNotNull(shader, "NAMER shader must load");

                // Only the path-composition fields are read by Generate (the bias is a
                // per-material inspection input, not a settings key).
                var settings = new NamerProcessorSettings
                {
                    Prefix = "",
                    Suffix = "",
                    OverwriteGenerated = false,
                };

                NamerGeneratedAsset neutralAsset;
                NamerGeneratedAsset valuedAsset;
                neutralSource = new Material(shader) { name = NeutralMaterialName };
                valuedSource = new Material(shader) { name = ValuedMaterialName };

                NamerMaterialInspection neutralInspection = BuildInspection(baseMap, 0f);
                neutralInspection.Material = neutralSource;
                NamerComputeResult neutralResult = pipeline.Process(neutralInspection);
                try
                {
                    neutralAsset = generator.Generate(
                        neutralResult, neutralInspection, settings, TempFolder + "/" + NeutralSubfolderName + "/", null);
                }
                finally
                {
                    pipeline.ReleaseResult(neutralResult);
                }

                NamerMaterialInspection valuedInspection = BuildInspection(baseMap, RoughnessBiasValue);
                valuedInspection.Material = valuedSource;
                NamerComputeResult valuedResult = pipeline.Process(valuedInspection);
                try
                {
                    valuedAsset = generator.Generate(
                        valuedResult, valuedInspection, settings, TempFolder + "/" + ValuedSubfolderName + "/", null);
                }
                finally
                {
                    pipeline.ReleaseResult(valuedResult);
                }

                Material neutralGenerated = AssetDatabase.LoadAssetAtPath<Material>(neutralAsset.MaterialPath);
                Assert.IsNotNull(neutralGenerated, "neutral generated material must load: " + neutralAsset.MaterialPath);
                Material valuedGenerated = AssetDatabase.LoadAssetAtPath<Material>(valuedAsset.MaterialPath);
                Assert.IsNotNull(valuedGenerated, "valued generated material must load: " + valuedAsset.MaterialPath);

                Assert.AreEqual(0f, neutralGenerated.GetFloat("_RoughnessBias"),
                    "the neutral run's generated material must carry the 0 bias");
                Assert.AreEqual(RoughnessBiasValue, valuedGenerated.GetFloat("_RoughnessBias"),
                    "the valued run's generated material must carry the persisted bias");

                byte[] neutralSurface = File.ReadAllBytes(neutralAsset.SurfaceTexturePath);
                byte[] valuedSurface = File.ReadAllBytes(valuedAsset.SurfaceTexturePath);
                Assert.AreEqual(neutralSurface.Length, valuedSurface.Length,
                    "the packed surface PNG length must not depend on the bias");
                CollectionAssert.AreEqual(neutralSurface, valuedSurface,
                    "the packed surface PNG bytes must be identical regardless of the bias — decode-time only, never re-baked");

                Assert.AreEqual(0, pipeline.LiveRenderTargetCount, "pool must return to baseline after generation");
            }
            finally
            {
                pipeline.Dispose();
                AssetDatabase.DeleteAsset(TempFolder);
                Destroy(baseMap, neutralSource, valuedSource);
            }

            yield return null;
        }

        // --------------------------------------------------------------------
        // Fixtures / helpers
        // --------------------------------------------------------------------

        private static NamerMaterialInspection BuildInspection(Texture2D baseMap, float roughnessBias)
        {
            return new NamerMaterialInspection
            {
                BaseMap = baseMap,
                BaseMapIsSrgb = false,
                NormalMap = null,
                OcclusionMap = null,
                OcclusionStrength = 1f,
                MetallicGlossMap = null,
                Metallic = 0.0f,
                Smoothness = 0f,
                Roughness = 1f,
                RoughnessExtractStrength = 0f,
                DipSource = NamerDipSource.RemovedDetail,
                Emissive = 0.0f,
                AoUnmultiplyStrength = 1f,
                SmoothnessTextureChannel = 0,
                RoughnessBias = roughnessBias,
            };
        }

        private static void FillSolid(Texture2D texture, Color color)
        {
            Color[] pixels = new Color[texture.width * texture.height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }

            texture.SetPixels(pixels);
            texture.Apply(false, false);
        }

        private static void EnsureTempFolder()
        {
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }

            AssetDatabase.CreateFolder("Assets", "NAMER_Tests_Temp");
            AssetDatabase.CreateFolder(TempFolder, NeutralSubfolderName);
            AssetDatabase.CreateFolder(TempFolder, ValuedSubfolderName);
        }

        private static void Destroy(params Object[] objects)
        {
            foreach (Object o in objects)
            {
                if (o != null)
                {
                    Object.DestroyImmediate(o);
                }
            }
        }
    }
}
