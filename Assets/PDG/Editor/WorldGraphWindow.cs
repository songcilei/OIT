using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PdgWorld.Editor
{
    public sealed class WorldGraphWindow : GraphCanvasWindow
    {
        const string Demo = "Assets/PDG/Samples/ForestDemo";
        [SerializeField]
        WorldGraph graph;
        [SerializeField]
        string selected;
        Vector2 sideScroll;
        string message;
        Op add = Op.PointWrangle;
        double applyAt;
        Task bake;
        CancellationTokenSource cancel;
        int done, total;
        WorldHost host;
        [MenuItem("Tools/PDG/World Graph")]
        public static void Open()
        {
            var w = GetWindow<WorldGraphWindow>("PDG " + PdgVersion.Tool);
            if (!w.graph)
                w.graph = AssetDatabase.LoadAssetAtPath<WorldGraph>(Demo + ".asset");
            w.FindHost();
        }

        [MenuItem("Tools/PDG/Open Forest Demo")]
        static void DemoScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            EditorSceneManager.OpenScene(Demo + ".unity");
            Open();
            var window = GetWindow<WorldGraphWindow>();
            window.Bind(AssetDatabase.LoadAssetAtPath<WorldGraph>(Demo + ".asset"));
            Frame();
        }

        [MenuItem("Tools/PDG/Open Road World Demo")]
        static void RoadScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            const string path = "Assets/PDG/Samples/RoadWorld";
            EditorSceneManager.OpenScene(path + ".unity");
            var g = AssetDatabase.LoadAssetAtPath<WorldGraph>(path + ".asset");
            var w = GetWindow<WorldGraphWindow>();
            w.Bind(g);
            GeometryCanvas.Open(g.geometry);
            Frame();
        }

        static void Frame()
        {
            if (SceneView.lastActiveSceneView)
                SceneView.lastActiveSceneView.LookAt(new Vector3(96, 0, 68), Quaternion.Euler(38, 24, 0), 65);
        }

        [UnityEditor.Callbacks.OnOpenAsset]
        static bool OnAsset(int id, int line)
        {
            if (!(EditorUtility.InstanceIDToObject(id)is WorldGraph g))
                return false;
            Open();
            var w = GetWindow<WorldGraphWindow>();
            w.Bind(g);
            return true;
        }

        void OnEnable()
        {
            wantsMouseMove = true;
            Undo.undoRedoPerformed += CanvasUndo;
            SceneView.duringSceneGui += Road;
            Undo.undoRedoPerformed += Schedule;
            EditorApplication.update += Pump;
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= CanvasUndo;
            SceneView.duringSceneGui -= Road;
            Undo.undoRedoPerformed -= Schedule;
            EditorApplication.update -= Pump;
            cancel?.Cancel();
            var task = bake;
            var source = cancel;
            if (task != null)
                task.ContinueWith(t =>
                {
                    var ignored = t.Exception;
                    source?.Dispose();
                }, TaskScheduler.Default);
            bake = null;
            cancel = null;
        }

        internal void Bind(WorldGraph g)
        {
            graph = g;
            selected = inspection = message = null;
            applyAt = 0;
            FindHost();
        }

        void FindHost()
        {
            host = FindObjectsOfType<WorldHost>().FirstOrDefault(h => h.graph == graph);
        }

        void Schedule()
        {
            applyAt = EditorApplication.timeSinceStartup + .22;
        }

        void Change(string label, Action change, bool data = true)
        {
            Undo.RecordObject(graph, label);
            change();
            EditorUtility.SetDirty(graph);
            if (data)
                Schedule();
            Repaint();
        }

        void Pump()
        {
            if (applyAt != 0 && EditorApplication.timeSinceStartup >= applyAt)
            {
                applyAt = 0;
                try
                {
                    new WorldPlan(graph);
                    FindHost();
                    host?.RefreshGraph();
                    message = "Graph valid";
                }
                catch (Exception e)
                {
                    message = e.Message;
                }

                Repaint();
            }

            if (bake != null)
            {
                if (bake.IsCompleted)
                {
                    try
                    {
                        bake.GetAwaiter().GetResult();
                        AssetDatabase.Refresh();
                        message = "World pack saved";
                    }
                    catch (OperationCanceledException)
                    {
                        message = "Bake cancelled";
                    }
                    catch (Exception e)
                    {
                        message = e.Message;
                    }

                    cancel.Dispose();
                    cancel = null;
                    bake = null;
                }

                Repaint();
            }
        }

        void StartBake()
        {
            try
            {
                var plan = new WorldPlan(graph);
                var tint = graph.foliage;
                string file = Path.Combine(Application.streamingAssetsPath, PageStore.DefaultPack), cache = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/PDG/v" + PdgVersion.Page));
                if (File.Exists(file) && !EditorUtility.DisplayDialog("PDG Bake", "Replace the current published world pack?", "Bake", "Cancel"))
                    return;
                if (plan.hasCopies) CopyPrefabPublisher.Publish(plan.prefab,plan.prefabGuid);
                cancel = new CancellationTokenSource();
                var token = cancel.Token;
                done = 0;
                total = plan.tiles * plan.tiles * 3;
                long quota = (host ? Math.Max(1, host.cacheMiB) : 1024) * 1048576L;
                bake = Task.Run(() => PageStore.Bake(plan, tint, file, cache, token, (n, t) => Volatile.Write(ref done, n), quota), token);
            }
            catch (Exception e)
            {
                message = e.Message;
            }
        }

        void Road(SceneView sv)
        {
            if (!graph || !host || host.bakedOnly || !graph.nodes.Any(n => n.op == Op.RoadMask))
                return;
            var a = new Vector3(graph.roadA.x, 0, graph.roadA.y);
            var b = new Vector3(graph.roadB.x, 0, graph.roadB.y);
            using (new Handles.DrawingScope(new Color(1, .65f, .12f)))
            {
                Handles.DrawDottedLine(a, b, 4);
                EditorGUI.BeginChangeCheck();
                a = Handles.PositionHandle(a, Quaternion.identity);
                b = Handles.PositionHandle(b, Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    Change("Move road", () =>
                    {
                        graph.roadA = new Vector2(a.x, a.z);
                        graph.roadB = new Vector2(b.x, b.z);
                    });
                }
            }
        }

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var g = (WorldGraph)EditorGUILayout.ObjectField(graph, typeof(WorldGraph), false, GUILayout.Width(170));
                if (g != graph)
                    Bind(g);

                if (GUILayout.Button("New graph", EditorStyles.toolbarButton))
                {
                    string f = EditorUtility.SaveFilePanelInProject("New PDG graph", "World", "asset", "");
                    if (!string.IsNullOrEmpty(f))
                    {
                        graph = CreateInstance<WorldGraph>();
                        graph.MakeExample();
                        AssetDatabase.CreateAsset(graph, f);
                        Bind(graph);
                    }
                }

                if (!graph)
                    return;
                if (GUILayout.Button("Frame all", EditorStyles.toolbarButton)) FrameCanvas();
                if (GUILayout.Button("Validate", EditorStyles.toolbarButton))
                    Schedule();
                if (bake == null)
                {
                    if (GUILayout.Button("Bake world", EditorStyles.toolbarButton))
                        StartBake();
                }
                else if (GUILayout.Button($"Cancel {Volatile.Read(ref done)}/{total}", EditorStyles.toolbarButton))
                    cancel.Cancel();
                GUILayout.FlexibleSpace();
                GUILayout.Label("v" + PdgVersion.Tool + "  /  schema " + graph.schema);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.HelpBox("Drag blank: box select   ·   Drag title: move selection   ·   Wheel: zoom   ·   MMB: pan   ·   RMB: menu", MessageType.None);
                    DrawCanvas();
                }

                using (new EditorGUILayout.VerticalScope(GUILayout.Width(255)))
                {
                    sideScroll = EditorGUILayout.BeginScrollView(sideScroll);
                    Panel();
                    EditorGUILayout.EndScrollView();
                }
            }

            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Info);
        }

        internal override UnityEngine.Object Asset => graph;
        internal override int SelectedIndex => graph.nodes.FindIndex(n => n.id == selected);
        internal override void SelectIndex(int i) { selected = i >= 0 ? graph.nodes[i].id : null; inspection = null; }
        static string Output(Op op)
        {
            switch (op)
            {
                case Op.TerrainOutput: case Op.ForestOutput: return null;
                case Op.VertexWrangle: return "Corners";
                case Op.Scatter: case Op.CopyToPoints: case Op.RoadMask: case Op.DensityWrangle: return "Points";
                default: return "Height";
            }
        }
        static string Input(Op op)
        {
            switch (op)
            {
                case Op.HeightField: return null;
                case Op.CopyToPoints: case Op.RoadMask: case Op.DensityWrangle: case Op.ForestOutput: return "Points";
                case Op.VertexWrangle: case Op.TerrainOutput: return "Height / Corners";
                default: return "Height";
            }
        }
        internal override void Describe(List<CanvasNode> view)
        {
            var ids = new Dictionary<string,int>();
            for (int i = 0; i < graph.nodes.Count; i++) ids[graph.nodes[i].id] = i;
            foreach (var n in graph.nodes)
            {
                string input = Input(n.op);
                view.Add(new CanvasNode { key = n, pos = n.position, title = n.op.ToString(), output = Output(n.op),
                    inputs = input == null ? Array.Empty<string>() : new[] {input},
                    sources = input == null ? Array.Empty<int>() : new[] { !string.IsNullOrEmpty(n.input) && ids.TryGetValue(n.input, out int i) ? i : -1 } });
            }
        }
        internal override bool Accepts(int dst, int slot, int src)
        {
            var input = Input(graph.nodes[dst].op); var output = Output(graph.nodes[src].op);
            return input != null && output != null && (input == output || input == "Height / Corners" && (output == "Height" || output == "Corners"));
        }
        internal override void SetInput(int dst,int slot,int src) => Change("Change world connection", () => graph.nodes[dst].input = src < 0 ? null : graph.nodes[src].id);
        internal override void DisconnectNode(int i,bool outputsOnly) => Change("Disconnect world node", () => {
            var node = graph.nodes[i];
            if (!outputsOnly) node.input = null;
            foreach (var n in graph.nodes) if (n.input == node.id) n.input = null;
        });
        internal override NodeClip CaptureNodes(int[] indices)
        {
            var a = indices.Select(i => graph.nodes[i]).ToArray();
            return new NodeClip(this,new NodeClip.Data { world=a },indices,a.Select(n=>n.position));
        }
        internal override object[] PasteNodes(NodeClip clip, Vector2 anchor)
        {
            var a = clip.Unpack().world; var ids = NodeClip.NewIds(a.Select(n=>n.id));
            Change("Paste world nodes", () => {
                foreach (var n in a) { n.id=ids[n.id]; n.input=NodeClip.Map(ids,n.input); n.position+=anchor-clip.origin;
                    if(n.op==Op.CopyToPoints) graph.schema=PdgVersion.Graph; graph.nodes.Add(n); }
            });
            return a;
        }
        internal override void DeleteNodes(int[] indices) => Change("Delete selected nodes", () => {
            var ids = new HashSet<string>(indices.Select(i => graph.nodes[i].id));
            graph.nodes.RemoveAll(n => ids.Contains(n.id));
            foreach (var n in graph.nodes) if (ids.Contains(n.input)) n.input = null;
            selected = null; inspection = null;
        });
        internal override void SetNodePosition(int i,Vector2 p) => graph.nodes[i].position = p;
        internal override void AddNodeCommands(Vector2 p, Action<string, Action> addCommand)
        {
            foreach (Op op in Enum.GetValues(typeof(Op)))
                addCommand("Add node/"+op,() => AddAt(op,p));
        }
        void AddAt(Op op, Vector2 p) => Change("Add world node", () => {
            if (op == Op.CopyToPoints) graph.schema = PdgVersion.Graph;
            var n = WorldNode.Create(op,p); graph.nodes.Add(n); selected = n.id; inspection = null;
        });

        internal void InsertCopy(WorldNode source) => Change("Insert CopyToPoints", () =>
        {
            var n = WorldNode.Create(Op.CopyToPoints,source.position + new Vector2(96,100));
            n.input = source.id;
            foreach (var dest in graph.nodes) if (dest.input == source.id) dest.input = n.id;
            graph.schema = PdgVersion.Graph; graph.nodes.Add(n); selected = n.id;
        });

        int inspectX, inspectZ;
        string inspection;
        // Inspect an intermediate node without editing the asset, touching disk or scheduling a preview.
        void Inspect(WorldNode node)
        {
            WorldGraph copy = Instantiate(graph);
            try
            {
                var forest = node.op == Op.CopyToPoints || node.op == Op.Scatter || node.op == Op.RoadMask || node.op == Op.DensityWrangle || node.op == Op.ForestOutput;
                var output = forest ? Op.ForestOutput : Op.TerrainOutput;
                if (node.op != output)
                    copy.nodes.Single(n => n.op == output).input = node.id;
                var page = new WorldPlan(copy).Generate(inspectX, inspectZ, forest ? Layer.Forest : Layer.Terrain);
                var lines = new System.Text.StringBuilder();
                lines.AppendLine($"{node.op}  [{inspectX}, {inspectZ}]");
                if (forest)
                {
                    lines.AppendLine($"{page.trees.Length} accepted instances: local XYZ / scale");
                    for (int k = 0; k < Math.Min(6, page.trees.Length); k++)
                        lines.AppendLine($"{k}: {page.trees[k]:F2}");
                }
                else
                {
                    lines.AppendLine("Corner -> point | height | UV");
                    for (int k = 0; k < 6; k++)
                    {
                        int id = WorldPlan.CornerPoint(k, page.n), i = id % (page.n + 1), j = id / (page.n + 1);
                        var uv = page.uv.Length == 0 ? new Vector2((float)i / page.n, (float)j / page.n) : page.uv[k];
                        lines.AppendLine($"{k} -> {id}  |  {page.height[(j + 1) * (page.n + 3) + i + 1]:F2}  |  {uv:F2}");
                    }
                }

                inspection = lines.ToString();
            }
            catch (Exception e)
            {
                inspection = e.Message;
            }
            finally
            {
                DestroyImmediate(copy);
            }
        }

        void Panel()
        {
            GUILayout.Label("WORLD", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            int seed = EditorGUILayout.IntField("Seed", graph.seed), tiles = EditorGUILayout.IntSlider("Tiles / axis", graph.tiles, 1, 128), size = EditorGUILayout.IntField("Tile metres", graph.tileSize), n = EditorGUILayout.IntSlider("Grid / tile", graph.resolution, 2, 64);
            if (EditorGUI.EndChangeCheck())
                Change("World settings", () =>
                {
                    graph.seed = seed;
                    graph.tiles = tiles;
                    graph.tileSize = Mathf.Clamp(size, 4, 512);
                    graph.resolution = n;
                });
            var geo = (GeometryGraph)EditorGUILayout.ObjectField("Geometry DAG", graph.geometry, typeof(GeometryGraph), false);
            if (geo != graph.geometry)
                Change("Change geometry graph", () => graph.geometry = geo);
            if (geo && GUILayout.Button("Edit geometry nodes"))
                GeometryCanvas.Open(geo);
            var color = EditorGUILayout.ColorField("Forest tint", graph.foliage);
            if (color != graph.foliage)
            {
                Change("Foliage tint", () => graph.foliage = color, false);
                host?.RefreshStyle();
            }

            GUILayout.Space(8);
            var node = graph.nodes.Find(s => s.id == selected);
            if (node != null)
            {
                GUILayout.Label(node.op.ToString(), EditorStyles.boldLabel);
                if (node.op == Op.HeightField || node.op == Op.Scatter || node.op == Op.RoadMask)
                {
                    float val = EditorGUILayout.FloatField(node.op == Op.Scatter ? "Candidates / axis" : node.op == Op.RoadMask ? "Clearance (m)" : "Amplitude", node.value);
                    if (val != node.value)
                        Change("Node parameter", () => node.value = val);
                }

                if (node.op == Op.PointWrangle || node.op == Op.VertexWrangle || node.op == Op.DensityWrangle)
                {
                    string e = EditorGUILayout.TextArea(node.expression, GUILayout.MinHeight(55));
                    if (e != node.expression)
                        Change("Wrangle code", () => node.expression = e);
                }

                if (node.op == Op.CopyToPoints)
                {
                    var prefab = (GameObject)EditorGUILayout.ObjectField("Prefab",node.prefab,typeof(GameObject),false);
                    if (prefab != node.prefab)
                    {
                        if (!prefab || (PrefabUtility.IsPartOfPrefabAsset(prefab) && AssetDatabase.IsMainAsset(prefab)))
                            Change("Set CopyToPoints prefab", () => { node.prefab = prefab; node.prefabGuid = prefab ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)) : null; });
                        else message = "Select the root Prefab or model asset in the Project window.";
                    }
                    bool fast = EditorGUILayout.Toggle("Mesh instances only",node.meshInstancesOnly);
                    if (fast != node.meshInstancesOnly) Change("Copy mode",() => node.meshInstancesOnly = fast);
                    EditorGUILayout.HelpBox(fast ? "BRG: one root mesh, one DOTS-compatible material; no components are instantiated." : "Copies the full prefab at surviving points. Start with low scatter density for complex objects.",MessageType.Info);
                }
                else if (Output(node.op) == "Points" && GUILayout.Button("Insert CopyToPoints after this node"))
                    InsertCopy(node);

                if (node.op == Op.CustomHeight)
                {
                    var ext = (HeightExtension)EditorGUILayout.ObjectField("Kernel", node.extension, typeof(HeightExtension), false);
                    if (ext != node.extension)
                        Change("Custom kernel", () => node.extension = ext);
                }

                EditorGUILayout.LabelField("Inspect one tile (snapshot)", EditorStyles.miniBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    inspectX = Mathf.Clamp(EditorGUILayout.IntField(inspectX), 0, graph.tiles - 1);
                    inspectZ = Mathf.Clamp(EditorGUILayout.IntField(inspectZ), 0, graph.tiles - 1);
                    if (GUILayout.Button("Inspect"))
                        Inspect(node);
                }

                if (!string.IsNullOrEmpty(inspection))
                    EditorGUILayout.HelpBox(inspection, MessageType.None);
                if (GUILayout.Button(SelectionCount > 1 ? $"Delete {SelectionCount} selected nodes" : "Delete selected"))
                    DeleteSelection();
            }

            add = (Op)EditorGUILayout.EnumPopup("New operator", add);
            if (GUILayout.Button("Add node")) AddAt(add,CanvasCenter);
            GUILayout.Space(10);
            GUILayout.Label("PREVIEW", EditorStyles.boldLabel);
            if (!host)
            {
                if (GUILayout.Button("Attach to active scene"))
                {
                    var o = new GameObject("PDG World");
                    Undo.RegisterCreatedObjectUndo(o, "Create PDG World");
                    host = Undo.AddComponent<WorldHost>(o);
                    host.graph = graph;
                    EditorUtility.SetDirty(host);
                    host.RefreshGraph();
                    Frame();
                }
            }
            else
            {
                if (GUILayout.Button("Frame sample"))
                    Frame();
                if (GUILayout.Button("Inspect host"))
                    Selection.activeObject = host;
                GUILayout.Label($"Revision {host.Revision}  ·  resident {host.Resident}\nIn flight {host.InFlight}  ·  obsolete {host.Discarded}\nGenerated {host.Generated}  ·  disk {host.Read}\nSubmitted {host.Submitted}  ·  {host.PayloadBytes / 1048576f:F1} MiB est.");
                if (host.Error != null)
                    EditorGUILayout.HelpBox(host.Error, MessageType.Error);
            }
        }

        void OnInspectorUpdate() => Repaint();
    }
}
