using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using PdgWorld.Sop;
using PdgWorld.Editor;
using Object = UnityEngine.Object;

namespace PdgWorld.Tests
{
    public sealed class SceneSopTests
    {
        SceneSopGraph g;
        [SetUp]
        public void Start() => g = ScriptableObject.CreateInstance<SceneSopGraph>();
        [TearDown]
        public void End() => Object.DestroyImmediate(g);
        SopNode N(SopOp op, params SopNode[] src) => g.Add(op, op.ToString(), Vector2.zero, src);
        Value Run(SopNode n) => new SopCook(g).Run(n.id);
        [Test]public void PrototypeOptionalGeneratesSceneMarkersWithoutObjectsOrDetachedCook()
        {
            var plane=N(SopOp.Primitive);var pts=N(SopOp.ScatterSurface,plane);var copy=N(SopOp.CopyToPoints,pts);N(SopOp.SceneOutput,copy);
            var island=N(SopOp.GetGeo);var broken=N(SopOp.Transform,island);broken.inputs[0]=broken.id;
            var host=new GameObject("marker-test").AddComponent<SceneSopHost>();var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try{host.graph=g;host.Generate();CollectionAssert.AreEqual(host.last.results[pts.id].points.Select(p=>p.v.p),host.markerPositions);
                Assert.Zero(host.Generated.transform.childCount);Assert.False(host.last.results.ContainsKey(island.id));Assert.False(host.last.results.ContainsKey(broken.id));
                w.Bind(g,host);var cards=new List<CanvasNode>();w.Describe(cards);Assert.IsNull(cards[2].error);
                copy.inputs[1]=plane.id;host.Generate();Assert.IsNull(host.markerPositions);Assert.IsNotEmpty(host.Generated.GetComponentsInChildren<MeshFilter>());
                copy.inputs[1]=null;host.Generate();host.Clear();Assert.False(SceneSopHost.MarkerHosts.Contains(host));
            }finally{Object.DestroyImmediate(w);Object.DestroyImmediate(host.gameObject);}
        }
        [Test]public void IgnoreMenuBypassesFirstCompatibleInputAndSkipsBrokenSideBranch()
        {
            var pts=N(SopOp.ScatterSurface,N(SopOp.Primitive));var broken=N(SopOp.GetGeo);var filter=N(SopOp.FilterByDistance,pts,broken);
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();try{w.Bind(g);int index=g.nodes.IndexOf(filter);
                var cmds=new Dictionary<string,Action>();w.NodeContext(index,cmds.Add);cmds.Single().Value();
                var cook=new SopCook(g);Assert.AreSame(cook.Run(pts.id),cook.Run(filter.id));Assert.False(cook.results.ContainsKey(broken.id));
                var cards=new List<CanvasNode>();w.Describe(cards);Assert.True(cards[index].ignored);Assert.IsNull(cards[index].error);
                cmds.Clear();w.NodeContext(index,cmds.Add);cmds.Single().Value();Assert.Throws<InvalidOperationException>(()=>Run(filter));
                broken.ignored=true;Assert.IsEmpty(Run(broken).pieces);
            }finally{Object.DestroyImmediate(w);}
        }
        [Test]
        public void TransformedCopiesAreOneSampleDomainAndDensityUsesArea()
        {
            var grid = N(SopOp.Primitive);
            grid.scale = new Vector3(10, 1, 10);
            var sites = N(SopOp.ScatterSurface, grid);
            sites.count = 2;
            var tile = N(SopOp.Primitive);
            tile.translate = Vector3.up * 3;
            var copies = N(SopOp.CopyToPoints, sites, tile);
            var scatter = N(SopOp.ScatterSurface, copies);
            scatter.count = 1000;
            var a = Run(scatter);
            Assert.AreEqual(1000, a.points.Count);
            Assert.IsTrue(a.points.All(p => Mathf.Abs(p.v.p.y - 3) < .0001f));
            tile.translate += Vector3.up * 2;
            var b = Run(scatter);
            Assert.AreEqual(a.points[111].v.p + Vector3.up * 2, b.points[111].v.p);
            scatter.densityMode = true;
            scatter.density = 8;
            Assert.AreEqual(16, Run(scatter).points.Count);
        }

        [Test]
        public void SourceReadsHierarchyAndCopyRebasesItsPivot()
        {
            var h = new GameObject("host");
            var source = new GameObject("original");
            var mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var host = h.AddComponent<SceneSopHost>();
                host.generateOnEnable = false;
                h.transform.position = Vector3.right * 10;
                source.transform.position = Vector3.right * 16;
                mesh.transform.SetParent(source.transform, false);
                mesh.transform.localPosition = Vector3.right * 2;
                var geo = N(SopOp.GetGeo);
                host.Bind(geo.id, source);
                var center = N(SopOp.ExtractCentroid, geo);
                Assert.That(new SopCook(g, host).Run(center.id).points[0].v.p.x, Is.EqualTo(8).Within(.001f));
                var grid = N(SopOp.Primitive);
                var origin = N(SopOp.ExtractCentroid, grid);
                var copy = N(SopOp.CopyToPoints, origin, geo);
                var ci = N(SopOp.ExtractCentroid, copy);
                Assert.That(new SopCook(g, host).Run(ci.id).points[0].v.p.x, Is.EqualTo(2).Within(.001f));
                geo.includeChildren = false;
                Assert.Throws<InvalidOperationException>(() => new SopCook(g, host).Run(geo.id));
                Assert.IsTrue(mesh);
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(h);
            }
        }

        [Test]
        public void PoolChoiceAndInheritedPieceSurviveFiltering()
        {
            var grid = N(SopOp.Primitive);
            var sites = N(SopOp.ScatterSurface, grid);
            sites.count = 6;
            var protos = Enumerable.Range(0, 4).Select(_ => N(SopOp.Primitive)).ToArray();
            var pool = N(SopOp.Merge, protos);
            pool.merge = MergeMode.Prototypes;
            var assign = N(SopOp.AssignPiece, sites, pool);
            assign.choice = PieceMode.Cycle;
            assign.weights = new float[]
            {
                0,
                0,
                0,
                1
            };
            var points = Run(assign).points;
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 0, 1 }.Select(i => protos[i].id), points.Select(x => x.piece));
            var c = N(SopOp.Primitive);
            c.translate = points[0].v.p;
            var center = N(SopOp.ExtractCentroid, c);
            var filter = N(SopOp.FilterByDistance, assign, center);
            filter.radius = .001f;
            var cp = N(SopOp.CopyToPoints, filter, pool);
            cp.choice = PieceMode.Weighted;
            cp.weights = new float[]
            {
                0,
                0,
                0,
                1
            };
            var val = Run(cp);
            CollectionAssert.AreEqual(points.Skip(1).Select(p => p.piece), val.pieces.Select(p => p.name));
            cp.inputs[0] = sites.id;
            Assert.IsTrue(Run(cp).pieces.All(p => p.name == protos[3].id));
            cp.randomYaw = cp.randomScale = true;
            cp.yawRange = Vector2.one * 90;
            cp.scaleRange = Vector2.one * 2;
            Assert.That(Vector3.Distance(Run(cp).pieces[0].frame.MultiplyVector(Vector3.forward), Vector3.right * 2), Is.LessThan(.0001f));
        }

        [Test]
        public void ClipActuallySplitsFacesAndCullDeletesVerticesNotWholeObjects()
        {
            var cube = N(SopOp.Primitive);
            cube.shape = Shape.Box;
            var clip = N(SopOp.ClipPlane, cube);
            var part = Run(clip).Parts().Single();
            Assert.IsTrue(part.v.All(x => x.p.z >= 0));
            Assert.IsTrue(part.v.Any(x => Mathf.Abs(x.p.z) < .00001f));
            Assert.IsTrue(part.v.Any(x => x.p.z > .49f));
            for (int j = 0; j < part.tri.Length; j += 3)
                Assert.IsFalse(Enumerable.Range(0, 3).All(i => part.v[part.tri[j + i]].p.z == 0), "Cap unexpectedly present");
            var probe = N(SopOp.Primitive);
            probe.translate = Vector3.one * .5f;
            var refs = N(SopOp.ExtractCentroid, probe);
            var del = N(SopOp.DeleteNearVertices, cube, refs);
            del.radius = .1f;
            var d = Run(del).Parts().Single();
            Assert.Less(d.tri.Length, 36);
            Assert.Greater(d.tri.Length, 0);
            Assert.IsTrue(d.v.All(v => (v.p - probe.translate).magnitude > .1f));
        }

        [Test]
        public void ClusterPreservesFacesAndCurveOperatorsHandleSmallSets()
        {
            var grid = N(SopOp.Primitive);
            var cluster = N(SopOp.ClusterPoints, grid);
            cluster.count = 30;
            cluster.iterations = 50;
            var p = Run(cluster).Parts().Single();
            Assert.AreEqual(100, p.v.Length);
            Assert.AreEqual(162, p.tri.Length / 3);
            Assert.Greater(p.v.Select(v => v.cluster).Distinct().Count(), 1);
            var scatter = N(SopOp.ScatterSurface, cluster);
            scatter.useCluster = true;
            scatter.count = 416;
            Assert.AreEqual(416, Run(scatter).points.Count);
            var attr = N(SopOp.FilterByAttribute, scatter);
            attr.threshold = -1;
            Assert.IsEmpty(Run(attr).points);
            var nearest = N(SopOp.ConnectNearest, scatter);
            nearest.radius = 10;
            foreach (int n in new[]
            {
                0,
                1
            }

            )
            {
                scatter.count = n;
                Assert.IsEmpty(Run(nearest).curves);
            }

            scatter.count = 3;
            var rs = N(SopOp.ResampleCurve, nearest);
            rs.length = .083f;
            var lines = Run(rs);
            Assert.AreEqual(3, lines.curves.Count);
            Assert.IsTrue(lines.curves.All(line => line.Skip(1).Select((v, i) => Vector3.Distance(v, line[i])).All(d => d <= .0831f)));
            var ribbon = N(SopOp.SweepRibbon, rs);
            ribbon.length = .0332f;
            var verts = Run(ribbon).Parts().First().v;
            Assert.That(Vector3.Distance(verts[0].p, verts[1].p), Is.EqualTo(.0332f).Within(.00001f));
        }

        [Test]
        public void AttributeFilterReadsEveryChannelAndAppliesVectorRules()
        {
            var site = new Site(new Sample(new Vector3(-2,3,4), new Color(.1f,.2f,.3f,.4f)), 7)
            { rotation = new Vector3(10,-20,30), scaleXYZ = new Vector3(.5f,2,3) };
            var node = N(SopOp.FilterByAttribute);
            Assert.AreEqual(PointFilterAttribute.VertexColorR, node.filterAttribute);
            Assert.AreEqual(PointComparison.LessOrEqual, node.comparison);
            void Scalar(PointFilterAttribute attr, float expected)
            {
                node.filterAttribute = attr; node.threshold = expected;
                foreach (PointComparison op in Enum.GetValues(typeof(PointComparison)))
                {
                    node.comparison = op;
                    Assert.AreEqual(op == PointComparison.Equal || op == PointComparison.LessOrEqual || op == PointComparison.GreaterOrEqual,
                        PointFilter.Matches(node,site), $"{attr} {op} at boundary");
                }
                node.threshold = expected + 1; node.comparison = PointComparison.Less;
                Assert.True(PointFilter.Matches(node,site)); node.comparison = PointComparison.Greater;
                Assert.False(PointFilter.Matches(node,site)); node.threshold = expected - 1;
                Assert.True(PointFilter.Matches(node,site));
            }
            Scalar(PointFilterAttribute.PositionX,-2); Scalar(PointFilterAttribute.PositionY,3); Scalar(PointFilterAttribute.PositionZ,4);
            Scalar(PointFilterAttribute.VertexColorR,.1f); Scalar(PointFilterAttribute.VertexColorG,.2f);
            Scalar(PointFilterAttribute.VertexColorB,.3f); Scalar(PointFilterAttribute.VertexColorA,.4f);
            Scalar(PointFilterAttribute.RotationX,10); Scalar(PointFilterAttribute.RotationY,-20); Scalar(PointFilterAttribute.RotationZ,30);
            Scalar(PointFilterAttribute.ScaleX,.5f); Scalar(PointFilterAttribute.ScaleY,2); Scalar(PointFilterAttribute.ScaleZ,3);
            foreach (var attr in new[]{PointFilterAttribute.Position,PointFilterAttribute.Rotation,PointFilterAttribute.Scale,PointFilterAttribute.VertexColor})
            {
                node.filterAttribute = attr;
                node.compareVector = attr == PointFilterAttribute.Position ? site.v.p : attr == PointFilterAttribute.Rotation ? site.rotation : site.scaleXYZ;
                node.compareColor = site.v.cd; node.comparison = PointComparison.Equal;
                Assert.True(PointFilter.Matches(node,site)); node.comparison = PointComparison.NotEqual; Assert.False(PointFilter.Matches(node,site));
                node.compareVector.z -= .1f; node.compareColor.a -= .1f;
                Assert.True(PointFilter.Matches(node,site)); node.comparison = PointComparison.LessOrEqual; Assert.False(PointFilter.Matches(node,site));
                node.comparison = PointComparison.GreaterOrEqual; Assert.True(PointFilter.Matches(node,site));
            }
        }

        [Test]
        public void FilteredPointKeepsPerAxisTransformThroughCopyToPoints()
        {
            var box = N(SopOp.Primitive); var center = N(SopOp.ExtractCentroid,box);
            var styled = N(SopOp.PointAttributes,center);
            styled.writeRotation = styled.writeScale = true;
            styled.rotation = new Vector3(13,-21,37); styled.scale = new Vector3(2,3,4);
            var pool = N(SopOp.Merge,center,styled); pool.merge = MergeMode.Points;
            var filter = N(SopOp.FilterByAttribute,pool); filter.filterAttribute = PointFilterAttribute.ScaleZ;
            filter.comparison = PointComparison.Greater; filter.threshold = 2;
            var copy = N(SopOp.CopyToPoints,filter,box);
            var frame = Run(copy).pieces.Single().frame;
            var expected = Matrix4x4.TRS(Vector3.zero,Quaternion.Euler(styled.rotation),styled.scale);
            for (int i=0;i<16;i++) Assert.AreEqual(expected[i],frame[i],.0001f);
            filter.threshold = 5; Assert.IsEmpty(Run(copy).pieces);
        }

        [Test]
        public void MergeShowsConnectedInputsAndOneSpareUpToSixteen()
        {
            N(SopOp.Primitive);
            var b = N(SopOp.Primitive);
            var merge = N(SopOp.Merge);
            var window = ScriptableObject.CreateInstance<SceneSopWindow>();
            try
            {
                window.Bind(g);
                int[] Sources()
                {
                    var cards = new List<CanvasNode>();
                    window.Describe(cards);
                    Assert.AreEqual(cards[2].sources.Length, cards[2].inputs.Length);
                    return cards[2].sources;
                }
                CollectionAssert.AreEqual(new[]{-1}, Sources());
                window.SetInput(2, 0, 0);
                CollectionAssert.AreEqual(new[]{0,-1}, Sources());
                merge.inputs[10] = b.id; // Older graphs can contain gaps.
                CollectionAssert.AreEqual(new[]{0,1,-1}, Sources());
                Assert.AreEqual(b.id, merge.inputs[10]);
                window.SetInput(2, 0, -1);
                CollectionAssert.AreEqual(new[]{1,-1}, Sources());
                for (int i = 1; i < 16; i++) window.SetInput(2, i, 0);
                Assert.AreEqual(16, Sources().Length);
                CollectionAssert.DoesNotContain(Sources(), -1);
                Assert.AreEqual(16, Run(merge).pieces.Count);
                window.DisconnectNode(0, true);
                CollectionAssert.AreEqual(new[]{1,-1}, Sources());
                window.DisconnectNode(2, false);
                CollectionAssert.AreEqual(new[]{-1}, Sources());
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void MergeAcceptsSixteenAndRejectsWrongTypesOrCycles()
        {
            var grid = N(SopOp.Primitive);
            var merge = N(SopOp.Merge, Enumerable.Repeat(grid, 16).ToArray());
            Assert.AreEqual(16, Run(merge).pieces.Count);
            merge.merge = MergeMode.Points;
            Assert.Throws<InvalidOperationException>(() => Run(merge));
            merge.merge = MergeMode.Scene;
            merge.inputs[1] = merge.id;
            Assert.Throws<InvalidOperationException>(() => Run(merge));
        }

        [Test]
        public void DistanceFilterRequiresAnActualNeighbor()
        {
            var surface = N(SopOp.Primitive);
            var pts = N(SopOp.ExtractCentroid, surface);
            var other = N(SopOp.Primitive);
            other.translate = new Vector3(9, 0, 9);
            var refs = N(SopOp.ExtractCentroid, other);
            var f = N(SopOp.FilterByDistance, pts, refs);
            f.radius = .549f;
            Assert.AreEqual(1, Run(f).points.Count);
            other.translate = Vector3.right * .5f;
            Assert.AreEqual(0, Run(f).points.Count);
        }

        [Test]
        public void ResampleMeasuresTheWholeArcIncludingZeroLengthSegments()
        {
            var n = N(SopOp.ResampleCurve);
            n.length = 1;
            var v = new Value();
            var pts = new[]
            {
                Vector3.zero,
                Vector3.zero,
                Vector3.right * .25f,
                Vector3.right * .25f + Vector3.forward * 1.75f
            };
            SopCook.Curve(n, pts, v);
            CollectionAssert.AreEqual(new[] { pts[0], Vector3.right * .25f + Vector3.forward * .75f, pts[3] }, v.curves.Single());
            SopCook.Curve(n, new[] { Vector3.zero, Vector3.zero }, v);
            Assert.AreEqual(1, v.curves.Count);
        }

        [Test]
        public void EditorMenuAndDropsBuildAWiredGraphWithSceneAndAssetSources()
        {
            var window = ScriptableObject.CreateInstance<SceneSopWindow>();
            var root = new GameObject("SOP test host");
            var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var original = DragAndDrop.objectReferences;
            try
            {
                root.AddComponent<SceneSopHost>().graph = g;
                window.Bind(g);
                var lake = AssetDatabase.LoadAssetAtPath<GameObject>(TestGenerateExample.Dir + "Models/lakeWater.fbx");
                Assert.IsNotNull(lake);
                DragAndDrop.objectReferences = new Object[]
                {
                    source,
                    lake
                };
                Assert.IsTrue(window.AssetDrop(Vector2.zero, false));
                Assert.IsEmpty(g.nodes);
                Assert.IsTrue(window.AssetDrop(Vector2.zero, true));
                var commands = new Dictionary<string, Action>();
                window.AddNodeCommands(Vector2.one, (label, create) => commands.Add(label, create));
                Assert.AreEqual(Enum.GetValues(typeof(SopOp)).Length - 1, commands.Count);
                commands["Create SOP/ScatterSurface"]();
                commands["Create SOP/CopyToPoints"]();
                commands["Create SOP/SceneOutput"]();
                Assert.IsTrue(window.Accepts(2, 0, 0));
                Assert.IsFalse(window.Accepts(3, 0, 1));
                window.SetInput(2, 0, 0);
                window.SetInput(3, 0, 2);
                window.SetInput(3, 1, 1);
                window.SetInput(4, 0, 3);
                Assert.AreEqual(SopOp.GetGeo, g.nodes[0].op);
                Assert.AreEqual(SopOp.GetAsset, g.nodes[1].op);
                var host = root.GetComponent<SceneSopHost>();
                Assert.AreEqual(source, host.Binding(g.nodes[0].id));
                Assert.AreEqual(lake, g.nodes[1].asset);
                g.nodes[2].count = 3;
                host.Generate();
                Assert.AreEqual(3, host.last.results[g.output].pieces.Count);
                window.SetInput(3, 1, -1);
                host.Generate();Assert.AreEqual(3,host.markerPositions.Length);Assert.AreEqual(0,host.Generated.transform.childCount);
                Assert.IsTrue(host.Generated);
                host.Clear();
                Assert.IsTrue(source);
            }
            finally
            {
                DragAndDrop.objectReferences = original;
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void WireMenuExposesOnlyCompatibleSocketsAndPresets()
        {
            var scatter = N(SopOp.ScatterSurface);
            var downstream = SopWireChoice.For(scatter, -1);
            Assert.IsTrue(downstream.All(c => c.CanConnect(scatter, -1)));
            CollectionAssert.AreEquivalent(new[] { 0, 1 }, downstream.Where(x => x.op == SopOp.FilterByDistance).Select(x => x.input));
            Assert.AreEqual(MergeMode.Points, downstream.Single(x => x.op == SopOp.Merge).merge);
            var copy = N(SopOp.CopyToPoints);
            var upstream = SopWireChoice.For(copy, 1);
            Assert.IsTrue(upstream.All(c => c.CanConnect(copy, 1)));
            Assert.AreEqual(MergeMode.Prototypes, upstream.Single(x => x.op == SopOp.Merge).merge);
            Assert.IsTrue(upstream.Any(x => x.op == SopOp.Primitive && x.shape == Shape.Box));
            Assert.IsFalse(upstream.Any(x => x.op == SopOp.ScatterSurface));
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator WireToEmptySearchCreatesInBothDirectionsAndEscapePreservesInput()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("Requires editor graphics");
            var plane = N(SopOp.Primitive); var copy = N(SopOp.CopyToPoints); copy.position = new Vector2(310,0);
            var w = ScriptableObject.CreateInstance<SceneSopWindow>();
            PopupWindow popup = null;
            try
            {
                w.Bind(g); w.position=new Rect(100,100,1040,600); w.ShowUtility(); w.Focus(); w.Repaint();
                double until = EditorApplication.timeSinceStartup + 5;
                while(w.CanvasCenter == Vector2.zero && EditorApplication.timeSinceStartup < until) yield return null;
                Assert.AreNotEqual(Vector2.zero,w.CanvasCenter);
                void Drag(Vector2 a,Vector2 b) {
                    a=w.WindowPoint(a); b=w.WindowPoint(b);
                    w.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=a});
                    w.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=b,delta=b-a});
                    w.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=b});
                }
                PopupWindow OpenPopup() { var p=Resources.FindObjectsOfTypeAll<PopupWindow>().FirstOrDefault(); Assert.IsNotNull(p,"No port-create popup"); p.Focus(); p.SendEvent(new Event{type=EventType.Repaint}); return p; }
                void Search(string text){foreach(char c in text)popup.SendEvent(new Event{type=EventType.KeyDown,character=c});}
                void Key(KeyCode k)=>popup.SendEvent(new Event{type=EventType.KeyDown,keyCode=k});
                var place=new Vector2(160,155);Drag(plane.position+new Vector2(155,34),place);
                popup=OpenPopup(); Search("sCatTer"); Key(KeyCode.Return);yield return null;
                Assert.AreEqual(3,g.nodes.Count);var scatter=g.nodes[2];Assert.AreEqual(SopOp.ScatterSurface,scatter.op);Assert.AreEqual(plane.id,scatter.inputs[0]);Assert.Less((place-scatter.position).magnitude,1);
                Drag(copy.position+new Vector2(6,73),new Vector2(345,155));
                popup=OpenPopup(); Search("box"); Key(KeyCode.Return);yield return null;
                Assert.AreEqual(4,g.nodes.Count);Assert.AreEqual(Shape.Box,g.nodes[3].shape);Assert.AreEqual(g.nodes[3].id,copy.inputs[1]);
                Drag(copy.position+new Vector2(6,73),new Vector2(35,150));
                popup=OpenPopup();Search("nothing_matched");Key(KeyCode.Return);Key(KeyCode.Escape);yield return null;
                Assert.AreEqual(4,g.nodes.Count);Assert.AreEqual(g.nodes[3].id,copy.inputs[1]);
                Undo.PerformUndo(); Assert.AreEqual(3,g.nodes.Count);Assert.IsTrue(string.IsNullOrEmpty(g.nodes[1].inputs[1]));
            } finally {if(popup)popup.Close();w.Close();}
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator AutoUpdateFollowsParametersWiresUndoAndClear()
        {
            var grid = N(SopOp.Primitive);
            var box = N(SopOp.Primitive); box.shape = Shape.Box;
            var output = N(SopOp.SceneOutput, grid);
            var root = new GameObject("autoUpdate-test");
            var host = root.AddComponent<SceneSopHost>(); host.graph = g; host.Clear();
            var w = ScriptableObject.CreateInstance<SceneSopWindow>();
            void Scale(int i, float x)
            {
                using (var so = new SerializedObject(g))
                {
                    so.FindProperty("nodes").GetArrayElementAtIndex(i).FindPropertyRelative("scale").vector3Value = new Vector3(x,1,1);
                    Assert.IsTrue(so.ApplyModifiedProperties());
                }
            }
            System.Collections.IEnumerator Settle()
            {
                var until = EditorApplication.timeSinceStartup + .55;
                do { yield return null; } while (EditorApplication.timeSinceStartup < until);
            }
            float Width() => host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.size.x;
            try
            {
                w.Bind(g); Scale(0,2); yield return Settle(); Assert.IsFalse(host.Generated,"Off by default");
                w.SetAutoUpdate(true); Scale(0,3); Scale(0,4); yield return Settle();
                Assert.IsTrue(host.Generated,"Serialized parameter edit did not generate"); Assert.AreEqual(4f,Width(),.001f);
                var first = host.Generated; yield return Settle(); Assert.AreSame(first,host.Generated,"Idle loop");
                Scale(1,9);yield return Settle();Assert.AreSame(first,host.Generated,"Detached edits must not regenerate");Scale(1,1);
                Undo.IncrementCurrentGroup(); w.SetInput(2,0,1); Undo.FlushUndoRecordObjects(); yield return Settle();
                Assert.AreEqual(1f,Width(),.001f); Assert.IsFalse(first);
                Undo.PerformUndo(); yield return Settle(); Assert.AreEqual(4f,Width(),.001f,"Undo must regenerate");
                w.SetInput(2,0,-1); var good = host.Generated; yield return Settle();
                Assert.AreSame(good,host.Generated); Assert.IsNotEmpty(host.error);
                w.SetInput(2,0,0); yield return Settle(); Assert.IsNull(host.error);
                Scale(0,5); yield return null; w.ClearOutput(); yield return Settle(); Assert.IsFalse(host.Generated,"Clear cancelled pending update");
                Scale(0,6); yield return Settle(); Assert.AreEqual(6f,Width(),.001f);
                Scale(0,7); yield return null; w.SetAutoUpdate(false); yield return Settle(); Assert.AreEqual(6f,Width(),.001f);
            }
            finally { Object.DestroyImmediate(w); Object.DestroyImmediate(root); }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator NodePreviewIsVisibleThroughSolidGeometryInSceneView()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("Needs a graphics device");
            var host = new GameObject("PDG preview test host").AddComponent<SceneSopHost>();
            var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var view = ScriptableObject.CreateInstance<SceneView>();
            var pixels = new Texture2D(96, 96, TextureFormat.RGB24, false);
            int yellow = -1;
            void Read(SceneView current)
            {
                if (current != view || Event.current.type != EventType.Repaint || !RenderTexture.active) return;
                var rt = RenderTexture.active;
                pixels.ReadPixels(new Rect((rt.width-96)/2, (rt.height-96)/2, 96, 96), 0, 0);
                pixels.Apply();
                yellow = pixels.GetPixels32().Count(c => c.r > 80 && c.g > 80 && c.b*1.8f < Mathf.Min(c.r,c.g));
            }
            System.Collections.IEnumerator Capture()
            {
                SceneView.duringSceneGui -= Read; SceneView.duringSceneGui += Read;
                yellow = -1; double timeout = EditorApplication.timeSinceStartup + 5;
                while (yellow < 0 && EditorApplication.timeSinceStartup < timeout) { view.Repaint(); yield return null; }
                Assert.GreaterOrEqual(yellow,0,"Scene view was not rendered");
            }
            try
            {
                host.graph = g; host.Clear(); host.transform.position = new Vector3(140,30,60); host.transform.localScale = Vector3.one*3;
                var grid = N(SopOp.Primitive); var point = N(SopOp.ExtractCentroid,grid);
                var other = N(SopOp.Transform,grid); other.translate = Vector3.right*.6f;
                var points = N(SopOp.Merge,point,N(SopOp.ExtractCentroid,other)); points.merge = MergeMode.Points;
                var line = N(SopOp.ConnectNearest,points); line.radius=2;
                blocker.transform.position = host.transform.position - Vector3.forward*2.4f; blocker.transform.localScale = new Vector3(5,5,.3f);
                view.position = new Rect(80,80,550,480); view.ShowUtility(); view.drawGizmos = true; view.showGrid = false;
                view.LookAt(host.transform.position,Quaternion.identity,3.5f,true,true);
                // A floating SceneView can paint once with its previous camera transform in batch mode.
                // Place the occluder on the actual viewing ray, then take the background sample.
                yield return Capture();
                var rayDir=(view.camera.transform.position-host.transform.position).normalized;
                blocker.transform.SetPositionAndRotation(host.transform.position+rayDir*2.4f,Quaternion.LookRotation(rayDir));
                Physics.SyncTransforms();
                yield return Capture(); int background = yellow;
                Assert.IsTrue(blocker.GetComponent<BoxCollider>().bounds.IntersectRay(new Ray(view.camera.transform.position,host.transform.position-view.camera.transform.position)),"Occluder must cover preview");
                var copy=N(SopOp.CopyToPoints,point);N(SopOp.SceneOutput,copy);host.Generate();yield return Capture();
                Assert.Greater(yellow,background+3,"Generated point marker missing without an explicit node preview");
                host.Clear();yield return Capture();Assert.LessOrEqual(yellow,background+3);
                foreach (var n in new[]{point,line,grid})
                {
                    SceneSopPreview.Show(host,host.Inspect(n.id)); yield return Capture();
                    Assert.Greater(yellow,background+3,"Occluded "+n.op+" was not visible");
                }
                view.drawGizmos = false; yield return Capture(); Assert.LessOrEqual(yellow, background+3);
                view.drawGizmos = true; host.Clear(); yield return Capture(); Assert.LessOrEqual(yellow, background+3);
            }
            finally { SceneView.duringSceneGui -= Read; view.Close(); Object.DestroyImmediate(blocker); Object.DestroyImmediate(host.gameObject); Object.DestroyImmediate(pixels); }
        }

        [Test]
        public void HostInspectorTargetsItsOwnHostWhenTwoShareAGraph()
        {
            var first = new GameObject("SOP Host A").AddComponent<SceneSopHost>();
            var second = new GameObject("SOP Host B").AddComponent<SceneSopHost>();
            var w = ScriptableObject.CreateInstance<SceneSopWindow>();
            var inspector = UnityEditor.Editor.CreateEditor(second);
            try
            {
                Assert.IsInstanceOf<SceneSopHostInspector>(inspector);
                first.graph = second.graph = g;
                N(SopOp.SceneOutput, N(SopOp.Primitive));
                first.Generate(); second.Generate();
                w.Bind(g,second);
                Assert.AreSame(g,w.Asset);
                w.ClearOutput();
                Assert.IsTrue(first.Generated,"The other host should be untouched");
                Assert.IsFalse(second.Generated,"Commands should apply to the host that opened the graph");
            }
            finally
            {
                Object.DestroyImmediate(inspector); Object.DestroyImmediate(w);
                Object.DestroyImmediate(first.gameObject); Object.DestroyImmediate(second.gameObject);
            }
        }

        [Test]
        public void GetGeoWorldMeshBakesVerticesNormalsAndReflectedWindingWithoutDoublePlacement()
        {
            var h = new GameObject("host"); var src = new GameObject("source");
            var child = GameObject.CreatePrimitive(PrimitiveType.Cube); child.transform.SetParent(src.transform,false);
            try
            {
                var host = h.AddComponent<SceneSopHost>(); host.graph=g; host.Clear();
                h.transform.SetPositionAndRotation(new Vector3(9,1,3),Quaternion.Euler(15,45,10)); h.transform.localScale=new Vector3(1,2,.7f);
                src.transform.SetPositionAndRotation(new Vector3(12,7,-3),Quaternion.Euler(20,37,12)); src.transform.localScale=new Vector3(-2,1,3);
                child.transform.localPosition = new Vector3(3,1,2); child.transform.localRotation=Quaternion.Euler(25,0,0);
                var geo=N(SopOp.GetGeo); geo.liveWorldMesh=true; host.Bind(geo.id,src);
                var mesh=child.GetComponent<MeshFilter>().sharedMesh;
                var mat=child.transform.localToWorldMatrix; var expected=mat.MultiplyPoint3x4(mesh.vertices[0]);
                var piece=new SopCook(g,host).Run(geo.id).pieces.Single(); var part=piece.parts[0];
                Assert.Less((part.v[0].p-expected).magnitude,1e-4f);
                Assert.Less((part.v[0].n-mat.inverse.transpose.MultiplyVector(mesh.normals[0]).normalized).magnitude,1e-4f);
                Assert.AreEqual(mesh.GetTriangles(0)[2],part.tri[0]); Assert.AreEqual(mesh.uv[0],part.v[0].uv);
                Assert.Less((h.transform.TransformPoint(piece.Realize().Single().v[0].p)-expected).magnitude,1e-4f);
                var pt=N(SopOp.ExtractCentroid,N(SopOp.Primitive)); var copies=N(SopOp.CopyToPoints,pt,geo);
                Assert.Less((h.transform.TransformPoint(new SopCook(g,host).Run(copies.id).Parts().Single().v[0].p)-expected).magnitude,1e-4f);
            } finally {Object.DestroyImmediate(h); Object.DestroyImmediate(src);}
        }

        [Test]
        public void LiveGetGeoCommitsOutputAndPreviewOnceAfterACompletedGesture()
        {
            var h = new GameObject("Live host"); var src = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var host = h.AddComponent<SceneSopHost>(); host.graph = g; host.Clear();
                var geo = N(SopOp.GetGeo); geo.liveWorldMesh = true; host.Bind(geo.id,src);
                N(SopOp.SceneOutput,geo); host.Generate(); host.Inspect(geo.id);
                var oldRoot = host.Generated; var oldCook = host.last;
                double now = Time.realtimeSinceStartupAsDouble;
                void Tick(double seconds,bool held=false) => host.PollLiveSources(now+=seconds,held);
                for(int i=0;i<10;i++)
                {
                    src.transform.position += Vector3.right; Tick(.12,true);
                    Assert.AreSame(oldRoot,host.Generated); Assert.AreSame(oldCook,host.last);
                }
                Tick(1,true); Assert.AreSame(oldRoot,host.Generated,"Pause with handle held must not cook");
                src.transform.position += Vector3.right; Tick(.12); Tick(.12);
                Assert.AreSame(oldRoot,host.Generated,"Last change restarts settle timer");
                Tick(.2); Assert.IsFalse(oldRoot); Assert.AreNotSame(oldCook,host.last); Assert.AreEqual(geo.id,host.preview);
                var current = host.Generated; var currentCook = host.last;
                Assert.That(current.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.center.x,Is.EqualTo(11).Within(.001f));
                Tick(1); Tick(1); Assert.AreSame(current,host.Generated); Assert.AreSame(currentCook,host.last);
                src.transform.position += Vector3.up; Tick(.12); host.Clear(); Tick(1);
                Assert.IsFalse(host.Generated); Assert.IsNull(host.last);
            } finally { Object.DestroyImmediate(h); Object.DestroyImmediate(src); }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator LiveGetGeoUpdatesOutputAndPreviewWithoutGraphWindow()
        {
            var h=new GameObject("live host"); var src=new GameObject("bound root");
            var child=GameObject.CreatePrimitive(PrimitiveType.Cube); child.transform.SetParent(src.transform,false);
            var host=h.AddComponent<SceneSopHost>(); host.graph=g; host.Clear(); var geo=N(SopOp.GetGeo); host.Bind(geo.id,src);
            var output=N(SopOp.SceneOutput,geo); Mesh clone=null;
            System.Collections.IEnumerator Wait(){var t=EditorApplication.timeSinceStartup+.65; do{yield return null;}while(EditorApplication.timeSinceStartup<t);}
            Vector3 Center()=>h.transform.TransformPoint(host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh.bounds.center);
            try
            {
                host.Generate(); var original=host.Generated; child.transform.localPosition=Vector3.right; yield return Wait();
                Assert.AreSame(original,host.Generated,"Legacy mode must not live cook");
                geo.liveWorldMesh=true; yield return Wait(); Assert.Less((Center()-child.transform.position).magnitude,.001f);
                host.Inspect(geo.id); src.transform.position+=new Vector3(4,3,1); child.transform.localScale=Vector3.one*2;
                h.transform.position+=Vector3.one; yield return Wait(); Assert.Less((Center()-child.transform.position).magnitude,.001f);
                Assert.AreEqual(geo.id,host.preview); Assert.Less((host.last.results[geo.id].pieces[0].parts[0].v[0].p-child.transform.TransformPoint(child.GetComponent<MeshFilter>().sharedMesh.vertices[0])).magnitude,.001f);
                var filter=child.GetComponent<MeshFilter>(); clone=Object.Instantiate(filter.sharedMesh); filter.sharedMesh=clone; var old=host.Generated; yield return Wait(); Assert.IsFalse(old);
                old=host.Generated; yield return Wait(); Assert.AreSame(old,host.Generated,"No continuous rebuild while idle");
                var verts=clone.vertices; verts[0]+=Vector3.one*.1f; clone.vertices=verts; host.NotifyLiveMeshChanged(); yield return Wait(); Assert.IsFalse(old);
                // An ancestor binding must not recursively import its own generated children.
                host.Bind(geo.id,h); child.transform.SetParent(h.transform,true); yield return Wait(); Assert.AreEqual(clone.vertexCount,host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount);
                old=host.Generated; yield return Wait(); Assert.AreSame(old,host.Generated);
                geo.liveWorldMesh=false; host.Bind(geo.id,src);child.transform.SetParent(src.transform,true); yield return Wait(); old=host.Generated;
                src.transform.position+=Vector3.right;yield return Wait(); Assert.AreSame(old,host.Generated);
                host.Clear();geo.liveWorldMesh=true;host.Inspect(geo.id);var prev=host.last;child.transform.localPosition+=Vector3.up;yield return Wait();Assert.AreNotSame(prev,host.last);Assert.IsFalse(host.Generated);
                host.Clear(); src.transform.position+=Vector3.up;yield return Wait();Assert.IsNull(host.last);Assert.IsFalse(host.Generated);
            } finally {Object.DestroyImmediate(h);Object.DestroyImmediate(src);if(clone) Object.DestroyImmediate(clone);}
        }

        [Test]
        public void OnlyGetGeoHasTheWorldMeshCardOptionAndUndoRestoresIt()
        {
            var source=N(SopOp.GetGeo); N(SopOp.GetAsset);
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try
            {
                w.Bind(g); var cards=new List<CanvasNode>(); w.Describe(cards);
                Assert.AreEqual("Live World Mesh",cards[0].toggleLabel); Assert.IsFalse(cards[0].toggleValue);
                Assert.IsNull(cards[1].toggleLabel); Undo.IncrementCurrentGroup(); w.ToggleNodeOption(0);
                Assert.IsTrue(source.liveWorldMesh); Undo.FlushUndoRecordObjects(); Undo.PerformUndo(); Assert.IsFalse(g.nodes[0].liveWorldMesh);
            } finally {Object.DestroyImmediate(w);}
        }

        [Test]
        public void ShippedTestGenerateGraphHasOriginalReferenceBranches()
        {
            var demo = AssetDatabase.LoadAssetAtPath<SceneSopGraph>("Assets/PDG/Samples/TestGenerate/TestGenerate.asset");
            Assert.NotNull(demo);
            var c = new SopCook(demo);
            var output = c.Run();
            Value V(string name) => c.results[demo.nodes.Single(n => n.label == name).id];
            Assert.AreEqual(1015, V("merge6").points.Count);
            Assert.AreEqual(2027, V("merge5").points.Count);
            Assert.AreEqual(1012 + V("smooth1").curves.Sum(q => q.Length), V("merge2").points.Count);
            Assert.AreEqual(2, V("copytopoints5").pieces.Count);
            Assert.AreEqual(640, V("copytopoints10").pieces.Count);
            Assert.AreEqual(4 * V("attribwrangle8").points.Count, V("pointreplicate2").points.Count);
            Assert.IsTrue(output.Parts().All(p => p.v.All(v => v.p.z >= -5.0001f)));
        }
    }
}
