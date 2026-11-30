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
    /// DIP-01/DIP-02 dip-switch tests. Pins the four persisted step-gate bools
    /// (EditorPrefs round-trip + fresh defaults) and the channel gates as persisted
    /// runtime material settings: seven EditorPrefs-backed gate bools, the
    /// metallic/emissive step-gate AND resolvers, the visible default-inspector shader
    /// properties (seven _DbgEnable* floats default 1.0, _DbgRoughnessNeutral a Range
    /// slider defaulting 0.5), and the generated .mat gate persistence
    /// (packed-surface bytes gate-independent).
    /// Mirrors <see cref="NamerUIControlsTests"/> prefs snapshot/restore,
    /// <see cref="NamerOneTextureTests"/> shader-default patterns, and
    /// <see cref="NamerRoughnessBiasTests"/> generation-persistence harness.
    /// </summary>
    public class NamerDipSwitchTests
    {
        private const string RoughnessStageEnabledKey = "NamerProcessor.RoughnessStageEnabled";
        private const string AoStageEnabledKey = "NamerProcessor.AoStageEnabled";
        private const string MetallicContributionEnabledKey = "NamerProcessor.MetallicContributionEnabled";
        private const string EmissiveContributionEnabledKey = "NamerProcessor.EmissiveContributionEnabled";

        private sealed class StepGateSnapshot
        {
            public bool Roughness;
            public bool Ao;
            public bool Metallic;
            public bool Emissive;
            public bool HadRoughness;
            public bool HadAo;
            public bool HadMetallic;
            public bool HadEmissive;
        }

        private static StepGateSnapshot CaptureStepGates()
        {
            return new StepGateSnapshot
            {
                Roughness = EditorPrefs.GetBool(RoughnessStageEnabledKey, true),
                Ao = EditorPrefs.GetBool(AoStageEnabledKey, true),
                Metallic = EditorPrefs.GetBool(MetallicContributionEnabledKey, true),
                Emissive = EditorPrefs.GetBool(EmissiveContributionEnabledKey, true),
                HadRoughness = EditorPrefs.HasKey(RoughnessStageEnabledKey),
                HadAo = EditorPrefs.HasKey(AoStageEnabledKey),
                HadMetallic = EditorPrefs.HasKey(MetallicContributionEnabledKey),
                HadEmissive = EditorPrefs.HasKey(EmissiveContributionEnabledKey),
            };
        }

        private static void RestoreStepGates(StepGateSnapshot snapshot)
        {
            if (snapshot.HadRoughness) { EditorPrefs.SetBool(RoughnessStageEnabledKey, snapshot.Roughness); }
            else { EditorPrefs.DeleteKey(RoughnessStageEnabledKey); }

            if (snapshot.HadAo) { EditorPrefs.SetBool(AoStageEnabledKey, snapshot.Ao); }
            else { EditorPrefs.DeleteKey(AoStageEnabledKey); }

            if (snapshot.HadMetallic) { EditorPrefs.SetBool(MetallicContributionEnabledKey, snapshot.Metallic); }
            else { EditorPrefs.DeleteKey(MetallicContributionEnabledKey); }

            if (snapshot.HadEmissive) { EditorPrefs.SetBool(EmissiveContributionEnabledKey, snapshot.Emissive); }
            else { EditorPrefs.DeleteKey(EmissiveContributionEnabledKey); }
        }

        private static void DeleteStepGateKeys()
        {
            EditorPrefs.DeleteKey(RoughnessStageEnabledKey);
            EditorPrefs.DeleteKey(AoStageEnabledKey);
            EditorPrefs.DeleteKey(MetallicContributionEnabledKey);
            EditorPrefs.DeleteKey(EmissiveContributionEnabledKey);
        }

        // Channel gates as runtime material settings (261130-x8k): the seven
        // shaded-view _Dbg* gates promoted from hidden session-only uniforms to
        // EditorPrefs-backed settings persisted onto the generated material at
        // Process. Array-driven snapshot/restore twins of the step-gate helpers
        // above (the existing four-key helpers are left untouched).

        /// <summary>
        /// EditorPrefs keys for the seven channel-gate settings, index-parallel to
        /// <see cref="DebugGateNames"/> (Residual, Roughness, AO, Metallic, Emissive,
        /// Vertex Color, Normal).
        /// </summary>
        private static readonly string[] ChannelGateKeys =
        {
            "NamerProcessor.DbgResidualEnabled",
            "NamerProcessor.DbgRoughnessEnabled",
            "NamerProcessor.DbgAoEnabled",
            "NamerProcessor.DbgMetallicEnabled",
            "NamerProcessor.DbgEmissiveEnabled",
            "NamerProcessor.DbgVertexColorEnabled",
            "NamerProcessor.DbgNormalEnabled",
        };

        /// <summary>
        /// The seven runtime gate property names on the NAMER shader, index-parallel
        /// to <see cref="ChannelGateKeys"/>.
        /// </summary>
        private static readonly string[] DebugGateNames =
        {
            "_DbgEnableResidual",
            "_DbgEnableRoughness",
            "_DbgEnableAO",
            "_DbgEnableMetallic",
            "_DbgEnableEmissive",
            "_DbgEnableVertexColor",
            "_DbgEnableNormal",
        };

        /// <summary>Snapshot of the seven channel-gate prefs (value + key presence).</summary>
        private sealed class ChannelGateSnapshot
        {
            public bool[] Values = new bool[ChannelGateKeys.Length];
            public bool[] HadKey = new bool[ChannelGateKeys.Length];
        }

        /// <summary>Captures the seven channel-gate prefs for restore in finally.</summary>
        private static ChannelGateSnapshot CaptureChannelGates()
        {
            ChannelGateSnapshot snapshot = new ChannelGateSnapshot();
            for (int i = 0; i < ChannelGateKeys.Length; i++)
            {
                snapshot.Values[i] = EditorPrefs.GetBool(ChannelGateKeys[i], true);
                snapshot.HadKey[i] = EditorPrefs.HasKey(ChannelGateKeys[i]);
            }

            return snapshot;
        }

        /// <summary>Restores the channel-gate prefs captured by <see cref="CaptureChannelGates"/>.</summary>
        private static void RestoreChannelGates(ChannelGateSnapshot snapshot)
        {
            for (int i = 0; i < ChannelGateKeys.Length; i++)
            {
                if (snapshot.HadKey[i])
                {
                    EditorPrefs.SetBool(ChannelGateKeys[i], snapshot.Values[i]);
                }
                else
                {
                    EditorPrefs.DeleteKey(ChannelGateKeys[i]);
                }
            }
        }

        /// <summary>Deletes the seven channel-gate prefs (fresh-defaults fixture).</summary>
        private static void DeleteChannelGateKeys()
        {
            foreach (string key in ChannelGateKeys)
            {
                EditorPrefs.DeleteKey(key);
            }
        }

        /// <summary>
        /// Settings round-trip: writing the four step gates through one
        /// <see cref="NamerProcessorSettings"/> instance is visible to a NEW instance (the
        /// values are EditorPrefs-backed, not instance-local). Pre-test values are
        /// snapshotted and restored in <c>finally</c>.
        /// </summary>
        [Test]
        public void StepGates_PersistViaEditorPrefs()
        {
            StepGateSnapshot snapshot = CaptureStepGates();
            try
            {
                var first = new NamerProcessorSettings
                {
                    RoughnessStageEnabled = false,
                    AoStageEnabled = false,
                    MetallicContributionEnabled = false,
                    EmissiveContributionEnabled = false,
                };

                NamerProcessorSettings second = new NamerProcessorSettings();
                Assert.IsFalse(second.RoughnessStageEnabled, "RoughnessStageEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.AoStageEnabled, "AoStageEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.MetallicContributionEnabled, "MetallicContributionEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.EmissiveContributionEnabled, "EmissiveContributionEnabled must persist via EditorPrefs");
            }
            finally
            {
                RestoreStepGates(snapshot);
            }
        }

        /// <summary>
        /// Fresh-prefs defaults: with no keys present the four step gates read back true
        /// (opt-out — the default pipeline is unchanged).
        /// </summary>
        [Test]
        public void StepGates_FreshPrefsDefaults()
        {
            StepGateSnapshot snapshot = CaptureStepGates();
            try
            {
                DeleteStepGateKeys();

                NamerProcessorSettings settings = new NamerProcessorSettings();
                Assert.IsTrue(settings.RoughnessStageEnabled, "fresh RoughnessStageEnabled must default to true");
                Assert.IsTrue(settings.AoStageEnabled, "fresh AoStageEnabled must default to true");
                Assert.IsTrue(settings.MetallicContributionEnabled, "fresh MetallicContributionEnabled must default to true");
                Assert.IsTrue(settings.EmissiveContributionEnabled, "fresh EmissiveContributionEnabled must default to true");
            }
            finally
            {
                RestoreStepGates(snapshot);
            }
        }

        /// <summary>
        /// Shader defaults: the seven _DbgEnable* gates default to neutral 1.0 and
        /// _DbgRoughnessNeutral defaults to 0.5 on a freshly created material, so an
        /// untouched material decodes byte-identically to the pre-dip-switch shader.
        /// </summary>
        [Test]
        public void ShaderDebugGates_DefaultNeutral()
        {
            Shader shader = Shader.Find("GraffitiEntertainment.Namer/NAMER");
            Assert.IsNotNull(shader, "NAMER shader must load");

            string[] gates =
            {
                "_DbgEnableResidual",
                "_DbgEnableRoughness",
                "_DbgEnableAO",
                "_DbgEnableMetallic",
                "_DbgEnableEmissive",
                "_DbgEnableVertexColor",
                "_DbgEnableNormal",
            };
            foreach (string gate in gates)
            {
                Assert.IsTrue(shader.FindPropertyIndex(gate) >= 0, "NAMER shader must declare " + gate);
            }

            Assert.IsTrue(shader.FindPropertyIndex("_DbgRoughnessNeutral") >= 0,
                "NAMER shader must declare _DbgRoughnessNeutral");

            Material material = new Material(shader);
            try
            {
                foreach (string gate in gates)
                {
                    Assert.AreEqual(1.0f, material.GetFloat(gate), "material " + gate + " must default to neutral 1.0");
                }

                Assert.AreEqual(0.5f, material.GetFloat("_DbgRoughnessNeutral"),
                    "material _DbgRoughnessNeutral must default to neutral 0.5");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        /// <summary>
        /// Settings round-trip: writing the seven channel gates through one
        /// <see cref="NamerProcessorSettings"/> instance is visible to a NEW instance
        /// (EditorPrefs-backed, so the dip-switch row survives domain reloads).
        /// Pre-test values are snapshotted and restored in <c>finally</c>.
        /// </summary>
        [Test]
        public void ChannelGates_PersistViaEditorPrefs()
        {
            ChannelGateSnapshot snapshot = CaptureChannelGates();
            try
            {
                var first = new NamerProcessorSettings
                {
                    DbgResidualEnabled = false,
                    DbgRoughnessEnabled = false,
                    DbgAoEnabled = false,
                    DbgMetallicEnabled = false,
                    DbgEmissiveEnabled = false,
                    DbgVertexColorEnabled = false,
                    DbgNormalEnabled = false,
                };

                NamerProcessorSettings second = new NamerProcessorSettings();
                Assert.IsFalse(second.DbgResidualEnabled, "DbgResidualEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.DbgRoughnessEnabled, "DbgRoughnessEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.DbgAoEnabled, "DbgAoEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.DbgMetallicEnabled, "DbgMetallicEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.DbgEmissiveEnabled, "DbgEmissiveEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.DbgVertexColorEnabled, "DbgVertexColorEnabled must persist via EditorPrefs");
                Assert.IsFalse(second.DbgNormalEnabled, "DbgNormalEnabled must persist via EditorPrefs");
            }
            finally
            {
                RestoreChannelGates(snapshot);
            }
        }

        /// <summary>
        /// Fresh-prefs defaults: with no keys present the seven channel gates read
        /// back true (opt-out — a fresh pipeline renders identically to today).
        /// </summary>
        [Test]
        public void ChannelGates_FreshPrefsDefaults()
        {
            ChannelGateSnapshot snapshot = CaptureChannelGates();
            try
            {
                DeleteChannelGateKeys();

                NamerProcessorSettings settings = new NamerProcessorSettings();
                Assert.IsTrue(settings.DbgResidualEnabled, "fresh DbgResidualEnabled must default to true");
                Assert.IsTrue(settings.DbgRoughnessEnabled, "fresh DbgRoughnessEnabled must default to true");
                Assert.IsTrue(settings.DbgAoEnabled, "fresh DbgAoEnabled must default to true");
                Assert.IsTrue(settings.DbgMetallicEnabled, "fresh DbgMetallicEnabled must default to true");
                Assert.IsTrue(settings.DbgEmissiveEnabled, "fresh DbgEmissiveEnabled must default to true");
                Assert.IsTrue(settings.DbgVertexColorEnabled, "fresh DbgVertexColorEnabled must default to true");
                Assert.IsTrue(settings.DbgNormalEnabled, "fresh DbgNormalEnabled must default to true");
            }
            finally
            {
                RestoreChannelGates(snapshot);
            }
        }

        /// <summary>
        /// Resolver AND table: <see cref="NamerProcessorSettings.ResolveMetallicGate"/>
        /// and <see cref="NamerProcessorSettings.ResolveEmissiveGate"/> return 1f only
        /// when the persisted step-gate contribution flag AND the channel gate are both
        /// true, and 0f for each of the other three combinations — the single home of
        /// the step-gate AND shared by the window preview and material persistence.
        /// </summary>
        [Test]
        public void ChannelGateResolvers_AndWithStepGates()
        {
            StepGateSnapshot stepSnapshot = CaptureStepGates();
            ChannelGateSnapshot gateSnapshot = CaptureChannelGates();
            try
            {
                NamerProcessorSettings settings = new NamerProcessorSettings();
                bool[] flags = { true, false };
                foreach (bool stepGate in flags)
                {
                    foreach (bool gate in flags)
                    {
                        float expected = stepGate && gate ? 1f : 0f;

                        settings.MetallicContributionEnabled = stepGate;
                        settings.DbgMetallicEnabled = gate;
                        Assert.AreEqual(expected, settings.ResolveMetallicGate(),
                            "metallic gate must be 1 only when the step gate AND the channel gate are both on ("
                                + stepGate + ", " + gate + ")");

                        settings.EmissiveContributionEnabled = stepGate;
                        settings.DbgEmissiveEnabled = gate;
                        Assert.AreEqual(expected, settings.ResolveEmissiveGate(),
                            "emissive gate must be 1 only when the step gate AND the channel gate are both on ("
                                + stepGate + ", " + gate + ")");
                    }
                }
            }
            finally
            {
                RestoreStepGates(stepSnapshot);
                RestoreChannelGates(gateSnapshot);
            }
        }

        /// <summary>
        /// Inspector visibility: the NAMER.shader source declares each of the seven
        /// gates as a keyword-less [Toggle] property (a plain 1/0 float checkbox in
        /// the DEFAULT inspector — the gates are float lerps, not variants) and
        /// _DbgRoughnessNeutral as a Range(0.0, 1.0) slider defaulting 0.5. File-text
        /// pin (deterministic and relay-free); the identifiers and defaults on a live
        /// material are pinned by <see cref="ShaderDebugGates_DefaultNeutral"/>.
        /// </summary>
        [Test]
        public void ShaderDebugGates_VisibleInDefaultInspector()
        {
            Shader shader = Shader.Find("GraffitiEntertainment.Namer/NAMER");
            Assert.IsNotNull(shader, "NAMER shader must load");

            string path = AssetDatabase.GetAssetPath(shader);
            Assert.IsFalse(string.IsNullOrEmpty(path), "NAMER shader must be an addressable project asset");

            string source = File.ReadAllText(path);
            Assert.IsFalse(source.Contains("[HideInInspector] _Dbg"),
                "no _Dbg property may stay hidden — the gates are first-class runtime material settings");

            string[] lines = File.ReadAllLines(path);
            foreach (string gate in DebugGateNames)
            {
                string declaringLine = FindDeclaringLine(lines, gate);
                Assert.IsNotNull(declaringLine, "NAMER shader must declare " + gate);
                StringAssert.Contains("[Toggle]", declaringLine,
                    gate + " must use the keyword-less [Toggle] drawer");
                StringAssert.Contains("= 1.0", declaringLine,
                    gate + " must keep the neutral 1.0 default");
                StringAssert.DoesNotContain("HideInInspector", declaringLine,
                    gate + " must be visible in the default inspector");
            }

            string neutralLine = FindDeclaringLine(lines, "_DbgRoughnessNeutral");
            Assert.IsNotNull(neutralLine, "NAMER shader must declare _DbgRoughnessNeutral");
            StringAssert.Contains("Range(0.0, 1.0)", neutralLine,
                "_DbgRoughnessNeutral must be a Range slider");
            StringAssert.Contains("= 0.5", neutralLine,
                "_DbgRoughnessNeutral must keep the 0.5 default");
            StringAssert.DoesNotContain("HideInInspector", neutralLine,
                "_DbgRoughnessNeutral must be visible in the default inspector");
        }

        /// <summary>
        /// Generated-material persistence: two full generation runs of the same solid
        /// base map — one at the inspection's neutral 1.0 gate defaults, one with
        /// DbgEnableResidual/DbgEnableMetallic gated to 0 — must reload their
        /// generated materials from disk carrying exactly their gate floats and the
        /// pinned roughness neutral, while the two packed surface PNGs stay
        /// byte-identical (the gates are decode-time only and never re-bake the
        /// packed texture). Distinct material names and distinct Generate subfolders
        /// keep the no-overwrite preflight from tripping.
        /// </summary>
        [UnityTest]
        public IEnumerator GeneratedMaterial_PersistsChannelGates_PackedSurfaceUntouched()
        {
            if (!ComputeAvailable)
            {
                Assert.Ignore("[NAMER] compute/async-readback unavailable — skipping GPU gate-persistence test (D-15: Metal is the verified target).");
                yield break;
            }

            EnsureTempFolder();
            NamerComputePipeline pipeline = new NamerComputePipeline();
            AssetGenerator generator = new AssetGenerator();
            Texture2D baseMap = new Texture2D(WorkingSize, WorkingSize, TextureFormat.RGBA32, false, true);
            Material defaultsSource = null;
            Material gatedSource = null;
            try
            {
                FillSolid(baseMap, new Color(0.5f, 0.5f, 0.5f, 1.0f));

                Shader shader = Shader.Find("GraffitiEntertainment.Namer/NAMER");
                Assert.IsNotNull(shader, "NAMER shader must load");

                // Only the path-composition fields are read by Generate (the gates are
                // per-material inspection inputs, not settings keys).
                var settings = new NamerProcessorSettings
                {
                    Prefix = "",
                    Suffix = "",
                    OverwriteGenerated = false,
                };

                NamerGeneratedAsset defaultsAsset;
                NamerGeneratedAsset gatedAsset;
                defaultsSource = new Material(shader) { name = DefaultsMaterialName };
                gatedSource = new Material(shader) { name = GatedMaterialName };

                NamerMaterialInspection defaultsInspection = BuildInspection(baseMap);
                defaultsInspection.Material = defaultsSource;
                NamerComputeResult defaultsResult = pipeline.Process(defaultsInspection);
                try
                {
                    defaultsAsset = generator.Generate(
                        defaultsResult, defaultsInspection, settings, TempFolder + "/" + DefaultsSubfolderName + "/", null);
                }
                finally
                {
                    pipeline.ReleaseResult(defaultsResult);
                }

                NamerMaterialInspection gatedInspection = BuildInspection(baseMap);
                gatedInspection.Material = gatedSource;
                gatedInspection.DbgEnableResidual = 0f;
                gatedInspection.DbgEnableMetallic = 0f;
                NamerComputeResult gatedResult = pipeline.Process(gatedInspection);
                try
                {
                    gatedAsset = generator.Generate(
                        gatedResult, gatedInspection, settings, TempFolder + "/" + GatedSubfolderName + "/", null);
                }
                finally
                {
                    pipeline.ReleaseResult(gatedResult);
                }

                Material defaultsGenerated = AssetDatabase.LoadAssetAtPath<Material>(defaultsAsset.MaterialPath);
                Assert.IsNotNull(defaultsGenerated, "defaults generated material must load: " + defaultsAsset.MaterialPath);
                Material gatedGenerated = AssetDatabase.LoadAssetAtPath<Material>(gatedAsset.MaterialPath);
                Assert.IsNotNull(gatedGenerated, "gated generated material must load: " + gatedAsset.MaterialPath);

                foreach (string gate in DebugGateNames)
                {
                    Assert.AreEqual(1f, defaultsGenerated.GetFloat(gate),
                        "the defaults run's generated material must carry the neutral 1.0 " + gate);
                }

                Assert.AreEqual(RoughnessValue, defaultsGenerated.GetFloat("_DbgRoughnessNeutral"),
                    "the defaults run's neutral must persist the source inspection's roughness");

                Assert.AreEqual(0f, gatedGenerated.GetFloat("_DbgEnableResidual"),
                    "the gated run's generated material must carry the gated-off residual");
                Assert.AreEqual(0f, gatedGenerated.GetFloat("_DbgEnableMetallic"),
                    "the gated run's generated material must carry the gated-off metallic");
                foreach (string gate in DebugGateNames)
                {
                    if (gate == "_DbgEnableResidual" || gate == "_DbgEnableMetallic")
                    {
                        continue;
                    }

                    Assert.AreEqual(1f, gatedGenerated.GetFloat(gate),
                        "the gated run must leave " + gate + " at the neutral 1.0");
                }

                Assert.AreEqual(RoughnessValue, gatedGenerated.GetFloat("_DbgRoughnessNeutral"),
                    "the gated run's neutral must persist the source inspection's roughness");

                byte[] defaultsSurface = File.ReadAllBytes(defaultsAsset.SurfaceTexturePath);
                byte[] gatedSurface = File.ReadAllBytes(gatedAsset.SurfaceTexturePath);
                Assert.AreEqual(defaultsSurface.Length, gatedSurface.Length,
                    "the packed surface PNG length must not depend on the gates");
                CollectionAssert.AreEqual(defaultsSurface, gatedSurface,
                    "the packed surface PNG bytes must be identical regardless of the gates — decode-time only, never re-baked");

                Assert.AreEqual(0, pipeline.LiveRenderTargetCount, "pool must return to baseline after generation");
            }
            finally
            {
                pipeline.Dispose();
                AssetDatabase.DeleteAsset(TempFolder);
                Destroy(baseMap, defaultsSource, gatedSource);
            }

            yield return null;
        }

        // --------------------------------------------------------------------
        // x8k fixtures / helpers (mirrors the NamerRoughnessBiasTests harness —
        // tests mirror fixtures across files in this repo).
        // --------------------------------------------------------------------

        private const int WorkingSize = 64;
        private const float RoughnessValue = 0.75f;
        private const string TempFolder = "Assets/NAMER_Tests_Temp";
        private const string DefaultsSubfolderName = "GateDefaults";
        private const string GatedSubfolderName = "GateOff";
        private const string DefaultsMaterialName = "NamerGateDefaultsPersist";
        private const string GatedMaterialName = "NamerGateOffPersist";

        private static bool ComputeAvailable =>
            SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback;

        /// <summary>
        /// Returns the shader-source line declaring the given property (the first
        /// line containing "<c>name(</c>"), or null when no such line exists.
        /// </summary>
        private static string FindDeclaringLine(string[] lines, string propertyName)
        {
            foreach (string line in lines)
            {
                if (line.Contains(propertyName + "("))
                {
                    return line;
                }
            }

            return null;
        }

        private static NamerMaterialInspection BuildInspection(Texture2D baseMap)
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
                Roughness = RoughnessValue,
                RoughnessExtractStrength = 0f,
                DipSource = NamerDipSource.RemovedDetail,
                Emissive = 0.0f,
                AoUnmultiplyStrength = 1f,
                SmoothnessTextureChannel = 0,
                RoughnessBias = 0f,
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
            AssetDatabase.CreateFolder(TempFolder, DefaultsSubfolderName);
            AssetDatabase.CreateFolder(TempFolder, GatedSubfolderName);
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
