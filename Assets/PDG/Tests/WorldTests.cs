using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

namespace PdgWorld.Tests
{
    public class WorldTests
    {
        WorldGraph g;
        string root;
        WorldNode Node(Op op) => g.nodes.First(n => n.op == op);
        [SetUp]
        public void Setup()
        {
            g = ScriptableObject.CreateInstance<WorldGraph>();
            g.MakeExample();
            g.tiles = 2;
            root = Path.Combine(Path.GetTempPath(), "pdg-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void End()
        {
            UnityEngine.Object.DestroyImmediate(g);
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }

        [Test]
        public void DemoAssetsResolveAfterImport()
        {
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<WorldGraph>("Assets/PDG/Samples/ForestDemo.asset");
            Assert.IsNotNull(asset);
            Assert.DoesNotThrow(() => new WorldPlan(asset));
            var script = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.MonoScript>("Assets/PDG/Runtime/WorldHost.cs");
            Assert.AreEqual(typeof(WorldHost), script.GetClass());
        }

        [Test]
        public void SharedEdgesAndIndependentCornerWrites()
        {
            Node(Op.VertexWrangle).expression = "@uv.x = @corner";
            var plan = new WorldPlan(g);
            var a = plan.Generate(0, 0, Layer.Terrain);
            var b = plan.Generate(1, 0, Layer.Terrain);
            int n = a.n, s = n + 3;
            for (int j = 0; j < n + 3; j++)
                Assert.AreEqual(a.height[j * s + n + 1], b.height[j * s + 1]);
            Assert.AreEqual(WorldPlan.CornerPoint(2, n), WorldPlan.CornerPoint(3, n));
            Assert.AreNotEqual(a.uv[2].x, a.uv[3].x);
        }

        [Test]
        public void ScopedCacheKeys()
        {
            g.roadA = new Vector2(2, 2);
            g.roadB = new Vector2(10, 5);
            var p = new WorldPlan(g);
            g.roadA += Vector2.one;
            g.nodes[0].position += Vector2.one;
            g.foliage = Color.red;
            var q = new WorldPlan(g);
            Assert.AreEqual(p.Key(0, 0, Layer.Terrain), q.Key(0, 0, Layer.Terrain));
            Assert.AreEqual(p.Key(1, 1, Layer.Forest), q.Key(1, 1, Layer.Forest));
            Assert.AreNotEqual(p.Key(0, 0, Layer.Forest), q.Key(0, 0, Layer.Forest));
            Node(Op.VertexWrangle).expression = "@uv.x = @uv.x * 2";
            Assert.AreEqual(q.Key(0, 0, Layer.Forest), new WorldPlan(g).Key(0, 0, Layer.Forest));
        }

        [Test]
        public void WindowKeyReuseNeverChangesPersistedIdentity()
        {
            var old = new WorldPlan(g);
            void Check() {
                var next = new WorldPlan(g);
                for (int z=0; z<8; z++) for(int x=0;x<8;x++) foreach(Layer l in new[]{Layer.Terrain,Layer.Forest})
                    if(next.CanReuseKey(old,x,z,l)) Assert.AreEqual(old.Key(x,z,l), next.Key(x,z,l));
                old=next;
            }
            g.roadA += new Vector2(0.000001f,0); Check();
            g.roadB = new Vector2(200,1); Check();
            Node(Op.RoadMask).value = 10; Check();
            g.seed++;Check();g.tileSize*=2;Check();
        }

        [Test]
        public void DeterministicAndRoadCleared()
        {
            g.roadA = new Vector2(-4, 16);
            g.roadB = new Vector2(36, 16);
            var p = new WorldPlan(g);
            var a = p.Generate(0, 0, Layer.Forest);
            Assert.IsNotEmpty(a.trees);
            Assert.IsTrue(a.trees.All(t => Math.Abs(t.z - 16) >= 3));
            CollectionAssert.AreEqual(a.trees, p.Generate(0, 0, Layer.Forest).trees);
        }

        [Test]
        public void CompileRejectsBadGraphs()
        {
            Node(Op.ForestOutput).input = Node(Op.ForestOutput).id;
            Assert.Throws<ArgumentException>(() => new WorldPlan(g));
            g.MakeExample();
            Node(Op.Scatter).input = Node(Op.VertexWrangle).id;
            Assert.Throws<ArgumentException>(() => new WorldPlan(g));
            Assert.Throws<FormatException>(() => ScalarCode.Compile("@P.y = @uv.x", Op.PointWrangle));
            g.schema++;
            Assert.Throws<InvalidDataException>(() => new WorldPlan(g));
        }

        [Test]
        public void CustomKernelAndFormula()
        {
            var ext = ScriptableObject.CreateInstance<TerraceHeight>();
            try
            {
                var custom = WorldNode.Create(Op.CustomHeight, default);
                custom.extension = ext;
                custom.input = Node(Op.HeightField).id;
                g.nodes.Add(custom);
                Node(Op.PointWrangle).input = custom.id;
                Node(Op.PointWrangle).expression = "@P.y = max(@P.y * 0, 2 + 3 * 4)";
                var page = new WorldPlan(g).Generate(0, 0, Layer.Terrain);
                Assert.IsTrue(page.height.All(h => h == 14));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(ext);
            }
        }

        [Test]
        public void DiskReuseAndStandalonePack()
        {
            var p = new WorldPlan(g);
            string file = Path.Combine(root, "world");
            var first = PageStore.Cached(p, 0, 0, Layer.Forest, root, default, out bool hit);
            Assert.IsFalse(hit);
            PageStore.Cached(p, 0, 0, Layer.Forest, root, default, out hit);
            Assert.IsTrue(hit);
            PageStore.Bake(p, Color.green, file, root, default);
            using (var f = new PageStore.Pack(file))
            {
                Assert.AreEqual(PdgVersion.Tool, f.tool);
                Assert.AreEqual(Color.green, f.tint);
                CollectionAssert.AreEqual(first.trees, f.Read(0, 0, Layer.Forest).trees);
                CollectionAssert.AreEqual(p.Generate(1, 1, Layer.Terrain).height, f.Read(1, 1, Layer.Terrain).height);
            }

            var bytes = File.ReadAllBytes(file);
            bytes[bytes.Length - 1] ^= 42;
            File.WriteAllBytes(file, bytes);
            using (var f = new PageStore.Pack(file))
                Assert.Throws<InvalidDataException>(() => f.Read(1, 1, Layer.Forest));
        }

        [Test]
        public void CancelDoesNotReplacePublishedPack()
        {
            var p = new WorldPlan(g);
            var f = Path.Combine(root, "world");
            PageStore.Bake(p, Color.green, f, root, default);
            var before = File.ReadAllBytes(f);
            using (var c = new CancellationTokenSource())
            {
                Assert.Throws<OperationCanceledException>(() => PageStore.Bake(p, Color.red, f, root, c.Token, (done, total) => c.Cancel()));
            }

            CollectionAssert.AreEqual(before, File.ReadAllBytes(f));
        }

        [Test]
        public void MillionCandidateBenchmark()
        {
            g.tiles = 8;
            Node(Op.Scatter).value = 128;
            var p = new WorldPlan(g);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int count = 0;
            for (int z = 0; z < 8; z++)
                for (int x = 0; x < 8; x++)
                    count += p.Generate(x, z, Layer.Forest).trees.Length;
            Assert.Greater(count, 0);
            TestContext.WriteLine($"1,048,576 candidates; {count} accepted; {watch.ElapsedMilliseconds} ms; single-worker generation only, no IO or GPU.");
        }
    }
}
