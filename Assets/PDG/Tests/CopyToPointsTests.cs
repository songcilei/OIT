using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PdgWorld.Tests
{
    public class CopyToPointsTests
    {
        string dir, assetPath, guid, bindingPath;
        bool hadResources, hadBindings;
        WorldGraph graph;
        GameObject prefab;
        [SetUp] public void Setup()
        {
            bindingPath = null;
            hadResources = AssetDatabase.IsValidFolder("Assets/Resources");
            hadBindings = AssetDatabase.IsValidFolder("Assets/Resources/" + CopyPrefabBinding.Folder);
            dir = Path.Combine(Path.GetTempPath(),"pdg-copy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            assetPath = AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-copy-fixture.prefab");
            var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try { prefab = PrefabUtility.SaveAsPrefabAsset(source,assetPath); }
            finally { Object.DestroyImmediate(source); }
            guid = AssetDatabase.AssetPathToGUID(assetPath);
            graph = ScriptableObject.CreateInstance<WorldGraph>(); graph.MakeExample(); graph.tiles = 1;
            graph.nodes.Find(n => n.op == Op.Scatter).value = 4;
        }
        [TearDown] public void Cleanup()
        {
            Object.DestroyImmediate(graph);
            if (bindingPath != null) AssetDatabase.DeleteAsset(bindingPath);
            void DeleteEmptyCreated(string path, bool existed)
            {
                if (!existed && Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) AssetDatabase.DeleteAsset(path);
            }
            DeleteEmptyCreated("Assets/Resources/"+CopyPrefabBinding.Folder,hadBindings);
            DeleteEmptyCreated("Assets/Resources",hadResources);
            AssetDatabase.DeleteAsset(assetPath);
            Directory.Delete(dir,true);
        }
        WorldNode Insert()
        {
            var output = graph.nodes.Find(n => n.op == Op.ForestOutput);
            var n = WorldNode.Create(Op.CopyToPoints,Vector2.zero); n.input = output.input; output.input = n.id;
            n.prefab = prefab; n.prefabGuid = guid; graph.nodes.Add(n); return n;
        }
        [Test] public void CopyBindsPrefabWithoutChangingFilteredPointsOrCacheKey()
        {
            var before = new WorldPlan(graph); var n = Insert(); var after = new WorldPlan(graph);
            Assert.AreSame(prefab,after.prefab);
            Assert.AreEqual(before.Key(0,0,Layer.Forest),after.Key(0,0,Layer.Forest));
            CollectionAssert.AreEqual(before.Generate(0,0,Layer.Forest).trees,after.Generate(0,0,Layer.Forest).trees);
            n.meshInstancesOnly = true; Assert.IsTrue(new WorldPlan(graph).meshInstancesOnly);
            n.prefab = null; Assert.Throws<ArgumentException>(() => new WorldPlan(graph));
            n.prefab = prefab; Insert(); Assert.Throws<ArgumentException>(() => new WorldPlan(graph));
        }
        [Test] public void ScatterAppearanceComesFromNodeNotSerializedHostSlots()
        {
            var go = new GameObject(); go.SetActive(false);
            try
            {
                using (var host = new SerializedObject(go.AddComponent<WorldHost>()))
                {
                    Assert.IsNull(host.FindProperty("scatterMeshes"));
                    Assert.IsNull(host.FindProperty("scatterMaterials"));
                    Assert.IsNotNull(host.FindProperty("urpMaterial"));
                }
                Insert().meshInstancesOnly = true;
                var plan = new WorldPlan(graph);
                CopyPrefabBinding.MeshPrototype(plan.prefab, out var mesh, out var material);
                Assert.AreSame(prefab.GetComponent<MeshFilter>().sharedMesh, mesh);
                Assert.AreSame(prefab.GetComponent<MeshRenderer>().sharedMaterial, material);
            }
            finally { Object.DestroyImmediate(go); }
        }
        [Test] public void FullCopiesRespectTileScaleAndCancelPendingOnUnload()
        {
            var queue = new CopyInstancePages(prefab); var p = new Page { x=103,z=104,size=16,trees=new[]{new Vector4(1,2,3,1.5f),Vector4.one} };
            try
            {
                queue.Submit(1,p); queue.Pump(1000,1);
                var t = Resources.FindObjectsOfTypeAll<Transform>().Single(o => o.name == "PDG copies 103,104");
                Assert.AreEqual(1,t.childCount); var copy = t.GetChild(0);
                Assert.AreEqual(new Vector3(1649,2,1667),copy.position); Assert.AreEqual(Vector3.one*1.5f,copy.localScale);
                Assert.IsNotNull(copy.GetComponent<BoxCollider>());
                queue.Remove(1); queue.Pump(1000); Assert.IsFalse(t);
            }
            finally { queue.Clear(); }
        }
        [Test] public void OneClickInsertionPreservesDownstreamAndSupportsUndo()
        {
            var window = ScriptableObject.CreateInstance<WorldGraphWindow>();
            try
            {
                window.Bind(graph);
                var scatter = graph.nodes.Find(n => n.op == Op.Scatter); var mask = graph.nodes.Find(n => n.op == Op.RoadMask);
                Undo.IncrementCurrentGroup(); window.InsertCopy(scatter); Undo.FlushUndoRecordObjects();
                var node = graph.nodes.Single(n => n.op == Op.CopyToPoints);
                Assert.AreEqual(scatter.id,node.input); Assert.AreEqual(node.id,mask.input);
                Undo.PerformUndo(); Assert.IsFalse(graph.nodes.Any(n => n.op == Op.CopyToPoints));
                Assert.AreEqual(scatter.id, graph.nodes.Find(n => n.op == Op.RoadMask).input);
            }
            finally { Object.DestroyImmediate(window); }
        }
        [UnityTest] public IEnumerator BakedHostWithoutGraphInstantiatesPublishedPrefab()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("Requires graphics");
            Insert(); CopyPrefabPublisher.Publish(prefab,guid);
            bindingPath = AssetDatabase.GetAssetPath(Resources.Load<CopyPrefabBinding>(CopyPrefabBinding.Folder+"/"+guid));
            var plan = new WorldPlan(graph); var path = Path.Combine(dir,"world.pdgw");
            PageStore.Bake(plan,Color.green,path,dir,default);
            using (var pack = new PageStore.Pack(path)) { Assert.AreEqual(3,pack.format); Assert.AreEqual(guid,pack.prefabGuid); }
            var go = new GameObject(); go.SetActive(false); var host = go.AddComponent<WorldHost>();
            try
            {
                host.bakedOnly = true; host.packOverride = path; host.radius = 0; go.SetActive(true);
                double until = EditorApplication.timeSinceStartup+12;
                var expected = plan.Generate(0,0,Layer.Forest).trees.Length; Assert.Greater(expected,0);
                while (EditorApplication.timeSinceStartup < until && !FindCopies()) yield return null;
                bool FindCopies() => Resources.FindObjectsOfTypeAll<Transform>().Any(t=> t.name == "PDG copies 0,0" && t.childCount == expected && t.GetChild(0).GetComponent<BoxCollider>());
                Assert.IsNull(host.Error); Assert.IsTrue(FindCopies()); Assert.AreEqual(0,host.Generated);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
