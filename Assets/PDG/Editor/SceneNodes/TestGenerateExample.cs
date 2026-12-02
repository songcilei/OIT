using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using PdgWorld.Sop;

namespace PdgWorld.Editor
{
    public static class TestGenerateExample
    {
        public const string Dir = "Assets/PDG/Samples/TestGenerate/", GraphPath = Dir + "TestGenerate.asset", ScenePath = Dir + "TestGenerate.unity";
        [MenuItem("Tools/PDG/Open TestGenerate Demo")]
        public static void Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            EditorSceneManager.OpenScene(ScenePath);
            SceneSopWindow.Open(AssetDatabase.LoadAssetAtPath<SceneSopGraph>(GraphPath));
            SceneView.lastActiveSceneView?.LookAt(new Vector3(0, 0, 0), Quaternion.Euler(55, 0, 0), 8);
        }

        // Used to author the shipped assets in an empty validation project. Never overwrite user edits.
        public static void Build()
        {
            if (File.Exists(GraphPath) || File.Exists(ScenePath))
                throw new IOException("Example exists; refusing to overwrite");
            var g = ScriptableObject.CreateInstance<SceneSopGraph>();
            g.name = "TestGenerate";
            int row = 0;
            var depth = new Dictionary<string, int>();
            SopNode N(SopOp op, string label, params SopNode[] input)
            {
                int d = input.Length == 0 ? 0 : 1 + input.Max(x => depth[x.id]);
                var n = g.Add(op, label, new Vector2(d * 210, row * 105), input);
                depth[n.id] = d;
                return n;
            }

            SopNode Primitive(string name, Shape s, Vector3 size, Color col, float y = 0)
            {
                var n = N(SopOp.Primitive, name);
                n.shape = s;
                n.scale = size;
                n.color = col;
                n.translate = Vector3.up * y;
                return n;
            }

            SopNode Scatter(string name, SopNode src, int count, int seed = 0, int relax = 10)
            {
                var n = N(SopOp.ScatterSurface, name, src);
                n.count = count;
                n.seed = seed;
                n.relax = relax;
                return n;
            }

            SopNode Model(string label, string filename, float hipExtent, float scale, float y = 1)
            {
                string path = Dir + "Models/" + filename + ".fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                if (!importer.isReadable)
                {
                    importer.isReadable = true;
                    importer.SaveAndReimport();
                }

                var n = N(SopOp.GetAsset, label);
                n.asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var parts = new SopCook(g).Run(n.id).Parts().SelectMany(p => p.v).ToArray();
                var bounds = new Bounds(parts[0].p, Vector3.zero);
                foreach (var v in parts)
                    bounds.Encapsulate(v.p);
                // Match measured source units once at authoring, rather than blindly multiplying by 0.01 twice.
                var t = N(SopOp.Transform, "transform · " + filename, n);
                float unit = hipExtent / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                t.scale = new Vector3(1, y, 1) * (unit * scale);
                return t;
            }

            SopNode ColorYaw(string name, SopNode input, bool yaw, Color c, bool paint)
            {
                var n = N(SopOp.PointAttributes, name, input);
                n.randomYaw = yaw;
                n.yawRange = new Vector2(0, .6946f * 100 * Mathf.Rad2Deg);
                n.color = c;
                n.writeColor = paint;
                return n;
            }

            SopNode Merge(string name, MergeMode mode, params SopNode[] inputs)
            {
                var n = N(SopOp.Merge, name, inputs);
                n.merge = mode;
                return n;
            }

            SopNode Filter(string name, SopNode points, SopNode refs, float r)
            {
                var n = N(SopOp.FilterByDistance, name, points, refs);
                n.radius = r;
                return n;
            }

            SopNode Copy(string name, SopNode points, SopNode prot) => N(SopOp.CopyToPoints, name, points, prot);
            var ground = Primitive("grid1 · ground", Shape.Grid, new Vector3(10, 1, 10), new Color(.78f, .86f, .72f));
            row = 1;
            var lake = Model("file1 · lakeWater", "lakeWater", 227.85004f, .01f);
            lake.translate = Vector3.up * .01f;
            row = 2;
            var lp = ColorYaw("attribwrangle5", Scatter("scatter5", ground, 2, 13), true, Color.blue, true);
            var lakes = Copy("copytopoints5", lp, lake);
            row = 3;
            var lakeRef = Scatter("scatter6", lakes, 1000);
            row = 4;
            var lakeLocal = Scatter("scatter11", lakes, 1000);
            row = 5;
            var centerBox = Primitive("box1", Shape.Box, new Vector3(.21f, 3.528f, .21f), Color.white);
            var shift = N(SopOp.Transform, "transform6", centerBox);
            shift.translate = new Vector3(2.46f, 0, 2.2f);
            var center = N(SopOp.ExtractCentroid, "extractcentroid1", shift);
            var ring = N(SopOp.PointReplicate, "pointreplicate1", center);
            ring.count = 15;
            ring.scale = Vector3.one * 3.29f;
            row = 6;
            var keep = Filter("attribwrangle8", ring, lakeLocal, .389f);
            var villageColor = new Color(.85f, .42f, .19f);
            var tall = Copy("copytopoints8", keep, Primitive("village1", Shape.Box, new Vector3(.154f, .924f, .154f), villageColor, .0435f));
            row = 7;
            var four = N(SopOp.PointReplicate, "pointreplicate2", keep);
            four.count = 4;
            four.distribution = ReplicateShape.Grid;
            var posts = Copy("copytopoints9", four, Primitive("tube4", Shape.Tube, new Vector3(.0356f, .125f, .0356f), Color.gray));
            var local = Merge("merge7", MergeMode.Scene, tall, posts);
            row = 11;
            var m6 = Merge("merge6", MergeMode.Points, lakeRef, ring);
            row = 15;
            var conePoints = Scatter("scatter1", ground, 12, 1, 3);
            var size = N(SopOp.PointAttributes, "attribwrangle1", conePoints);
            size.randomScale = true;
            size.scaleRange = new Vector2(.001f, 1);
            var cone = Primitive("tube1", Shape.Tube, new Vector3(1, .52f, 1), new Color(.23f, .55f, .28f), .2f);
            cone.topRadius = 0;
            var cones = Copy("copytopoints1", Filter("ROVM1", size, m6, .549f), cone);
            var mountains = new SopNode[4];
            float[] extents =
            {
                294.01588f,
                573.53043f,
                747.29602f,
                448.07585f
            };
            for (int i = 0; i < 4; i++)
            {
                row = 16 + i;
                mountains[i] = Model("mountain" + (i + 1), "mountain_" + (i + 1), extents[i], .005f, .45f);
            }

            row = 20;
            var pool = Merge("merge3", MergeMode.Prototypes, mountains);
            row = 24;
            var mp = ColorYaw("attribwrangle4", Scatter("scatter4", ground, 6), true, Color.white, false);
            var assign = N(SopOp.AssignPiece, "attribfrompieces1", mp, pool);
            assign.choice = PieceMode.Cycle;
            var peaks = Copy("copytopoints4", Filter("ROVM4", assign, m6, .549f), pool);
            var mr = N(SopOp.PointAttributes, "attribwrangle6", Scatter("scatter8", peaks, 1000));
            mr.projectY = true;
            row = 25;
            var m5 = Merge("merge5", MergeMode.Points, conePoints, mr, m6);
            row = 29;
            var vp = Filter("ROVM", Scatter("scatter2", ground, 56), m5, .549f);
            var villages = Copy("copytopoints2", vp, Primitive("village", Shape.Box, Vector3.one * .154f, villageColor, .0435f));
            row = 30;
            var lines = N(SopOp.ConnectNearest, "checkNextPoint + CreateLine", vp);
            lines.radius = 10;
            var rs = N(SopOp.ResampleCurve, "resample1", lines);
            rs.length = .083f;
            var noise = N(SopOp.NoiseOffset, "attribwrangle2", rs);
            noise.strength = .48f;
            var smooth = N(SopOp.SmoothCurve, "smooth1", noise);
            smooth.strength = .38f;
            var road = N(SopOp.SweepRibbon, "sweep1", smooth);
            road.length = .0332f;
            road.color = new Color(.34f, .23f, .15f);
            var roadPts = N(SopOp.CurvePoints, "road reference points", smooth);
            roadPts.position.y += 90;
            row = 32;
            var m2 = Merge("merge2", MergeMode.Points, conePoints, roadPts, lakeRef);
            row = 36;
            var cluster = N(SopOp.ClusterPoints, "clusterpoints1", ground);
            cluster.count = 30;
            cluster.seed = 10;
            cluster.iterations = 50;
            var dense = Scatter("scatter3", cluster, 416, 0, 1);
            dense.useCluster = true;
            var attr = N(SopOp.FilterByAttribute, "Cd.r <= 1", dense);
            attr.threshold = 1;
            var dk = Filter("attribwrangle3", attr, m2, .1629f);
            var small = Copy("copytopoints3", dk, Primitive("tube2", Shape.Tube, new Vector3(.0356f, .125f, .0356f), Color.white));
            row = 37;
            var spheres = Copy("copytopoints6", Filter("ROVM2", Scatter("scatter7", ground, 11, 22), m5, .65f), Primitive("sphere1", Shape.Sphere, Vector3.one * .19f, new Color(.76f, .33f, .45f)));
            row = 38;
            var lakePosts = Copy("copytopoints7", ColorYaw("attribwrangle7", Scatter("scatter9", lakes, 2), false, new Color(.5f, .5f, 0), true), Primitive("tube3", Shape.Tube, new Vector3(.144f, .23f, .144f), Color.white));
            row = 39;
            var boxes = Copy("copytopoints10", Scatter("scatter10", ground, 640), Primitive("box2", Shape.Box, Vector3.one * .03f, new Color(.85f, .82f, .57f)));
            var gv = N(SopOp.GeometryView, "placed box vertices", boxes);
            var del = N(SopOp.DeleteNearVertices, "ROVM3", gv, m5);
            del.radius = .549f;
            row = 40;
            var final = Merge("merge1", MergeMode.Scene, villages, ground, cones, road, small, peaks, lakes, spheres, lakePosts, del, local);
            var clip = N(SopOp.ClipPlane, "clip1 · Z >= -5", final);
            clip.planeOffset = -5;
            N(SopOp.SceneOutput, "SceneOutput", clip);
            // Separate cards created on the same row/depth, including the variable-height Merge sockets.
            foreach (var column in g.nodes.GroupBy(n => n.position.x))
            {
                float y = -100;
                foreach (var n in column.OrderBy(x => x.position.y))
                {
                    n.position.y = Math.Max(y, n.position.y);
                    y = n.position.y + 80 + 19 * n.Ports;
                }
            }

            AssetDatabase.CreateAsset(g, GraphPath);
            AssetDatabase.SaveAssets();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var host = new GameObject("TestGenerate • Scene SOP").AddComponent<SceneSopHost>();
            host.graph = g;
            host.useVertexColors = true;
            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.transform.position = new Vector3(4, 11, -9);
            cam.transform.LookAt(Vector3.zero);
            cam.orthographic = true;
            cam.orthographicSize = 7;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(.08f, .11f, .14f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50, -30, 0);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }
    }
}
