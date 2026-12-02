using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace PdgWorld.Tests
{
    public sealed class PipelineTests
    {
        readonly List<UnityEngine.Object> allocated = new List<UnityEngine.Object>();
        WorldGraph world;
        GeometryGraph geo;
        string root;
        T Asset<T>()
            where T : ScriptableObject
        {
            var o = ScriptableObject.CreateInstance<T>();
            allocated.Add(o);
            return o;
        }

        [SetUp]
        public void Start()
        {
            root = Path.Combine(Path.GetTempPath(), "pdg-v3-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            world = Asset<WorldGraph>();
            world.MakeExample();
            world.tiles = 2;
            geo = Asset<GeometryGraph>();
            world.geometry = geo;
        }

        [TearDown]
        public void Stop()
        {
            foreach (var o in allocated)
                UnityEngine.Object.DestroyImmediate(o);
            allocated.Clear();
            Directory.Delete(root, true);
        }

        void Road()
        {
            geo.RoadExample();
            geo.nodes[2].knots = new[]
            {
                new Vector3(-4, 3, 16),
                new Vector3(32, 3, 16),
                new Vector3(68, 3, 16)
            };
        }

        static int Count(string root) => Directory.GetFiles(root, "*.page", SearchOption.AllDirectories).Length;
        [Test]
        public void ShippedMeshDemoHasSplitUVsAndRendersTwoVertexColors()
        {
            var graph = UnityEditor.AssetDatabase.LoadAssetAtPath<WorldGraph>("Assets/PDG/Samples/MeshLab.asset");
            Assert.NotNull(graph);
            var input = graph.geometry.nodes.First(n => n.op == GeoOp.ImportMesh).mesh;
            var m = new WorldPlan(graph).Generate(0, 0, Layer.Terrain).surface;
            CollectionAssert.AreEqual(input.uv, m.uv);
            Assert.Greater(m.P.Length, m.P.Distinct().Count());
            Assert.Greater(m.Cd.Distinct().Count(), 1);
            Assert.True(m.attributes.ContainsKey("weight"));
        }

        [Test]
        public void PrimeResolutionTransitionsContainBothSetsOfEdgeBreakpoints()
        {
            world.resolution = 23;
            world.geometry = null;
            var p = new WorldPlan(world).Generate(0, 0, Layer.Terrain, default, true);
            Assert.AreEqual(5, p.n);
            var r = Prepared.From(p);
            int start = (p.n + 1) * (p.n + 1), perSide = (r.vertices.Length - start) / 4;
            float[] x = Enumerable.Range(0, perSide / 2).Select(j => r.vertices[start + j * 2].x).ToArray();
            foreach (int divisions in new[]
            {
                5,
                23
            }

            )
                for (int j = 0; j <= divisions; j++)
                    Assert.True(x.Any(v => Math.Abs(v - (float)j / divisions * p.size) < .0001));
            Assert.True(r.indices.All(i => i >= 0 && i < r.vertices.Length));
        }

        [Test]
        public void BinarySdkOperatorBakesAndScopesUpdates()
        {
            Road();
            var shoulder = Asset<SplineShoulderOperator>();
            shoulder.footprint = new GeometryInfluence
            {
                bounded = true,
                worldXZ = new Rect(2, 5, 20, 17),
                passthroughInput = 0
            };
            geo.nodes[4] = new GeoNode
            {
                op = GeoOp.Custom,
                inputs = new[]
                {
                    0,
                    2
                },
                extension = shoulder
            };
            var a = new WorldPlan(world);
            shoulder.strength = 0;
            var b = new WorldPlan(world);
            Assert.AreNotEqual(a.Key(0, 0, Layer.Terrain), b.Key(0, 0, Layer.Terrain));
            Assert.AreEqual(a.Key(1, 1, Layer.Terrain), b.Key(1, 1, Layer.Terrain));
            Assert.True(b.CanReuseKey(a, 1, 1, Layer.Forest));
            Assert.False(b.CanReuseKey(a, 0, 0, Layer.Terrain));
            var field = a.Generate(0, 0, Layer.Terrain);
            Assert.That(field.height[(1 + a.n / 2) * (a.n + 3) + 5], Is.EqualTo(3).Within(.001));
            var path = Path.Combine(root, "sdk.pdgw");
            PageStore.Bake(a, Color.green, path, root, default);
            using (var baked = new PageStore.Pack(path))
                CollectionAssert.AreEqual(field.height, baked.Read(0, 0, Layer.Terrain).height);
        }

        [Test]
        public void SubgraphTakesCallerMeshAndPreservesDependencyKeys()
        {
            var child = Asset<GeometryGraph>();
            child.nodes.Add(new GeoNode { op = GeoOp.Argument, argumentIndex = 0, argumentType = Port.Mesh });
            child.nodes.Add(new GeoNode { op = GeoOp.Wrangle, inputs = new[] { 0 }, code = "@P.y=@P.y+3;" });
            geo.nodes.Add(new GeoNode { op = GeoOp.ImportMesh, mesh = InputMesh() });
            geo.nodes.Add(new GeoNode { op = GeoOp.Subgraph, subgraph = child, subOutput = 1, inputs = new[] { 0 } });
            geo.meshOutput = 1;
            var first = new WorldPlan(world);
            Assert.AreEqual(3, first.Generate(0, 0, Layer.Terrain).surface.P[0].y);
            geo.nodes[0].position += Vector2.one;
            Assert.AreEqual(first.Key(0, 0, Layer.Terrain), new WorldPlan(world).Key(0, 0, Layer.Terrain));
            child.nodes[1].code = "@P.y=7;";
            var next = new WorldPlan(world);
            Assert.AreNotEqual(first.Key(0, 0, Layer.Terrain), next.Key(0, 0, Layer.Terrain));
            Assert.AreEqual(first.Key(0, 0, Layer.Forest), next.Key(0, 0, Layer.Forest));
        }

        [Test]
        public void CustomMultiInputTerrainCanConsumeLegacyPoints()
        {
            var op = Asset<PointCountHeightFixture>();
            geo.nodes.Add(new GeoNode { op = GeoOp.Height });
            geo.nodes.Add(new GeoNode { op = GeoOp.Points });
            geo.nodes.Add(new GeoNode { op = GeoOp.Custom, inputs = new[] { 0, 1 }, extension = op });
            geo.heightOutput = 2;
            var old = new WorldPlan(world);
            Assert.Greater(old.Generate(0, 0, Layer.Terrain).height[0], 0);
            world.nodes.First(n => n.op == Op.DensityWrangle).expression = "@density=0";
            var next = new WorldPlan(world);
            Assert.AreEqual(0, next.Generate(0, 0, Layer.Terrain).height[0]);
            Assert.AreNotEqual(old.Key(0, 0, Layer.Terrain), next.Key(0, 0, Layer.Terrain));
            Assert.False(next.CanReuseKey(old, 0, 0, Layer.Terrain));
        }

        [Test]
        public void OneSplineDrivesTerrainRibbonAndThreeScatterKinds()
        {
            Road();
            var p = new WorldPlan(world);
            var a = p.Generate(0, 0, Layer.Terrain);
            var b = p.Generate(1, 0, Layer.Terrain);
            var f = p.Generate(0, 0, Layer.Forest);
            Assert.That(a.height[(a.n / 2 + 1) * (a.n + 3) + 3], Is.EqualTo(3).Within(1e-4));
            Assert.IsNotEmpty(a.surface.triangles);
            Assert.IsTrue(a.surface.P.All(v => v.x >= 0 && v.x <= a.size && v.z >= 0 && v.z <= a.size), "Clipped ribbon bounds");
            Assert.IsTrue(a.surface.P.Where(v => v.x == a.size).All(v => b.surface.P.Any(q => q.x == 0 && Math.Abs(v.z - q.z) < .001 && Math.Abs(v.y - q.y) < .001)), "Ribbon continuity");
            Assert.IsTrue(f.trees.All(t => Math.Abs(t.z - 16) >= 4), "Scatter inside exclusion");
            Assert.AreEqual(3, f.species.Distinct().Count());
            var prev = p.Key(0, 0, Layer.Forest);
            geo.nodes[6].width += 1;
            var next = new WorldPlan(world);
            Assert.AreEqual(prev, next.Key(0, 0, Layer.Forest));
            Assert.AreNotEqual(p.Key(0, 0, Layer.Terrain), next.Key(0, 0, Layer.Terrain));
        }

        Mesh InputMesh()
        {
            var m = new Mesh
            {
                name = "UV seam fixture"
            };
            allocated.Add(m);
            m.vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
                Vector3.forward,
                Vector3.zero,
                Vector3.forward,
                Vector3.left
            };
            m.normals = Enumerable.Repeat(Vector3.up, 6).ToArray();
            m.uv = new[]
            {
                Vector2.zero,
                Vector2.right,
                Vector2.up,
                Vector2.one,
                Vector2.up,
                Vector2.left
            };
            m.triangles = new[]
            {
                0,
                2,
                1,
                3,
                5,
                4
            };
            return m;
        }

        [Test]
        public void ImportedSplitVerticesAttributesSubgraphAndTopologyRoundTrip()
        {
            var sub = Asset<GeometryGraph>();
            var m = InputMesh();
            sub.nodes.Add(new GeoNode { op = GeoOp.ImportMesh, mesh = m });
            sub.nodes.Add(new GeoNode { op = GeoOp.Wrangle, inputs = new[] { 0 }, code = "@lift=0.5; @P=@P+@N*@lift; @Cd=select(@P.y>=0.5,vec(1,0,0),vec(0,1,0)); @keep=@P.x>=0;" });
            geo.nodes.Add(new GeoNode { op = GeoOp.Subgraph, subgraph = sub, subOutput = 1 });
            geo.nodes.Add(new GeoNode { op = GeoOp.DeleteFaces, inputs = new[] { 0 } });
            geo.meshOutput = 1;
            var plan = new WorldPlan(world);
            string file = Path.Combine(root, "mesh.pdgw");
            PageStore.Bake(plan, Color.white, file, root, default);
            using (var pack = new PageStore.Pack(file))
            {
                var a = pack.Read(0, 0, Layer.Terrain).surface;
                Assert.AreEqual(6, a.P.Length);
                CollectionAssert.AreEqual(new[] { 0, 2, 1 }, a.triangles);
                CollectionAssert.AreEqual(m.uv, a.uv);
                Assert.AreEqual(a.P[0], a.P[3]);
                Assert.AreNotEqual(a.uv[0], a.uv[3]);
                Assert.IsTrue(a.P.All(p => p.y == .5f));
                Assert.IsTrue(a.Cd.All(c => c == Vector3.right));
                Assert.AreEqual(6, a.attributes["lift"].Length);
                Assert.IsNull(pack.Read(0, 0, Layer.Terrain, true).surface);
                Assert.IsEmpty(pack.Read(1, 0, Layer.Terrain).surface.triangles);
            }

            Assert.AreEqual(Vector3.zero, m.vertices[0]);
        }

        [Test]
        public void CustomRegistrationSnapshotsParametersAndInvalidatesOnlyItsBranch()
        {
            var op = Asset<NormalOffsetOperator>();
            geo.nodes.Add(new GeoNode { op = GeoOp.ImportMesh, mesh = InputMesh() });
            geo.nodes.Add(new GeoNode { op = GeoOp.Custom, extension = op, inputs = new[] { 0 } });
            geo.meshOutput = 1;
            op.metres = .25f;
            var first = new WorldPlan(world);
            op.metres = 1;
            var second = new WorldPlan(world);
            Assert.AreEqual(.25f, first.Generate(0, 0, Layer.Terrain).surface.P[0].y);
            Assert.AreEqual(1, second.Generate(0, 0, Layer.Terrain).surface.P[0].y);
            Assert.AreNotEqual(first.Key(0, 0, Layer.Terrain), second.Key(0, 0, Layer.Terrain));
            Assert.AreEqual(first.Key(0, 0, Layer.Forest), second.Key(0, 0, Layer.Forest));
        }

        [Test]
        public void WrongPortsCyclesAndInvalidProgramsFailBeforeBake()
        {
            Road();
            geo.nodes[4].inputs[1] = 1;
            Assert.Throws<ArgumentException>(() => new WorldPlan(world));
            Road();
            geo.nodes[4].inputs[0] = 4;
            Assert.Throws<ArgumentException>(() => new WorldPlan(world));
            geo.nodes.Clear();
            geo.heightOutput = geo.pointsOutput = -1;
            geo.meshOutput = 0;
            geo.nodes.Add(new GeoNode { op = GeoOp.Subgraph, subgraph = geo, subOutput = 0 });
            Assert.Throws<ArgumentException>(() => new WorldPlan(world));
            Assert.Throws<FormatException>(() => new VertexProgram("@P=vec(1,2);"));
        }

        [Test]
        public void CoarseIndependentStorageAndFineEdgeSamples()
        {
            Road();
            var plan = new WorldPlan(world);
            var fine = PageStore.Cached(plan, 0, 0, Layer.Terrain, root, default, out var hit);
            var coarse = PageStore.Cached(plan, 0, 0, Layer.Terrain, root, default, out hit, true);
            Assert.False(hit);
            Assert.AreNotEqual(fine.key, coarse.key);
            PageStore.Cached(plan, 0, 0, Layer.Terrain, root, default, out hit, true);
            Assert.True(hit);
            Assert.AreEqual(2, Count(root));
            Assert.IsNull(coarse.surface);
            int m = fine.n + 1;
            Assert.AreEqual(m * 4, coarse.rim.Length);
            for (int i = 0; i < m; i++)
                Assert.AreEqual(fine.height[fine.n + 4 + i], coarse.rim[i]);
            Assert.Less(coarse.height.Length, fine.height.Length);
            string file = Path.Combine(root, "lod.pdgw");
            PageStore.Bake(plan, Color.white, file, root, default);
            using (var pack = new PageStore.Pack(file))
            {
                Assert.True(pack.HasLod);
                CollectionAssert.AreEqual(coarse.rim, pack.Read(0, 0, Layer.Terrain, true).rim);
                CollectionAssert.AreEqual(fine.height, pack.Read(0, 0, Layer.Terrain).height);
            }

            var scan = PackReadProbe.Run(file);
            Assert.AreEqual(12, scan.pages);
            Assert.Greater(scan.bytes, 0);
        }

        [Test]
        public void OverlayReopensWithoutRewritingBasePack()
        {
            Road();
            var plan = new WorldPlan(world);
            string file = Path.Combine(root, "world.pdgw"), save = Path.Combine(root, "slot", "changes.json");
            PageStore.Bake(plan, Color.white, file, root, default);
            var baseBytes = File.ReadAllBytes(file);
            using (var pack = new PageStore.Pack(file))
            {
                var f = pack.Read(0, 0, Layer.Forest);
                var original = f.trees[0];
                var added = new Vector4(1.125f, 1, 2.25f, 1.25f);
                var o = new WorldOverrides(save);
                o.Set(0, 0, original, 0, true);
                o.Set(0, 0, added, 2, false);
                o.Save();
                var reopened = new WorldOverrides(save);
                WorldOverrides.Apply(f, reopened.Snapshot(0, 0));
                Assert.False(f.trees.Any(t => t == original));
                Assert.AreEqual(added, f.trees.Last());
                Assert.AreEqual(2, f.species.Last());
                Assert.IsNull(reopened.Snapshot(1, 0));
                Assert.AreEqual(original, pack.Read(0, 0, Layer.Forest).trees[0]);
            }

            CollectionAssert.AreEqual(baseBytes, File.ReadAllBytes(file));
        }

        [Test]
        public void QuotaOnlyEvictsOwnedShardPagesOldestFirst()
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "aa")).FullName;
            string F(char d) => Path.Combine(dir, "aa" + new string (d, 62) + ".page");
            var old = F('0');
            var keep = F('1');
            var unknown = Path.Combine(dir, "notes.page");
            foreach (var f in new[]
            {
                old,
                keep,
                unknown
            }

            )
                File.WriteAllBytes(f, new byte[50]);
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
            Assert.AreEqual(50, PageCacheBudget.Trim(root, 50));
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(keep));
            Assert.True(File.Exists(unknown));
        }

        [Test]
        public void V1GraphAndLegacyPackRemainReadable()
        {
            world.schema = 1;
            Assert.DoesNotThrow(() => new WorldPlan(world));
            var path = Path.Combine(root, "legacy.pdgw");
            using (var f = File.Create(path))
            using (var w = new BinaryWriter(f))
            {
                w.Write(0x50444757);
                w.Write(1);
                w.Write("0.2.0");
                w.Write(1);
                w.Write(32);
                for (int i = 0; i < 4; i++)
                    w.Write(1f);
                long at = f.Position;
                f.Position += 32;
                for (int layer = 0; layer < 2; layer++)
                {
                    using (var mem = new MemoryStream())
                    using (var p = new BinaryWriter(mem))
                    {
                        p.Write(0x50444750);
                        p.Write(1);
                        p.Write(new string ('0', 64));
                        p.Write((byte)layer);
                        p.Write(0);
                        p.Write(0);
                        p.Write(32);
                        p.Write(2);
                        if (layer == 0)
                            for (int i = 0; i < 25; i++)
                                p.Write(2f);
                        p.Write(0);
                        var b = mem.ToArray();
                        long pos = f.Position;
                        w.Write(b);
                        long end = f.Position;
                        f.Position = at + 16 * layer;
                        w.Write(pos);
                        w.Write(b.Length);
                        uint sum = 2166136261;
                        foreach (var v in b)
                            sum = unchecked((sum ^ v) * 16777619);
                        w.Write(sum);
                        f.Position = end;
                    }
                }
            }

            using (var pack = new PageStore.Pack(path))
            {
                Assert.False(pack.HasLod);
                Assert.AreEqual(2, pack.Read(0, 0, Layer.Terrain, true).height[0]);
                Assert.IsEmpty(pack.Read(0, 0, Layer.Forest).trees);
            }
        }
    }
}
