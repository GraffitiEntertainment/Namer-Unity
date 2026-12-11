using GraffitiEntertainment.Namer.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace GraffitiEntertainment.Namer.Tests
{
    public sealed class NamerLodWindowTests
    {
        GameObject root;
        LODGroup group;
        Renderer near;
        Renderer far;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Test group");
            group = root.AddComponent<LODGroup>();
            near = root.AddComponent<MeshRenderer>();
            var child = new GameObject("Far");
            child.transform.SetParent(root.transform);
            far = child.AddComponent<SkinnedMeshRenderer>();
            group.SetLODs(new[] {new LOD(0.5f, new[] {near}), new LOD(0.1f, new[] {far})});
            Undo.IncrementCurrentGroup();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        [Test]
        public void PerspectiveConversionUsesLargestAbsoluteScaleAndBias()
        {
            group.size = 2;
            root.transform.localScale = new Vector3(-3, 1, 2);
            float factor = NamerLodWindow.DistanceScale(group, 90, 1.5f);
            Assert.That(factor / 0.5f, Is.EqualTo(9f).Within(0.0001f));
        }

        [Test]
        public void EditingPreservesRendererListsAndRejectsReversedTransitions()
        {
            var levels = group.GetLODs();
            Assert.IsFalse(NamerLodWindow.SetTransition(group, levels, 0, 0.09f));
            Assert.IsFalse(NamerLodWindow.SetTransition(group, levels, 1, float.NaN));
            Assert.IsTrue(NamerLodWindow.SetTransition(group, levels, 0, 0.3f));
            Assert.IsTrue(NamerLodWindow.SetTransition(group, levels, 1, 0));
            var updated = group.GetLODs();
            Assert.AreEqual(0.3f, updated[0].screenRelativeTransitionHeight);
            Assert.AreEqual(0, updated[1].screenRelativeTransitionHeight);
            Assert.AreSame(near, updated[0].renderers[0]);
            Assert.AreSame(far, updated[1].renderers[0]);
        }

        [Test]
        public void DistantMaterialCanReplaceAllSlotsOrOneAndUndo()
        {
            var shader = Shader.Find("Hidden/InternalErrorShader");
            var original = new Material(shader);
            var vertex = new Material(shader);
            try
            {
                near.sharedMaterials = far.sharedMaterials = new[] {original, original};
                NamerLodWindow.AssignMaterial(far, vertex, -1);
                CollectionAssert.AreEqual(new[] {vertex, vertex}, far.sharedMaterials);
                NamerLodWindow.AssignMaterial(far, original, 1);
                CollectionAssert.AreEqual(new[] {vertex, original}, far.sharedMaterials);
                CollectionAssert.AreEqual(new[] {original, original}, near.sharedMaterials);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                CollectionAssert.AreEqual(new[] {original, original}, far.sharedMaterials);
            }
            finally
            {
                Object.DestroyImmediate(original);
                Object.DestroyImmediate(vertex);
            }
        }
    }
}
