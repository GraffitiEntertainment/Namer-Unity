using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace GraffitiEntertainment.Namer.Editor
{
    /// <summary>
    /// The sole disk writer for the NAMER pipeline (GEN-01, D-01/D-02/D-04/D-06/D-08).
    /// Turns an in-memory <see cref="NamerComputeResult"/> (pool-leased render targets)
    /// plus a <see cref="NamerMaterialInspection"/> into persistent, correctly-imported
    /// NAMER assets under the configured destination folder:
    ///   - readback both render targets via the pipeline's <see cref="AsyncGPUReadback"/>
    ///     contract (no synchronous full-texture reads on 2K/4K outputs),
    ///   - write the packed surface PNG (linear, uncompressed, point, no mips),
    ///   - write the base-color PNG (linear-&gt;sRGB GPU conversion, then sRGB import),
    ///   - create the NAMER material carrying the full D-07 metadata contract,
    ///   - stamp every generated asset with the <c>NamerGenerated</c> label.
    ///
    /// This is the ONLY type that calls <c>File.WriteAllBytes</c> and
    /// <c>AssetDatabase.CreateAsset</c>; source paths are never passed to any write API,
    /// and source importers are never mutated (only the newly generated files are stamped).
    /// </summary>
    public sealed class AssetGenerator
    {
        /// <summary>
        /// Generates a material + two textures for a single material inspection and returns
        /// their written paths. Throws <see cref="InvalidOperationException"/> on a
        /// non-stamped overwrite target, a failed readback, an escaping destination, or a
        /// missing NAMER shader — never writes garbage to disk.
        /// </summary>
        public NamerGeneratedAsset Generate(
            NamerComputeResult result,
            NamerMaterialInspection inspection,
            NamerProcessorSettings settings,
            string destinationFolder,
            NamerDecompData decomp = null)
        {
            // Completed-task contract (05.3 threading): the core's ONLY awaits are on
            // the two injected readback delegates below, and this wrapper injects
            // already-completed tasks (Task.FromResult around the blocking
            // ReadBackPairSync / ReadBackResidual). An async method that awaits only
            // completed tasks never yields and never posts a continuation to Unity's
            // synchronization context, so the returned task is complete when the core
            // returns and GetResult below cannot deadlock. DO NOT add any other await
            // to GenerateCoreAsync — that breaks this guarantee.
            return GenerateCoreAsync(
                    result, inspection, settings, destinationFolder, decomp,
                    ReadBackPairSync,
                    residual => Task.FromResult(ReadBackResidual(residual)))
                .GetAwaiter().GetResult();
        }

        /// <summary>
        /// Awaitable mirror of <see cref="Generate"/> (05.3 threading): identical
        /// validation, preflight, path composition, write order, and "no files were
        /// written" readback contract, with the three GPU readbacks released to the
        /// editor loop (the surface + encoded-base RGBA32 pair issued together then
        /// awaited together, then the RGBAHalf residual) instead of blocking in
        /// <see cref="AsyncGPUReadbackRequest.WaitForCompletion"/>. Continuations
        /// resume on the main thread (Unity's synchronization context), so the
        /// sRGB-encode blit, the PNG/EXR encodes, and every disk write and import
        /// stay main-thread. Results are identical to <see cref="Generate"/> on the
        /// same inputs (the only difference is when the readback waits run).
        /// </summary>
        public Task<NamerGeneratedAsset> GenerateAsync(
            NamerComputeResult result,
            NamerMaterialInspection inspection,
            NamerProcessorSettings settings,
            string destinationFolder,
            NamerDecompData decomp = null)
        {
            return GenerateCoreAsync(
                result, inspection, settings, destinationFolder, decomp,
                ReadBackPairAsync,
                ReadBackResidualAsync);
        }

        /// <summary>
        /// The single generation implementation shared by <see cref="Generate"/> and
        /// <see cref="GenerateAsync"/>. <paramref name="readBackPairAsync"/> and
        /// <paramref name="readBackResidualAsync"/> are the ONLY await seams: the
        /// sync entry point injects already-completed tasks (so the whole core runs
        /// inline and its returned task is complete — see the wrapper's
        /// completed-task contract), the awaitable entry point injects
        /// <see cref="ReadBackPairAsync"/> and <see cref="ReadBackResidualAsync"/>.
        /// The pair seam returns owned managed copies harvested inside each
        /// request's await continuation, so no request state crosses a continuation
        /// boundary into this method. Everything else in this method is synchronous
        /// main-thread work (path composition, preflight, the sRGB-encode blit,
        /// Texture2D construction, encodes, disk writes, imports).
        /// </summary>
        private async Task<NamerGeneratedAsset> GenerateCoreAsync(
            NamerComputeResult result,
            NamerMaterialInspection inspection,
            NamerProcessorSettings settings,
            string destinationFolder,
            NamerDecompData decomp,
            Func<RenderTexture, RenderTexture, Task<(byte[] surface, byte[] encodedBase)>> readBackPairAsync,
            Func<RenderTexture, Task<Texture2D>> readBackResidualAsync)
        {
            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }

            if (inspection == null)
            {
                throw new ArgumentNullException(nameof(inspection));
            }

            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            ValidateDestinationFolder(destinationFolder);
            ValidatePrefixAndSuffix(settings);

            string basePath = ComposePath(inspection, settings, destinationFolder, "_Base.png");
            string surfacePath = ComposePath(inspection, settings, destinationFolder, "_Surface.png");
            string materialPath = ComposePath(inspection, settings, destinationFolder, ".mat");

            // D-06 full set: decomposition adds a residual EXR + seam-split mesh asset.
            string residualPath = null;
            string meshPath = null;
            if (decomp != null)
            {
                residualPath = ComposePath(inspection, settings, destinationFolder, "_Residual.exr");
                meshPath = ComposePath(inspection, settings, destinationFolder, ".asset");
            }

            // T-03-01 defense in depth: re-validate the fully composed paths, not just
            // the destination folder, so no future change can escape the configured folder.
            ValidateComposedPath(basePath, destinationFolder);
            ValidateComposedPath(surfacePath, destinationFolder);
            ValidateComposedPath(materialPath, destinationFolder);
            if (decomp != null)
            {
                ValidateComposedPath(residualPath, destinationFolder);
                ValidateComposedPath(meshPath, destinationFolder);
            }

            // T-03-02 / D-04: pre-flight every target before the first write so a refusal
            // on the base or material path cannot leave a partially-written asset set.
            EnsureWritableTarget(surfacePath, settings.OverwriteGenerated);
            EnsureWritableTarget(basePath, settings.OverwriteGenerated);
            EnsureWritableTarget(materialPath, settings.OverwriteGenerated);
            if (decomp != null)
            {
                EnsureWritableTarget(residualPath, settings.OverwriteGenerated);
                EnsureWritableTarget(meshPath, settings.OverwriteGenerated);
            }

            int width = result.Width;
            int height = result.Height;

            // Base color: the pipeline result is a LINEAR float16 render target, but the
            // base PNG must hold sRGB-encoded bytes (D-06 imports it sRGB). Encode on the
            // GPU by blitting through the raw-copy material with _REENCODE_SRGB — the
            // explicit IEC 61966-2-1 encode, the exact inverse of the kernel's
            // SRGBToLinear, and color-space independent — then read the encoded bytes
            // back. Graphics.ConvertTexture must NOT be used here: it converts on the GPU
            // only and never updates the destination Texture2D's CPU data, which
            // EncodeToPNG encodes — the PNG would carry uninitialized memory. No per-pixel
            // C# loop (NORM-03) and no new shader asset.
            var baseEncodeDescriptor = new RenderTextureDescriptor(width, height, GraphicsFormat.R8G8B8A8_UNorm, 0)
            {
                sRGB = false,
            };
            RenderTexture baseEncodeRt = RenderTexture.GetTemporary(baseEncodeDescriptor);
            Material rawCopy = NamerComputePipeline.RawCopyMaterial();
            rawCopy.EnableKeyword(NamerComputePipeline.ReencodeSrgbKeyword);
            Graphics.Blit(result.NormalizedBaseColor, baseEncodeRt, rawCopy);
            rawCopy.DisableKeyword(NamerComputePipeline.ReencodeSrgbKeyword);

            // D-08: read back via the pipeline's AsyncGPUReadback contract. Both RTs are
            // RGBA32-quantized on readback; the seam issues the pair together, then
            // waits — forcePlayerLoopUpdate pumps the requests even in edit mode where
            // there is no player loop driving async GPU reads. The seam returns owned
            // bytes harvested inside its continuation window, so no request struct
            // crosses a continuation boundary.
            byte[] surfaceData;
            byte[] baseData;
            try
            {
                (surfaceData, baseData) = await readBackPairAsync(result.PackedSurface, baseEncodeRt);
            }
            finally
            {
                RenderTexture.ReleaseTemporary(baseEncodeRt);
            }

            // Packed surface: linear data (R8G8B8A8_UNorm), loaded raw with no color-space
            // conversion. Bit-packed alpha cannot survive any conversion, compression,
            // mip, or interpolated sampling.
            Texture2D surfaceTex = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            surfaceTex.LoadRawTextureData(surfaceData);
            surfaceTex.Apply(false, false);

            // Base color: the readback already holds sRGB-encoded bytes; the sRGB-declared
            // texture (linear=false) keeps the in-memory texture, the PNG, and the
            // importer in agreement.
            Texture2D baseTex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            baseTex.LoadRawTextureData(baseData);
            baseTex.Apply(false, false);

            Texture2D residualTex = null;
            string residualWritePath = null;

            // WR-04 / T-03-02: read the residual back BEFORE the first disk write so a GPU
            // readback failure throws while "no files were written" is still literally true
            // and no partial asset set (surface + base + mesh without the residual) is left
            // behind. The surface/base readbacks above already ran, so after this hoist every
            // fallible readback completes before anything touches disk.
            bool writeResidual = decomp != null
                && decomp.Stats != null
                && decomp.Stats.ResidualRequired
                && decomp.Residual != null;

            try
            {
                if (writeResidual)
                {
                    residualTex = await readBackResidualAsync(decomp.Residual);
                }

                WriteSurfaceTexture(surfaceTex, surfacePath, settings.OverwriteGenerated);
                WriteBaseTexture(baseTex, basePath, settings.OverwriteGenerated);

                if (decomp != null)
                {
                    // D-06: the split mesh is ALWAYS written (even when the residual is
                    // auto-dropped) so the output mesh carries the fitted vertex colors.
                    WriteMeshAsset(
                        decomp.Split,
                        decomp.Colors,
                        meshPath,
                        settings.OverwriteGenerated);

                    if (writeResidual)
                    {
                        WriteResidualExr(residualTex, residualPath, settings.OverwriteGenerated);
                        residualWritePath = residualPath;
                    }
                }
                else
                {
                    // D-06 stale-mesh fix: a decomposition-off reprocess re-binds the base
                    // PNG at _BaseResidualMap, but the previously generated split mesh keeps
                    // its fitted vertex colors (the mesh write is gated on decomp != null),
                    // so albedo = base × stale vertex colors double applies. Clear the
                    // existing mesh's colors to white IN PLACE so the scene reference stays
                    // intact and decomposition-off renders base-only. No-op when no mesh was
                    // generated yet.
                    ClearStaleMeshVertexColors(
                        ComposePath(inspection, settings, destinationFolder, ".asset"),
                        settings.OverwriteGenerated);
                }

                // D-07: bind the residual EXR when decomposed, the base PNG otherwise;
                // null leaves _BaseResidualMap at its white {} default (D-13 no-texture).
                string baseResidualPath = decomp != null ? residualWritePath : basePath;
                WriteMaterial(inspection, surfacePath, baseResidualPath, materialPath, settings.OverwriteGenerated);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(surfaceTex);
                UnityEngine.Object.DestroyImmediate(baseTex);
                if (residualTex != null)
                {
                    UnityEngine.Object.DestroyImmediate(residualTex);
                }
            }

            return new NamerGeneratedAsset
            {
                MaterialPath = materialPath,
                BaseTexturePath = basePath,
                SurfaceTexturePath = surfacePath,
                MeshPath = decomp != null ? meshPath : null,
                ResidualTexturePath = decomp != null ? residualWritePath : null,
            };
        }

        /// <summary>
        /// Pre-flights every target path for a whole batch before any GPU work or disk
        /// write (T-03-02 / D-04). An overwrite refusal or an escaping prefix/suffix
        /// surfaces here as a blocking error, so a multi-material batch never leaves a
        /// partially generated asset set behind.
        /// </summary>
        public static void PreflightTargets(
            NamerSourceModel model,
            NamerProcessorSettings settings,
            string destinationFolder,
            bool decomposed = false)
        {
            ValidatePrefixAndSuffix(settings);

            foreach (NamerMaterialInspection inspection in model.Materials)
            {
                EnsureWritableTarget(
                    ComposePath(inspection, settings, destinationFolder, "_Surface.png"),
                    settings.OverwriteGenerated);
                EnsureWritableTarget(
                    ComposePath(inspection, settings, destinationFolder, "_Base.png"),
                    settings.OverwriteGenerated);
                EnsureWritableTarget(
                    ComposePath(inspection, settings, destinationFolder, ".mat"),
                    settings.OverwriteGenerated);

                if (decomposed)
                {
                    // T-03-02: the decomposition targets are pre-flighted too, so an
                    // overwrite refusal on the residual EXR or mesh asset surfaces BEFORE
                    // any GPU work (never a partially-written decomposition set).
                    EnsureWritableTarget(
                        ComposePath(inspection, settings, destinationFolder, "_Residual.exr"),
                        settings.OverwriteGenerated);
                    EnsureWritableTarget(
                        ComposePath(inspection, settings, destinationFolder, ".asset"),
                        settings.OverwriteGenerated);
                }
            }
        }

        /// <summary>
        /// Composes one generated-asset path from the configured destination, the
        /// sanitized material name, and the validated prefix/suffix (D-02).
        /// </summary>
        public static string ComposePath(
            NamerMaterialInspection inspection,
            NamerProcessorSettings settings,
            string destinationFolder,
            string extension)
        {
            string safeName = SanitizeFileName(inspection.Material != null ? inspection.Material.name : "Unnamed");
            string prefix = settings.Prefix ?? string.Empty;
            string suffix = settings.Suffix ?? string.Empty;
            return destinationFolder + prefix + safeName + suffix + extension;
        }

        /// <summary>
        /// Composes the per-selection destination subfolder where generated assets live.
        /// Shared by <see cref="NamerProcessor"/> and the processor window so both agree on
        /// where generated assets are written and read back (D-01/D-02). Reuses
        /// <see cref="SanitizeFileName"/> for the selection name.
        /// </summary>
        public static string ComposeDestinationFolder(string destination, string selectionName)
        {
            return destination.TrimEnd('/', '\\') + "/" + SanitizeFileName(selectionName) + "/";
        }

        /// <summary>
        /// The single shared file-name sanitizer (D-02, T-03-01). Strips path separators,
        /// the colon, and <see cref="Path.GetInvalidFileNameChars"/>, trims, and falls back
        /// to <c>"Unnamed"</c> when nothing valid remains. <see cref="NamerProcessor"/>
        /// consumes this same method for the per-selection subfolder name.
        /// </summary>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "Unnamed";
            }

            char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                if (c == '/' || c == '\\' || c == ':' || Array.IndexOf(invalidFileNameChars, c) >= 0)
                {
                    continue;
                }

                builder.Append(c);
            }

            string result = builder.ToString().Trim();
            return string.IsNullOrEmpty(result) ? "Unnamed" : result;
        }

        // ---------------------------------------------------------------------
        // Destination confinement (T-03-01)
        // ---------------------------------------------------------------------

        private static void ValidateDestinationFolder(string destinationFolder)
        {
            if (string.IsNullOrEmpty(destinationFolder))
            {
                throw new InvalidOperationException("Destination folder must not be empty.");
            }

            string fullDestination = Path.GetFullPath(destinationFolder);
            string assetsFullPath = Path.GetFullPath(Application.dataPath);

            if (!fullDestination.Equals(assetsFullPath, StringComparison.OrdinalIgnoreCase)
                && !fullDestination.StartsWith(assetsFullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Destination '" + destinationFolder + "' must resolve under the project Assets/ folder.");
            }
        }

        // ---------------------------------------------------------------------
        // Prefix/suffix + composed-path confinement (T-03-01)
        // ---------------------------------------------------------------------

        private static void ValidatePrefixAndSuffix(NamerProcessorSettings settings)
        {
            ValidatePathSegment(settings.Prefix ?? string.Empty, "Prefix");
            ValidatePathSegment(settings.Suffix ?? string.Empty, "Suffix");
        }

        private static void ValidatePathSegment(string value, string fieldName)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            if (value.IndexOf("..", StringComparison.Ordinal) >= 0
                || value.IndexOf('/') >= 0
                || value.IndexOf('\\') >= 0
                || value.IndexOf(':') >= 0)
            {
                throw new InvalidOperationException(
                    fieldName + " must not contain '..' or path separators ('/', '\\', ':').");
            }
        }

        internal static void ValidateComposedPath(string path, string destinationFolder)
        {
            string fullPath = Path.GetFullPath(path);
            string fullDestination = Path.GetFullPath(destinationFolder.TrimEnd('/', '\\'));

            if (!fullPath.Equals(fullDestination, StringComparison.OrdinalIgnoreCase)
                && !fullPath.StartsWith(fullDestination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Generated path escapes the destination folder: '" + path + "'.");
            }
        }

        // ---------------------------------------------------------------------
        // Texture writes (Pattern 2: import-then-stamp)
        // ---------------------------------------------------------------------

        private static void WriteSurfaceTexture(Texture2D texture, string path, bool overwriteGenerated)
        {
            EnsureWritableTarget(path, overwriteGenerated);

            byte[] png = ImageConversion.EncodeToPNG(texture);
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("No TextureImporter found for generated surface texture '" + path + "'.");
            }

            // GEN-04: packed surface must be linear, uncompressed, point-filtered, no mips.
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.SaveAndReimport();

            Stamp(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        }

        private static void WriteBaseTexture(Texture2D texture, string path, bool overwriteGenerated)
        {
            EnsureWritableTarget(path, overwriteGenerated);

            byte[] png = ImageConversion.EncodeToPNG(texture);
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("No TextureImporter found for generated base texture '" + path + "'.");
            }

            // D-06: base color imports sRGB; leave compression/filter/mips at color defaults.
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.SaveAndReimport();

            Stamp(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        }

        private static void WriteResidualExr(Texture2D texture, string path, bool overwriteGenerated)
        {
            EnsureWritableTarget(path, overwriteGenerated);

            byte[] exr = ImageConversion.EncodeToEXR(texture);
            File.WriteAllBytes(path, exr);
            AssetDatabase.ImportAsset(path);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("No TextureImporter found for generated residual texture '" + path + "'.");
            }

            // D-02 / CR-02: the residual is a plain float map sampled with hardware
            // bilinear at runtime (NamerDecompOutput contract), while FilterMode.Point is
            // only correct for the bit-packed surface texture. Bilinear keeps the saved
            // reduced-resolution asset consistent with the bilinear-resampled MaxError the
            // adaptive search reports. Still linear, uncompressed, no mips, Repeat (D-02).
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.SaveAndReimport();

            Stamp(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        }

        private static void WriteMeshAsset(NamerSplitResult split, Color32[] colors, string path, bool overwriteGenerated)
        {
            EnsureWritableTarget(path, overwriteGenerated);
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                // Idempotent reprocess (04.1 UAT regression): CreateAsset over an existing
                // path replaces — i.e. DESTROYS — the asset instance, so a live renderer
                // wearing the previous generated split mesh reads sharedMesh == null and
                // the model vanishes from the scene. Overwrite the EXISTING asset's data
                // in place instead so scene references keep pointing at valid geometry
                // (the mesh-side analogue of the material D-04 idempotency).
                existing.Clear(false);
                ApplySplitStreams(existing, split, colors);
                EditorUtility.SetDirty(existing);
                // WR-04 (04.1 review): persist ONLY this mesh. SaveAssets() flushes every
                // dirty asset in the project — unrelated in-progress user edits included —
                // contradicting WriteMaterial's discipline above (a NAMER run must never
                // force-commit the user's unsaved work).
                AssetDatabase.SaveAssetIfDirty(existing);
            }
            else
            {
                Mesh outMesh = new Mesh { name = Path.GetFileNameWithoutExtension(path) };
                ApplySplitStreams(outMesh, split, colors);
                AssetDatabase.CreateAsset(outMesh, path);
            }

            Stamp(AssetDatabase.LoadAssetAtPath<Mesh>(path));
        }

        /// <summary>
        /// D-06 stale-mesh fix: clears the vertex colors of an existing generated split
        /// mesh to white IN PLACE (same asset instance, same path) so a decomposition-off
        /// reprocess — which re-binds the base PNG while the mesh write stays skipped —
        /// renders base-only instead of base × previously fitted vertex colors. The in-place
        /// overwrite keeps scene references pointing at valid geometry (the same discipline
        /// as <see cref="WriteMeshAsset"/>'s existing overwrite path). No-op when no mesh
        /// asset exists at the composed path yet.
        /// </summary>
        private static void ClearStaleMeshVertexColors(string path, bool overwriteGenerated)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                return;
            }

            EnsureWritableTarget(path, overwriteGenerated);

            int vertexCount = existing.vertexCount;
            if (vertexCount <= 0)
            {
                return;
            }

            Color32[] white = new Color32[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                white[i] = new Color32(255, 255, 255, 255);
            }

            existing.colors32 = white;
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssetIfDirty(existing);
        }

        /// <summary>
        /// Blocking surface + encoded-base readback pair injected by
        /// <see cref="Generate"/> (completed-task contract): both RGBA32 requests are
        /// issued, then both completed via
        /// <see cref="AsyncGPUReadbackRequest.WaitForCompletion"/> — which keeps each
        /// request valid within the same tick — before the shared tail harvests each
        /// one into owned managed bytes (seam symmetry with
        /// <see cref="ReadBackPairAsync"/>'s per-request harvest).
        /// </summary>
        internal static Task<(byte[] surface, byte[] encodedBase)> ReadBackPairSync(
            RenderTexture surface,
            RenderTexture encodedBase)
        {
            AsyncGPUReadbackRequest surfaceRequest =
                NamerComputePipeline.RequestReadback(surface, 0, TextureFormat.RGBA32);
            AsyncGPUReadbackRequest baseRequest =
                NamerComputePipeline.RequestReadback(encodedBase, 0, TextureFormat.RGBA32);

            surfaceRequest.forcePlayerLoopUpdate = true;
            baseRequest.forcePlayerLoopUpdate = true;

            surfaceRequest.WaitForCompletion();
            baseRequest.WaitForCompletion();

            byte[] surfaceBytes = FinishReadBackPair(surfaceRequest);
            byte[] baseBytes = FinishReadBackPair(baseRequest);

            return Task.FromResult((surfaceBytes, baseBytes));
        }

        /// <summary>
        /// Awaitable surface + encoded-base readback pair injected by
        /// <see cref="GenerateAsync"/>: both RGBA32 requests are issued together (the
        /// same GPU-side pairing as <see cref="ReadBackPairSync"/>), and each
        /// request's error gate plus owned-byte harvest runs INSIDE its own await
        /// continuation — Unity 6 edit mode disposes a fulfilled request on the next
        /// editor update (probe r17), and at large sizes the two fulfillments
        /// straddle updates, so the first-completed request's data must not wait for
        /// the second. A surface error therefore throws before the base request is
        /// awaited; the abandoned base task cannot change the outcome (the seam has
        /// already failed with the identical message) and its unobserved exception,
        /// if any, is finalizer noise, not a crash.
        /// </summary>
        internal static async Task<(byte[] surface, byte[] encodedBase)> ReadBackPairAsync(
            RenderTexture surface,
            RenderTexture encodedBase)
        {
            Task<AsyncGPUReadbackRequest> surfaceTask =
                NamerComputePipeline.RequestReadbackAsync(surface, 0, TextureFormat.RGBA32);
            Task<AsyncGPUReadbackRequest> baseTask =
                NamerComputePipeline.RequestReadbackAsync(encodedBase, 0, TextureFormat.RGBA32);

            byte[] surfaceBytes = FinishReadBackPair(await surfaceTask);
            byte[] baseBytes = FinishReadBackPair(await baseTask);

            return (surfaceBytes, baseBytes);
        }

        /// <summary>
        /// Shared tail of <see cref="ReadBackPairSync"/> and
        /// <see cref="ReadBackPairAsync"/>: error gate plus owned-byte harvest
        /// inside the caller's continuation window. Throws the generation-time "no
        /// files were written" <see cref="InvalidOperationException"/> on a failed
        /// readback, then copies the request's data into a managed array so no
        /// <see cref="AsyncGPUReadbackRequest"/> state escapes the pair readers.
        /// </summary>
        private static byte[] FinishReadBackPair(AsyncGPUReadbackRequest request)
        {
            if (request.hasError)
            {
                throw new InvalidOperationException(
                    "GPU readback failed while generating NAMER assets; no files were written.");
            }

            NativeArray<byte> data = request.GetData<byte>();
            try
            {
                byte[] managed = new byte[data.Length];
                data.CopyTo(managed);
                return managed;
            }
            finally
            {
                data.Dispose();
            }
        }

        /// <summary>
        /// Reads the pool-leased residual render target back as RGBAHalf and returns a
        /// readable RGBAHalf <see cref="Texture2D"/> so <c>ImageConversion.EncodeToEXR</c>
        /// emits a 16-bit-half EXR (D-02 — the residual is never PNG).
        /// </summary>
        private static Texture2D ReadBackResidual(RenderTexture residual)
        {
            AsyncGPUReadbackRequest request =
                NamerComputePipeline.RequestReadback(residual, 0, TextureFormat.RGBAHalf);
            request.forcePlayerLoopUpdate = true;
            request.WaitForCompletion();

            return FinishReadBackResidual(request, residual.width, residual.height);
        }

        /// <summary>
        /// Awaitable mirror of <see cref="ReadBackResidual"/> injected by
        /// <see cref="GenerateAsync"/>: the same RGBAHalf request released to the
        /// editor loop via <see cref="NamerComputePipeline.RequestReadbackAsync"/>
        /// instead of blocking in
        /// <see cref="AsyncGPUReadbackRequest.WaitForCompletion"/>.
        /// </summary>
        private static async Task<Texture2D> ReadBackResidualAsync(RenderTexture residual)
        {
            AsyncGPUReadbackRequest request =
                await NamerComputePipeline.RequestReadbackAsync(residual, 0, TextureFormat.RGBAHalf);

            return FinishReadBackResidual(request, residual.width, residual.height);
        }

        /// <summary>
        /// Shared tail of <see cref="ReadBackResidual"/> and
        /// <see cref="ReadBackResidualAsync"/>: error gate + raw RGBAHalf load into a
        /// linear readable texture. Throws on a failed readback so the WR-04 / T-03-02
        /// "no files were written" contract holds on both paths.
        /// </summary>
        private static Texture2D FinishReadBackResidual(AsyncGPUReadbackRequest request, int w, int h)
        {
            if (request.hasError)
            {
                throw new InvalidOperationException(
                    "GPU readback failed while reading the decomposition residual; no files were written.");
            }

            NativeArray<byte> data = request.GetData<byte>();
            try
            {
                Texture2D texture = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
                texture.LoadRawTextureData(data);
                texture.Apply(false, false);
                return texture;
            }
            finally
            {
                data.Dispose();
            }
        }

        /// <summary>
        /// Assigns every split-mesh stream (positions/normals/tangents/UVs, fitted vertex
        /// colors, bindposes-before-boneWeights, sub-mesh triangles, bounds) onto the given
        /// mesh — used both for a fresh asset and for the in-place overwrite path of
        /// <see cref="WriteMeshAsset"/>. The target must be empty (fresh or cleared).
        /// </summary>
        private static void ApplySplitStreams(Mesh target, NamerSplitResult split, Color32[] colors)
        {
            if (split.VertexCount > ushort.MaxValue)
            {
                target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            target.SetVertices(split.Positions);
            target.SetNormals(split.Normals);
            target.SetTangents(split.Tangents);
            target.SetUVs(0, split.Uvs);

            // Lightmap channels must survive the swap or a lightmapped renderer keeps its
            // lightmap index but samples with missing UVs (Codex PR #1 review).
            if (split.Uv2 != null)
            {
                target.SetUVs(1, split.Uv2);
            }

            if (split.Uv3 != null)
            {
                target.SetUVs(2, split.Uv3);
            }

            target.colors32 = colors;

            // bindposes must be assigned before boneWeights on a skinned mesh or a
            // SkinnedMeshRenderer may not render the swapped sharedMesh (gap 3b).
            if (split.Bindposes != null)
            {
                target.bindposes = split.Bindposes;
            }

            if (split.BoneWeights != null)
            {
                // Variable-count API: preserves meshes authored with more than four
                // influences per vertex (Codex PR #1 review). SetBoneWeights takes
                // NativeArrays only — wrap the managed arrays for the call; the mesh
                // copies the data, so the temporaries die with the using scope.
                using (NativeArray<byte> bonesPerVertex = new NativeArray<byte>(split.BonesPerVertex, Allocator.Temp))
                using (NativeArray<BoneWeight1> boneWeights = new NativeArray<BoneWeight1>(split.BoneWeights, Allocator.Temp))
                {
                    target.SetBoneWeights(bonesPerVertex, boneWeights);
                }
            }

            target.subMeshCount = split.SubMeshTriangles.Length;
            for (int i = 0; i < split.SubMeshTriangles.Length; i++)
            {
                target.SetTriangles(split.SubMeshTriangles[i], i);
            }

            target.RecalculateBounds();
        }

        // ---------------------------------------------------------------------
        // Material write (D-07 metadata contract)
        // ---------------------------------------------------------------------

        private static void WriteMaterial(
            NamerMaterialInspection inspection,
            string surfacePath,
            string baseResidualPath,
            string materialPath,
            bool overwriteGenerated)
        {
            EnsureWritableTarget(materialPath, overwriteGenerated);

            Shader shader = Shader.Find("GraffitiEntertainment.Namer/NAMER");
            if (shader == null)
            {
                throw new InvalidOperationException(
                    "Shader 'GraffitiEntertainment.Namer/NAMER' was not found. Ensure the NAMER shader compiled and imported.");
            }

            Material material = new Material(shader);
            material.name = Path.GetFileNameWithoutExtension(materialPath);

            material.SetTexture("_SurfaceMap", AssetDatabase.LoadAssetAtPath<Texture2D>(surfacePath));
            if (baseResidualPath != null)
            {
                material.SetTexture("_BaseResidualMap", AssetDatabase.LoadAssetAtPath<Texture2D>(baseResidualPath));
            }

            material.SetColor("_BaseColor", inspection.BaseColor);
            material.SetColor("_EmissionColor", inspection.EmissionColor);
            material.SetFloat("_OcclusionStrength", inspection.OcclusionStrength);
            // ao-unmultiply-roundtrip (contract C): persist the pack-time un-multiply
            // strength so the runtime decode re-multiplies by exactly what the pack
            // divided with (legacy materials keep the shader's neutral 0 default).
            material.SetFloat("_AoUnmultiplyStrength", inspection.AoUnmultiplyStrength);
            // Decode-time roughness bias persisted so the runtime decode matches the preview (legacy materials keep the shader's neutral 0 default).
            material.SetFloat("_RoughnessBias", inspection.RoughnessBias);
            material.SetFloat("_Cutoff", inspection.Cutoff);

            // Channel gates as runtime settings (x8k): persist the seven shaded-view
            // gate floats so the generated material matches the processor window's
            // dip-switch row (legacy materials keep the shader's neutral 1.0 default).
            material.SetFloat("_DbgEnableResidual", inspection.DbgEnableResidual);
            material.SetFloat("_DbgEnableRoughness", inspection.DbgEnableRoughness);
            material.SetFloat("_DbgEnableAO", inspection.DbgEnableAO);
            material.SetFloat("_DbgEnableMetallic", inspection.DbgEnableMetallic);
            material.SetFloat("_DbgEnableEmissive", inspection.DbgEnableEmissive);
            material.SetFloat("_DbgEnableVertexColor", inspection.DbgEnableVertexColor);
            material.SetFloat("_DbgEnableNormal", inspection.DbgEnableNormal);
            // The roughness-off neutral is the source material's roughness — the
            // exact value the preview writes live in the After pane. Render-identical
            // at the default gate 1 because the neutral is a dead input there.
            material.SetFloat("_DbgRoughnessNeutral", inspection.Roughness);

            if (inspection.EmissionMap != null || IsNonBlack(inspection.EmissionColor))
            {
                material.SetFloat("_EMISSION", 1f);
                material.EnableKeyword("_EMISSION");
            }

            if (IsAlphaTested(inspection))
            {
                material.SetFloat("_ALPHATEST_ON", 1f);
                material.EnableKeyword("_ALPHATEST_ON");
            }

            if (inspection.SurfaceType > 0f)
            {
                material.SetFloat("_Surface", 1f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.renderQueue = (int)RenderQueue.Transparent;
                material.SetOverrideTag("RenderType", "Transparent");
            }

            string sourceIdentity = ResolveSourceIdentity(inspection);
            if (!string.IsNullOrEmpty(sourceIdentity))
            {
                // D-04 idempotent reprocess: record the source identity so a later Process
                // resolves back to the original. SetOverrideTag is serialized into the .mat
                // stringTagMap by CreateAsset itself, so no SaveAssets is needed (which would
                // re-serialize other dirty assets and break source immutability).
                material.SetOverrideTag(NamerEditorConstants.SourceTag, sourceIdentity);
            }

            Material existing = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (existing != null)
            {
                // Idempotent reprocess (D-04, material side): CreateAsset over an
                // existing path replaces — i.e. DESTROYS — the asset instance, so any
                // live scene or panel reference to the previous generated material
                // serializes as null on the next save. CopySerialized replaces every
                // serialized field — keywords, tags, textures — onto the EXISTING
                // instance instead, keeping those references alive (the material
                // analogue of WriteMeshAsset's in-place overwrite).
                EditorUtility.CopySerialized(material, existing);
                UnityEngine.Object.DestroyImmediate(material);
                EditorUtility.SetDirty(existing);
                // WR-04: persist ONLY this material — never force-commit unrelated
                // in-progress user work.
                AssetDatabase.SaveAssetIfDirty(existing);
                Stamp(existing);
                return;
            }

            AssetDatabase.CreateAsset(material, materialPath);
            Stamp(AssetDatabase.LoadAssetAtPath<Material>(materialPath));
        }

        /// <summary>
        /// Records the source asset identity (<c>"&lt;guid&gt;|&lt;localFileId&gt;"</c>) of
        /// the inspection's source material so a later re-process resolves back to the
        /// original material (D-04 idempotent regeneration). Empty when the source is not a
        /// persistent asset.
        /// </summary>
        private static string ResolveSourceIdentity(NamerMaterialInspection inspection)
        {
            Material source = inspection.Material;
            if (source == null)
            {
                return string.Empty;
            }

            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId)
                ? guid + "|" + localId
                : string.Empty;
        }

        /// <summary>
        /// Detects alpha-testing on the source material: URP Lit exposes the
        /// <c>_AlphaClip</c> toggle, Standard uses <c>_Mode == 1</c> (cutout).
        /// </summary>
        private static bool IsAlphaTested(NamerMaterialInspection inspection)
        {
            Material source = inspection.Material;
            if (source == null)
            {
                return false;
            }

            if (inspection.IsUrpLit && source.HasProperty("_AlphaClip"))
            {
                return source.GetFloat("_AlphaClip") > 0f;
            }

            if (inspection.IsStandard && source.HasProperty("_Mode"))
            {
                return Mathf.Approximately(source.GetFloat("_Mode"), 1f);
            }

            return false;
        }

        private static bool IsNonBlack(Color color)
        {
            return color.r > 0f || color.g > 0f || color.b > 0f;
        }

        // ---------------------------------------------------------------------
        // Overwrite gate + label stamping (D-04, T-03-02)
        // ---------------------------------------------------------------------

        internal static void EnsureWritableTarget(string path, bool overwriteGenerated)
        {
            UnityEngine.Object existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (existing == null)
            {
                return;
            }

            bool stamped = Array.IndexOf(AssetDatabase.GetLabels(existing), NamerEditorConstants.GeneratedLabel) >= 0;
            if (!stamped)
            {
                throw new InvalidOperationException(
                    "Refusing to overwrite non-generated asset '" + path + "'. "
                    + "Only NamerGenerated-stamped assets in the destination folder can be overwritten.");
            }

            if (!overwriteGenerated)
            {
                throw new InvalidOperationException(
                    "Refusing to overwrite '" + path + "' because 'Overwrite generated' is disabled. "
                    + "Enable the 'Overwrite generated' toggle in the processor window's Output section to replace NamerGenerated assets.");
            }
        }

        internal static void Stamp(UnityEngine.Object asset)
        {
            if (asset == null)
            {
                return;
            }

            AssetDatabase.SetLabels(asset, new[] { NamerEditorConstants.GeneratedLabel });
        }
    }

    /// <summary>
    /// Written paths for one generated NAMER asset set (material + base + surface textures).
    /// <see cref="MeshPath"/> and <see cref="ResidualTexturePath"/> are only populated when
    /// decomposition is enabled; <see cref="ResidualTexturePath"/> stays empty when the
    /// residual was auto-dropped (D-13).
    /// </summary>
    public sealed class NamerGeneratedAsset
    {
        public string MaterialPath;
        public string BaseTexturePath;
        public string SurfaceTexturePath;
        public string MeshPath;
        public string ResidualTexturePath;
    }

    /// <summary>
    /// In-memory decomposition result handed from <see cref="NamerProcessor"/> to
    /// <see cref="AssetGenerator.Generate"/>. <see cref="Residual"/> is a pool-leased
    /// render target owned by the caller's <see cref="NamerDecompPipeline"/>; it is read
    /// back synchronously inside Generate and must not be disposed until afterwards.
    /// </summary>
    public sealed class NamerDecompData
    {
        public NamerSplitResult Split;
        public Color32[] Colors;
        public RenderTexture Residual;
        public NamerDecompErrorStats Stats;
    }
}
