using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PdgWorld.Tests
{
    public sealed class GetAssetsTests
    {
        string folder;
        GameObject box, sphere;
        SceneSopGraph graph;
        static GameObject Save(string path, PrimitiveType shape)
        {
            var go = GameObject.CreatePrimitive(shape);
            try { return PrefabUtility.SaveAsPrefabAsset(go, path); }
            finally { Object.DestroyImmediate(go); }
        }
        [SetUp] public void Setup()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "PDGGetAssetsQA_" + Guid.NewGuid().ToString("N")));
            AssetDatabase.CreateFolder(folder, "Nested");
            box = Save(folder + "/Box.prefab", PrimitiveType.Cube);
            sphere = Save(folder + "/Nested/Sphere.prefab", PrimitiveType.Sphere);
            graph = ScriptableObject.CreateInstance<SceneSopGraph>();
        }
        [TearDown] public void Cleanup()
        {
            if (!EditorUtility.IsPersistent(graph)) Object.DestroyImmediate(graph);
            AssetDatabase.DeleteAsset(folder);
        }
        SopNode Add(SopOp op, params SopNode[] inputs) => graph.Add(op, op.ToString(), Vector2.zero, inputs);

        [Test] public void FolderAndMultiDropAreOneDeduplicatedSetAndNormalCreationIsAvailable()
        {
            var window = ScriptableObject.CreateInstance<SceneSopWindow>();
            var previous = DragAndDrop.objectReferences;
            try
            {
                window.Bind(graph);
                void Drop(params Object[] refs)
                {
                    DragAndDrop.objectReferences = refs;
                    int count = graph.nodes.Count;
                    Assert.IsTrue(window.AssetDrop(Vector2.one, false));
                    Assert.AreEqual(count, graph.nodes.Count);
                    Assert.IsTrue(window.AssetDrop(Vector2.one, true));
                    Assert.AreEqual(count + 1, graph.nodes.Count);
                }
                Drop(AssetDatabase.LoadMainAssetAtPath(folder), AssetDatabase.LoadMainAssetAtPath(folder + "/Nested"), sphere);
                Drop(sphere, box);
                foreach (var n in graph.nodes)
                {
                    Assert.AreEqual(SopOp.GetAssets, n.op);
                    Assert.AreEqual(0, n.Ports);
                    CollectionAssert.AreEqual(new[] { box, sphere }, n.prefabSet.entries.Select(x => x.prefab));
                    Assert.IsTrue(n.prefabSet.entries.All(e => e.weight == 1));
                }
                Drop(box);
                Assert.AreEqual(SopOp.GetAsset, graph.nodes.Last().op);
                var commands = new Dictionary<string, Action>();
                window.AddNodeCommands(Vector2.zero, (key, create) => commands.Add(key, create));
                commands["Create SOP/GetAssets"]();
                Assert.IsEmpty(graph.nodes.Last().prefabSet.entries);
                Assert.That(SopWireChoice.For(Add(SopOp.CopyToPoints), 1).Any(c => c.op == SopOp.GetAssets));
            }
            finally { DragAndDrop.objectReferences = previous; Object.DestroyImmediate(window); }
        }

        [Test] public void GetAssetsDefaultsToWeightedSelectionPerTargetAndSharesGeometry()
        {
            var points=Add(SopOp.ScatterSurface,Add(SopOp.Primitive));points.count=256;
            var pool=Add(SopOp.GetAssets);pool.prefabSet.entries.Add(new WeightedPrefab{prefab=box,weight=.2f});
            pool.prefabSet.entries.Add(new WeightedPrefab{prefab=sphere,weight=.8f});
            var copy=Add(SopOp.CopyToPoints,points,pool);var output=Add(SopOp.SceneOutput,copy);
            string[] Run(){var cook=new SopCook(graph);var pieces=cook.Run(output.id).pieces;var prototypes=cook.results[pool.id].pieces;
                Assert.AreEqual(2,prototypes.Count);Assert.AreEqual(points.count,pieces.Count);
                Assert.True(pieces.All(p=>prototypes.Any(proto=>proto.name==p.name && p.parts==proto.parts)));
                return pieces.Select(p=>p.name).ToArray();}
            var first=Run();var counts=first.GroupBy(x=>x).ToDictionary(g=>g.Key,g=>g.Count());Assert.AreEqual(2,counts.Count);
            Assert.That(counts.Single(x=>x.Key.EndsWith("/Box")).Value,Is.InRange(30,75));CollectionAssert.AreEqual(first,Run());
            pool.seed=872;Assert.False(first.SequenceEqual(Run()));copy.overridePoolChoice=true;copy.choice=PieceMode.First;Assert.AreEqual(1,Run().Distinct().Count());
            copy.overridePoolChoice=false;pool.seed=0;var assigned=Add(SopOp.AssignPiece,points,pool);copy.inputs[0]=assigned.id;copy.seed=7;CollectionAssert.AreEqual(first,Run());
        }
        [Test] public void WeightedChoiceIsReproducibleAndHonorsRelativeWeights()
        {
            var node = Add(SopOp.GetAssets);
            node.prefabSet.entries.Add(new WeightedPrefab { prefab = box, weight = 3 });
            node.prefabSet.entries.Add(new WeightedPrefab { prefab = sphere, weight = 1 });
            node.prefabSet.pickOncePerCook=true;
            // Use the reference seeded sampler (no statistical tolerance/flaky assertion).
            var seen = new HashSet<GameObject>();
            for (int seed = 0; seed < 16; seed++)
            {
                node.seed = seed;
                var expected = new System.Random(seed).NextDouble() < .75 ? box : sphere;
                seen.Add(expected);
                for (int i = 0; i < 2; i++) Assert.AreEqual("Selected prefab: " + expected.name, new SopCook(graph).Run(node.id).notice);
            }
            Assert.AreEqual(2, seen.Count);
            node.prefabSet.entries[0].weight = 0;
            node.prefabSet.entries[1].weight = float.NaN;
            node.prefabSet.entries.Add(new WeightedPrefab { prefab = box, weight = float.PositiveInfinity });
            node.prefabSet.entries.Add(new WeightedPrefab { weight = 100 });
            Assert.That(Assert.Throws<InvalidOperationException>(() => new SopCook(graph).Run(node.id)).Message, Does.Contain("positive finite weight"));
        }

        [Test] public void SavedGraphRetainsInspectorWeightsAndPrefabReferences()
        {
            var node = Add(SopOp.GetAssets);
            node.prefabSet.entries.Add(new WeightedPrefab { prefab = sphere });
            string path = folder + "/Source.asset", copy = folder + "/Reload.asset";
            AssetDatabase.CreateAsset(graph, path);
            using (var so = new SerializedObject(graph))
            {
                var first = so.FindProperty("nodes").GetArrayElementAtIndex(0);
                var entries = first.FindPropertyRelative("prefabSet").FindPropertyRelative("entries");
                entries.GetArrayElementAtIndex(0).FindPropertyRelative("weight").floatValue = 2.5f;
                first.FindPropertyRelative("seed").intValue = 123;
                Assert.IsTrue(so.ApplyModifiedProperties());
            }
            AssetDatabase.SaveAssets();
            Assert.IsTrue(AssetDatabase.CopyAsset(path, copy));
            var reopened = AssetDatabase.LoadAssetAtPath<SceneSopGraph>(copy);
            var restored = reopened.nodes.Single();
            Assert.AreEqual(123, restored.seed);
            Assert.AreEqual(sphere, restored.prefabSet.entries.Single().prefab);
            Assert.AreEqual(2.5f, restored.prefabSet.entries.Single().weight);
            Assert.AreEqual(1, new SopCook(reopened).Run(restored.id).pieces.Count);
        }

        [Test] public void ImportedNonReadablePrefabGeneratesWithoutChangingImporter()
        {
            string path=folder+"/PDG-triangle.obj";
            System.IO.File.WriteAllText(path,"o Tree\nv 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(ModelImporter)AssetImporter.GetAtPath(path);importer.isReadable=false;importer.SaveAndReimport();
            var model=AssetDatabase.LoadAssetAtPath<GameObject>(path);var mesh=model.GetComponentInChildren<MeshFilter>().sharedMesh;Assert.False(mesh.isReadable);
            var holder=new GameObject("Tree");var root=new GameObject("Host");try{
                holder.AddComponent<MeshFilter>().sharedMesh=mesh;var prefab=PrefabUtility.SaveAsPrefabAsset(holder,folder+"/Tree.prefab");
                var node=Add(SopOp.GetAssets);node.includeChildren=false;node.prefabSet.entries.Add(new WeightedPrefab{prefab=prefab});
                var points=Add(SopOp.ScatterSurface,Add(SopOp.Primitive));points.count=3;Add(SopOp.SceneOutput,Add(SopOp.CopyToPoints,points,node));
                var host=root.AddComponent<SceneSopHost>();host.graph=graph;host.Generate();Assert.AreEqual(9,host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh.triangles.Length);
                Assert.False(mesh.isReadable);Assert.False(((ModelImporter)AssetImporter.GetAtPath(path)).isReadable);host.Clear();
            }finally{Object.DestroyImmediate(root);Object.DestroyImmediate(holder);}
        }
        [Test] public void ReadSnapshotPreservesChannelsSubmeshBaseVertexAndMirroredWinding()
        {
            var mesh=new Mesh();var mat=new Material(Shader.Find("Hidden/InternalErrorShader"));
            try{
                mesh.vertices=new[]{Vector3.one,Vector3.zero,Vector3.right,Vector3.up};
                mesh.normals=Enumerable.Repeat(Vector3.forward,4).ToArray();mesh.colors32=Enumerable.Repeat(new Color32(128,64,32,255),4).ToArray();mesh.uv=Enumerable.Repeat(Vector2.one,4).ToArray();
                mesh.subMeshCount=2;mesh.SetTriangles(new[]{0,1,2},0);mesh.SetTriangles(new[]{0,1,2},1,false,1);
                var mx=Matrix4x4.Scale(new Vector3(-2,1,1));var parts=Shapes.Read(mesh,new[]{mat},mx);
                Assert.AreEqual(2,parts.Length);Assert.AreSame(mat,parts[0].mat);Assert.IsNull(parts[1].mat);
                CollectionAssert.AreEqual(new[]{3,2,1},parts[1].tri);Assert.AreEqual(Vector3.left*2,parts[1].v[2].p);
                Assert.AreEqual(Vector3.forward,parts[0].v[2].n);Assert.AreEqual(Vector2.one,parts[0].v[2].uv);Assert.AreEqual(128f/255,parts[0].v[2].cd.r,1e-4f);
            }finally{Object.DestroyImmediate(mesh);Object.DestroyImmediate(mat);}
        }
        [Test] public void HostUsesOnePrototypeForAllCopiesThenUpdatesAndClears()
        {
            var go = new GameObject("GetAssets QA host");
            try
            {
                var host = go.AddComponent<SceneSopHost>(); host.graph = graph;
                var points = Add(SopOp.ScatterSurface, Add(SopOp.Primitive)); points.count = 7;
                var node = Add(SopOp.GetAssets);
                node.prefabSet.entries.Add(new WeightedPrefab { prefab = box });
                node.prefabSet.entries.Add(new WeightedPrefab { prefab = sphere, weight = 0 });
                Add(SopOp.SceneOutput, Add(SopOp.CopyToPoints, points, node));
                foreach (var prefab in new[] { box, sphere })
                {
                    node.prefabSet.entries[0].weight = prefab == box ? 1 : 0;
                    node.prefabSet.entries[1].weight = prefab == box ? 0 : 1;
                    host.Generate();
                    var geometry = host.last.results[node.id].pieces.Single().parts;
                    Assert.AreEqual(prefab.GetComponent<MeshFilter>().sharedMesh.triangles.Length, geometry.Sum(p => p.tri.Length));
                    var copies = host.last.results[graph.output].pieces;
                    Assert.AreEqual(7, copies.Count);
                    Assert.IsTrue(copies.All(p => p.parts == geometry));
                    Assert.IsTrue(host.Generated);
                }
                host.Clear(); Assert.IsFalse(host.Generated);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
