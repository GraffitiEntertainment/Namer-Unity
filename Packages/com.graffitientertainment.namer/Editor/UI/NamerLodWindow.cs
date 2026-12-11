using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace GraffitiEntertainment.Namer.Editor
{
    [InitializeOnLoad]
    public sealed class NamerLodWindow : EditorWindow
    {
        [SerializeField] GameObject root;
        [SerializeField] Camera referenceCamera;
        [SerializeField] float fieldOfView = 60;
        [SerializeField] int units;
        [SerializeField] int selected;
        Vector2 scroll;
        LODGroup previewGroup;
        int previewLevel = -1;

        static NamerLodWindow()
        {
            UnityEditor.Editor.finishedDefaultHeaderGUI += DrawHeader;
        }

        static void DrawHeader(UnityEditor.Editor editor)
        {
            if (editor.targets.Length != 1 || !(editor.target is GameObject go) || !go.scene.IsValid()) return;
            if (!go.TryGetComponent<LODGroup>(out _) && !go.TryGetComponent<MeshRenderer>(out _)
                && !go.TryGetComponent<SkinnedMeshRenderer>(out _)) return;
            if (GUILayout.Button("NAMER  ·  Mesh LODs")) OpenFor(go);
        }

        [MenuItem("Tools/NAMER/Mesh LODs")]
        public static void Open() => OpenFor(Selection.activeGameObject);

        [MenuItem("CONTEXT/LODGroup/Edit with NAMER")]
        static void OpenFromGroup(MenuCommand command) => OpenFor(((LODGroup)command.context).gameObject);

        static void OpenFor(GameObject go)
        {
            var window = GetWindow<NamerLodWindow>("NAMER LODs");
            window.minSize = new Vector2(360, 300);
            window.SetTarget(go);
        }

        void SetTarget(GameObject go)
        {
            StopPreview();
            var parent = go ? go.GetComponentInParent<LODGroup>(true) : null;
            root = parent ? parent.gameObject : go;
            selected = 0;
            scroll = Vector2.zero;
            Repaint();
        }

        void OnEnable()
        {
            EditorApplication.hierarchyChanged += Repaint;
            Undo.undoRedoPerformed += Refresh;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        void OnDisable()
        {
            EditorApplication.hierarchyChanged -= Repaint;
            Undo.undoRedoPerformed -= Refresh;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            StopPreview();
        }

        void OnPlayMode(PlayModeStateChange state) => Refresh();
        void Refresh() { StopPreview(); Repaint(); }
        void OnSelectionChange() => Repaint();

        void StopPreview()
        {
            if (previewGroup) previewGroup.ForceLOD(-1);
            previewGroup = null;
            previewLevel = -1;
            SceneView.RepaintAll();
        }

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var target = (GameObject)EditorGUILayout.ObjectField(root, typeof(GameObject), true);
                if (target != root) SetTarget(target);
                if (GUILayout.Button("Use selection", EditorStyles.toolbarButton)) SetTarget(Selection.activeGameObject);
            }
            if (!root || !root.scene.IsValid() || EditorUtility.IsPersistent(root))
            {
                EditorGUILayout.HelpBox("Choose a scene object or drag its hierarchy root here.", MessageType.Info);
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Return to Edit Mode to author LODs.", MessageType.Info);
                return;
            }
            using var view = new EditorGUILayout.ScrollViewScope(scroll);
            scroll = view.scrollPosition;
            var group = root.GetComponent<LODGroup>();
            if (previewGroup && previewGroup != group) StopPreview();
            if (!group)
            {
                if (root.GetComponentInChildren<LODGroup>(true))
                {
                    EditorGUILayout.HelpBox("This hierarchy contains a group. Select its LOD Group object to edit it.", MessageType.Info);
                    return;
                }
                EditorGUILayout.LabelField("Create LOD group", EditorStyles.boldLabel);
                NamerLodTools.Draw(root);
                return;
            }
            var levels = group.GetLODs();
            if (levels.Length == 0)
            {
                EditorGUILayout.HelpBox("Add a renderer level in Unity’s LOD Group inspector.", MessageType.Info);
                return;
            }
            if (previewLevel >= levels.Length) StopPreview();
            selected = Mathf.Clamp(selected, 0, levels.Length - 1);
            DrawTransitions(group, levels);
            DrawPreview(group, levels);
            DrawMaterials(levels[selected]);
        }

        internal static float DistanceScale(LODGroup group, float fov, float bias)
        {
            var scale = group.transform.lossyScale;
            float worldSize = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            return worldSize * bias / (2f * Mathf.Tan(0.5f * fov * Mathf.Deg2Rad));
        }

        void DrawTransitions(LODGroup group, LOD[] levels)
        {
            EditorGUILayout.Space();
            units = GUILayout.Toolbar(units, new[] { "Screen height (%)", "Distance (world units)" });
            float factor = 0;
            if (units == 1)
            {
                referenceCamera = (Camera)EditorGUILayout.ObjectField("Reference camera", referenceCamera, typeof(Camera), true);
                if (!referenceCamera) fieldOfView = EditorGUILayout.Slider("Vertical FOV", fieldOfView, 1, 179);
                float fov = referenceCamera ? referenceCamera.fieldOfView : fieldOfView;
                factor = DistanceScale(group, fov, QualitySettings.lodBias);
                if ((referenceCamera && referenceCamera.orthographic) || !(factor > 0))
                {
                    EditorGUILayout.HelpBox("Distance needs a perspective camera and a group with positive world size. Use screen height for orthographic views.", MessageType.Info);
                    return;
                }
                EditorGUILayout.LabelField($"Approximate at {fov:0.#}° vertical FOV and {QualitySettings.lodBias:0.##}× LOD bias", EditorStyles.miniLabel);
            }
            for (int i = 0; i < levels.Length; i++)
            {
                float height = levels[i].screenRelativeTransitionHeight;
                string label = i + 1 == levels.Length ? $"LOD {i} → Cull" : $"LOD {i} → {i + 1}";
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Toggle(selected == i, label, EditorStyles.miniButton, GUILayout.Width(112)) && selected != i)
                    {
                        StopPreview();
                        selected = i;
                    }
                    EditorGUI.BeginChangeCheck();
                    float value = units == 0 ? height * 100 : height > 0 ? factor / height : 0;
                    value = EditorGUILayout.DelayedFloatField(value, GUILayout.MinWidth(56));
                    if (EditorGUI.EndChangeCheck())
                    {
                        float next = units == 0 ? value / 100 : value == 0 ? 0 : factor / value;
                        if (!SetTransition(group, levels, i, next))
                            ShowNotification(new GUIContent("Keep heights decreasing and distances increasing."));
                    }
                    GUILayout.Label($"{Triangles(levels[i]):N0} tris", EditorStyles.miniLabel, GUILayout.Width(96));
                }
            }
            EditorGUILayout.LabelField("Set the final field to 0 to disable distance culling.", EditorStyles.miniLabel);
        }

        internal static bool SetTransition(LODGroup group, LOD[] levels, int index, float height)
        {
            if (!(height >= 0 && height <= 1)) return false;
            if (index > 0 && height >= levels[index - 1].screenRelativeTransitionHeight) return false;
            if (index + 1 < levels.Length && height <= levels[index + 1].screenRelativeTransitionHeight) return false;
            Undo.RecordObject(group, "Change LOD transition");
            levels[index].screenRelativeTransitionHeight = height;
            group.SetLODs(levels);
            PrefabUtility.RecordPrefabInstancePropertyModifications(group);
            SceneView.RepaintAll();
            return true;
        }

        void DrawPreview(LODGroup group, LOD[] levels)
        {
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"LOD {selected}  ·  {levels[selected].renderers.Length} renderers", EditorStyles.boldLabel);
                if (GUILayout.Button(previewLevel == selected ? "Resume automatic" : "Preview in scene", GUILayout.Width(132)))
                {
                    if (previewLevel == selected) StopPreview();
                    else
                    {
                        previewGroup = group;
                        previewLevel = selected;
                        group.ForceLOD(selected);
                        SceneView.RepaintAll();
                    }
                }
            }
        }

        static Mesh MeshFor(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skin) return skin.sharedMesh;
            return renderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        }

        static long Triangles(LOD level)
        {
            long total = 0;
            foreach (var renderer in level.renderers)
            {
                if (!renderer) continue;
                var mesh = MeshFor(renderer);
                if (!mesh) continue;
                for (int i = 0; i < mesh.subMeshCount; i++)
                    if (mesh.GetTopology(i) == MeshTopology.Triangles) total += mesh.GetIndexCount(i) / 3;
            }
            return total;
        }

        internal static void AssignMaterial(Renderer renderer, Material replacement, int slot)
        {
            var slots = renderer.sharedMaterials;
            if (slots.Length == 0) return;
            if (slot == -1) Array.Fill(slots, replacement);
            else slots[slot] = replacement;
            Undo.RecordObject(renderer, "Change LOD material");
            renderer.sharedMaterials = slots;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            SceneView.RepaintAll();
        }

        static void DrawMaterials(LOD level)
        {
            var all = (Material)EditorGUILayout.ObjectField(
                new GUIContent("Apply to all slots", "Drop a material here to assign it to every renderer in this level."),
                null, typeof(Material), false);
            if (all)
                foreach (var renderer in level.renderers)
                    if (renderer) AssignMaterial(renderer, all, -1);

            foreach (var renderer in level.renderers)
            {
                if (!renderer) continue;
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                var mesh = MeshFor(renderer);
                bool colors = mesh && mesh.HasVertexAttribute(VertexAttribute.Color);
                EditorGUILayout.LabelField(renderer.name, EditorStyles.boldLabel);
                if (mesh) EditorGUILayout.LabelField(colors ? "Vertex colors available" : "No vertex colors", EditorStyles.miniLabel);
                var slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    EditorGUI.BeginChangeCheck();
                    var replacement = (Material)EditorGUILayout.ObjectField($"Slot {i}", slots[i], typeof(Material), false);
                    if (!EditorGUI.EndChangeCheck()) continue;
                    AssignMaterial(renderer, replacement, i);
                }
            }
        }
    }
}
