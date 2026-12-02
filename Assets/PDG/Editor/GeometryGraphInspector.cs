using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    [CustomEditor(typeof(GeometryGraph))]
    public sealed class GeometryGraphInspector : UnityEditor.Editor
    {
        internal int selected;
        Vector2Int tile;
        GeoValue preview;
        WorldGraph world;
        int size = 32;
        string error;
        GeoOp add;
        void OnEnable()
        {
            var path = AssetDatabase.GetAssetPath(target);
            if (!string.IsNullOrEmpty(path)) world = AssetDatabase.LoadMainAssetAtPath(path) as WorldGraph;
            if (!world) { var host = FindObjectsOfType<WorldHost>().FirstOrDefault(h => h.graph && h.graph.geometry == G); if (host) world = host.graph; }
            SceneView.duringSceneGui += SceneHandles;
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= SceneHandles;
        }

        void SceneHandles(SceneView view)
        {
            if (!G || selected < 0 || selected >= G.nodes.Count)
                return;
            var n = G.nodes[selected];
            if (n.op != GeoOp.Spline || n.knots == null)
                return;
            using (new Handles.DrawingScope(new Color(.95f, .65f, .13f)))
            {
                if(n.knots.Length>1) Handles.DrawPolyLine(n.knots);
                for (int j = 0; j < n.knots.Length; j++)
                {
                    EditorGUI.BeginChangeCheck();
                    var v = Handles.PositionHandle(n.knots[j], Quaternion.identity);
                    if (EditorGUI.EndChangeCheck())
                    {
                        int ix = j;
                        Modify("Move spline knot", () => n.knots[ix] = v);
                    }
                }
            }
        }

        internal void SelectNode(int i)
        {
            selected = i;
            preview = null;
            error = null;
        }

        GeometryGraph G => (GeometryGraph)target;

        [MenuItem("Assets/Create/PDG/Road World Example")]
        static void Create()
        {
            string path = EditorUtility.SaveFilePanelInProject("Create road world", "RoadWorld", "asset", "Creates a new graph with an embedded geometry graph; never overwrites an existing asset.");
            if (string.IsNullOrEmpty(path))
                return;
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            var g = CreateInstance<WorldGraph>();
            g.MakeExample();
            var mask = g.nodes.Find(t => t.op == Op.RoadMask);
            foreach (var n in g.nodes)
                if (n.input == mask.id)
                    n.input = mask.input;
            g.nodes.Remove(mask);
            g.geometry = CreateInstance<GeometryGraph>();
            g.geometry.name = "Road geometry";
            g.geometry.RoadExample();
            AssetDatabase.CreateAsset(g, path);
            AssetDatabase.AddObjectToAsset(g.geometry, g);
            EditorUtility.SetDirty(g);
            AssetDatabase.SaveAssets();
            Selection.activeObject = g.geometry;
        }

        internal void Modify(string label, Action f)
        {
            Undo.RecordObject(G, label);
            f();
            EditorUtility.SetDirty(G);
            preview = null;
            GeometryChanges.Mark(G);
        }

        public override void OnInspectorGUI() => DrawInspector(1, null);

        internal void DrawInspector(int selectionCount, Action deleteSelection)
        {
            var g = G;
            if (GUILayout.Button("Open node canvas"))
                GeometryCanvas.Open(g);
            EditorGUILayout.LabelField("Geometry DAG  ·  v" + PdgVersion.Tool, EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Select a node; inputs below are typed connections. Inputs may point forward. Subgraphs reuse this tile's source data.", MessageType.None);
            if (!g.nodes.Any())
            {
                if (GUILayout.Button("Initialize road example"))
                    Modify("Initialize road", g.RoadExample);
            }

            var names = g.nodes.Select((n, i) => $"{i}: {n.op}").ToArray();
            if (names.Length > 0)
            {
                selected = Mathf.Clamp(selected, -1, names.Length - 1);
                for (int j = 0; j < names.Length; j++)
                {
                    var item = g.nodes[j];
                    var line = names[j] + (item.inputs.Length == 0 ? "" : "   ←   " + string.Join(", ", item.inputs));
                    if (GUILayout.Toggle(j == selected, line, EditorStyles.miniButton) && j != selected)
                    {
                        selected = j;
                        preview = null;
                        error = null;
                    }
                }

                if (selected >= 0)
                {
                    var node = g.nodes[selected];
                    serializedObject.Update();
                    var sn = serializedObject.FindProperty("nodes").GetArrayElementAtIndex(selected);
                    void Field(string prop) => EditorGUILayout.PropertyField(sn.FindPropertyRelative(prop), true);
                    switch (node.op)
                    {
                        case GeoOp.Spline:
                            Field("knots");
                            break;
                        case GeoOp.ImportMesh:
                            Field("mesh");
                            Field("tile");
                            break;
                        case GeoOp.Wrangle:
                            Field("code");
                            break;
                        case GeoOp.Flatten:
                        case GeoOp.Road:
                        case GeoOp.ClearAndClassify:
                            Field("width");
                            break;
                        case GeoOp.Custom:
                            Field("extension");
                            if (node.extension)
                                EditorGUILayout.LabelField("Reads: " + string.Join(",", node.extension.Reads) + "   Writes: " + string.Join(",", node.extension.Writes));
                            break;
                        case GeoOp.Argument:
                            Field("argumentIndex");
                            Field("argumentType");
                            break;
                        case GeoOp.Subgraph:
                            Field("subgraph");
                            Field("subOutput");
                            break;
                    }

                    if (serializedObject.ApplyModifiedProperties())
                    {
                        preview = null;
                        GeometryChanges.Mark(G);
                    }

                    Port[] ports = Ports(node);
                    if (ports.Length != node.inputs.Length)
                    {
                        if (GUILayout.Button("Initialize typed ports"))
                            Modify("Set input slots", () => node.inputs = Enumerable.Repeat(-1, ports.Length).ToArray());
                    }
                    else
                        for (int j = 0; j < ports.Length; j++)
                        {
                            int idx = j;
                            var choices = g.nodes.Select((v, id) => new { v, id }).Where(a => a.id != selected && TypeOf(a.v, 0) == ports[idx]).ToArray();
                            int val = Pick("Input " + j + " · " + ports[j], node.inputs[j], choices.Select(v => v.id).ToArray(), names);
                            if (val != node.inputs[j])
                                Modify("Connect port", () => node.inputs[idx] = val);
                        }

                }

                void Output(string label, Port type, ref int current)
                {
                    var ids = g.nodes.Select((v, id) => new { v, id }).Where(a => TypeOf(a.v, 0) == type).Select(a => a.id).ToArray();
                    int v = Pick(label, current, ids, names);
                    if (v != current)
                    {
                        Undo.RecordObject(g, "Set output");
                        current = v;
                        EditorUtility.SetDirty(g);
                        GeometryChanges.Mark(G);
                    }
                }

                Output("Terrain output", Port.Height, ref g.heightOutput);
                Output("Scatter output", Port.Points, ref g.pointsOutput);
                Output("Surface output", Port.Mesh, ref g.meshOutput);
                world = (WorldGraph)EditorGUILayout.ObjectField("Base world for preview", world, typeof(WorldGraph), false);
                tile = EditorGUILayout.Vector2IntField("Preview tile", tile);
                if (selected >= 0 && GUILayout.Button("Cook selected node"))
                    Cook();
                if (error != null)
                    EditorGUILayout.HelpBox(error, MessageType.Warning);
                if (preview != null)
                    DrawPreview();
                if (selected >= 0 && GUILayout.Button(selectionCount > 1 ? $"Delete {selectionCount} selected nodes" : "Delete selected node"))
                {
                    if (selectionCount > 1 && deleteSelection != null) deleteSelection();
                    else DeleteNodes(new[]{selected});
                }
            }

            add = (GeoOp)EditorGUILayout.EnumPopup("New operator", add);
            if (GUILayout.Button("Add operator")) AddAt(add, null);
        }

        internal void AddAt(GeoOp op, Vector2? position) => Modify("Add geometry node", () =>
        {
            var n = new GeoNode { op = op, placed = position.HasValue, position = position.GetValueOrDefault() };
            n.inputs = Enumerable.Repeat(-1, Ports(n).Length).ToArray();
            G.nodes.Add(n);
            SelectNode(G.nodes.Count - 1);
        });

        internal void DeleteNodes(int[] indices) => Modify("Delete selected nodes", () =>
        {
            var g = G;
            var remove = new bool[g.nodes.Count];
            foreach (int i in indices) remove[i] = true;
            var map = new int[remove.Length];
            int next = 0;
            for (int i = 0; i < map.Length; i++)
            {
                map[i] = remove[i] ? -1 : next++;
                // Old graphs derive positions from array indices until moved. Do not shift surviving cards on delete.
                if (map[i] >= 0 && map[i] != i && !g.nodes[i].placed)
                {
                    g.nodes[i].position = GeometryCanvas.DefaultPosition(i);
                    g.nodes[i].placed = true;
                }
            }
            int Remap(int i) => i >= 0 && i < map.Length ? map[i] : -1;
            int old = 0;
            g.nodes.RemoveAll(_ => remove[old++]);
            foreach (var n in g.nodes)
                for (int j = 0; j < n.inputs.Length; j++) n.inputs[j] = Remap(n.inputs[j]);
            g.heightOutput = Remap(g.heightOutput);
            g.pointsOutput = Remap(g.pointsOutput);
            g.meshOutput = Remap(g.meshOutput);
            SelectNode(-1);
        });

        static int Pick(string label, int current, int[] ids, string[] names)
        {
            var choices = new[]
            {
                "(none)"
            }.Concat(ids.Select(i => names[i])).ToArray();
            int index = Array.IndexOf(ids, current) + 1;
            int chosen = EditorGUILayout.Popup(label, index, choices);
            return chosen == index ? current : chosen == 0 ? -1 : ids[chosen - 1];
        }

        internal static Port? TypeOf(GeoNode n, int depth)
        {
            switch (n.op)
            {
                case GeoOp.Height:
                case GeoOp.Flatten:
                    return Port.Height;
                case GeoOp.Points:
                case GeoOp.ClearAndClassify:
                    return Port.Points;
                case GeoOp.Distance:
                    return Port.Distance;
                case GeoOp.Spline:
                    return Port.Curve;
                case GeoOp.Custom:
                    return n.extension ? (Port? )n.extension.Output : null;
                case GeoOp.Argument:
                    return n.argumentType;
                case GeoOp.Subgraph:
                    return depth < 12 && n.subgraph && n.subOutput >= 0 && n.subOutput < n.subgraph.nodes.Count ? TypeOf(n.subgraph.nodes[n.subOutput], depth + 1) : null;
                default:
                    return Port.Mesh;
            }
        }

        internal static Port[] Ports(GeoNode n)
        {
            switch (n.op)
            {
                case GeoOp.Distance:
                    return new[]
                    {
                        Port.Curve
                    };
                case GeoOp.Flatten:
                    return new[]
                    {
                        Port.Height,
                        Port.Distance
                    };
                case GeoOp.Road:
                    return new[]
                    {
                        Port.Curve,
                        Port.Height
                    };
                case GeoOp.ClearAndClassify:
                    return new[]
                    {
                        Port.Points,
                        Port.Distance
                    };
                case GeoOp.DeleteFaces:
                case GeoOp.Wrangle:
                    return new[]
                    {
                        Port.Mesh
                    };
                case GeoOp.Custom:
                    return n.extension ? n.extension.Inputs : Array.Empty<Port>();
                case GeoOp.Subgraph:
                    try
                    {
                        return GeoPlan.Signature(n.subgraph, n.subOutput);
                    }
                    catch (ArgumentException)
                    {
                        return Array.Empty<Port>();
                    }

                default:
                    return Array.Empty<Port>();
            }
        }

        int res;
        void Cook()
        {
            preview = null;
            error = null;
            WorldGraph g = null;
            try
            {
                if (world)
                    g = Instantiate(world);
                else
                {
                    g = CreateInstance<WorldGraph>();
                    g.MakeExample();
                }

                g.geometry = null;
                var plan = new WorldPlan(g);
                int x = tile.x, z = tile.y;
                var terrain = plan.Generate(x, z, Layer.Terrain);
                var pts = plan.Generate(x, z, Layer.Forest);
                size = plan.size;
                res = plan.n;
                preview = GeoPlan.Preview(G, selected, new TileContext(x, z, res, size, terrain.height, pts.trees, default));
            }
            catch (Exception e)
            {
                error = e.GetBaseException().Message;
            }
            finally
            {
                if (g)
                    DestroyImmediate(g);
            }
        }

        void DrawPreview()
        {
            var v = preview;
            EditorGUILayout.LabelField(v.type + " · XZ / tile", EditorStyles.miniBoldLabel);
            Rect r = GUILayoutUtility.GetAspectRect(1);
            if (Event.current.type != EventType.Repaint)
                return;
            EditorGUI.DrawRect(r, new Color(.1f, .12f, .14f));
            Vector3 P(float x, float z) => new Vector3(r.x + x / size * r.width, r.yMax - z / size * r.height);
            Handles.BeginGUI();
            var old = Handles.color;
            Handles.color = Color.cyan;
            try
            {
                switch (v.type)
                {
                    case Port.Height:
                    case Port.Distance:
                        int n = Math.Min(32, res);
                        for (int z = 0; z < n; z++)
                            for (int x = 0; x < n; x++)
                            {
                                float px = x * size / (float)n, pz = z * size / (float)n;
                                float a = v.type == Port.Height ? .5f + v.height[(1 + z * res / n) * (res + 3) + 1 + x * res / n] / 20 : v.distance(tile.x * size + px, tile.y * size + pz).x / size;
                                var p = P(px, pz + size / (float)n);
                                EditorGUI.DrawRect(new Rect(p.x, p.y, r.width / n + 1, r.height / n + 1), Color.Lerp(new Color(.08f, .18f, .24f), new Color(.82f, .91f, .57f), a));
                            }

                        break;
                    case Port.Points:
                        foreach (var p in v.points.rows.Take(2048))
                        {
                            var s = P(p.x, p.z);
                            EditorGUI.DrawRect(new Rect(s.x, s.y, 2, 2), Color.green);
                        }

                        break;
                    case Port.Curve:
                        for (int i = 1; i < v.curve.Length; i++)
                        {
                            var a = v.curve[i - 1];
                            var b = v.curve[i];
                            var p = P(a.x - tile.x * size, a.z - tile.y * size);
                            var q = P(b.x - tile.x * size, b.z - tile.y * size);
                            if (r.Contains(p) && r.Contains(q))
                                Handles.DrawLine(p, q);
                        }

                        break;
                    case Port.Mesh:
                        var m = v.mesh;
                        for (int j = 0; j < Math.Min(6000, m.triangles.Length); j += 3)
                        {
                            var a = m.P[m.triangles[j]];
                            var b = m.P[m.triangles[j + 1]];
                            var c = m.P[m.triangles[j + 2]];
                            Handles.DrawLine(P(a.x, a.z), P(b.x, b.z));
                            Handles.DrawLine(P(b.x, b.z), P(c.x, c.z));
                            Handles.DrawLine(P(c.x, c.z), P(a.x, a.z));
                        }

                        break;
                }
            }
            finally
            {
                Handles.color = old;
                Handles.EndGUI();
            }
        }
    }
}

