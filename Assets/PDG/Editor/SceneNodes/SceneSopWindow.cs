using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using PdgWorld.Sop;
using Object = UnityEngine.Object;

namespace PdgWorld.Editor
{
    public sealed partial class SceneSopWindow : GraphCanvasWindow
    {
        [SerializeField]
        SceneSopGraph graph;
        [SerializeField]
        SceneSopHost host;
        [SerializeField]
        string selected;
        [SerializeField] bool autoUpdate;
        readonly SopIssues bakeIssues=new SopIssues();
        readonly Dictionary<string,string> cardErrors=new Dictionary<string,string>();
        int diagnosticRevision;
        int graphRevision, hostRevision;
        double generateAt = -1;
        const double AutoUpdateDelay = .2;
        Vector2 side;
        string message;
        int previewIteration;
        [MenuItem("Tools/PDG/Scene SOP Graph")]
        static void ShowWindow() => Open(Selection.activeObject as SceneSopGraph);
        [UnityEditor.Callbacks.OnOpenAsset]
        static bool OnAsset(int id, int line)
        {
            if (!(EditorUtility.InstanceIDToObject(id)is SceneSopGraph g))
                return false;
            Open(g);
            return true;
        }

        public static void Open(SceneSopGraph g) => Open(g, null);

        internal static void OpenForHost(SceneSopHost source)
        {
            if (!source || !source.graph) return;
            // A prefab asset can open its graph, but must never become a scene generation target.
            Open(source.graph, EditorUtility.IsPersistent(source) ? null : source);
        }

        static void Open(SceneSopGraph g, SceneSopHost source)
        {
            var w = GetWindow<SceneSopWindow>("Scene SOP Graph");
            if (g)
                w.Bind(g, source);
            w.Show();
            w.Focus();
        }

        internal void Bind(SceneSopGraph g, SceneSopHost source = null)
        {
            SceneSopPreview.Stop(host);
            bakeIssues.Clear();cardErrors.Clear();
            paintNode = null;
            graph = g;
            BindDebug();
            selected = null;
            host = source && source.graph == g ? source : FindObjectsOfType<SceneSopHost>().FirstOrDefault(h => h.graph == g);
            message = null;
            ResetAutoUpdate();
            FrameCanvas();
        }

        void OnEnable()
        {
            wantsMouseMove = true;
            BindDebug();
            SceneView.duringSceneGui += DrawBoardDebug;
            SceneView.duringSceneGui += DrawBoardPaint;
            Undo.undoRedoPerformed += CanvasUndo;
            ResetAutoUpdate();
            EditorApplication.update += PumpAutoUpdate;
        }

        void OnDisable()
        {
            SceneSopPreview.Stop(host);
            SceneView.duringSceneGui -= DrawBoardDebug;
            SceneView.RepaintAll();
            SceneView.duringSceneGui -= DrawBoardPaint;
            Undo.undoRedoPerformed -= CanvasUndo;
            EditorApplication.update -= PumpAutoUpdate;
            generateAt = -1;
        }

        internal void SetAutoUpdate(bool enabled)
        {
            if (autoUpdate == enabled) return;
            autoUpdate = enabled;
            ResetAutoUpdate();
        }

        // Dirty revisions cover serialized fields, structural edits and Undo/Redo, including
        // edits through Unity's Inspector. Do not serialize/hash the graph on every repaint.
        static int Revision(Object obj) => obj ? EditorUtility.GetDirtyCount(obj) : 0;

        string activeStamp;
        // Only check dependencies on dirty revisions, never serialize the graph every editor tick.
        string ActiveStamp()
        {
            if(!graph)return null;
            var cook=new SopCook(graph,host);var seen=new HashSet<string>();var refs=new HashSet<string>();
            void Visit(string id){if(string.IsNullOrEmpty(id)||!seen.Add(id)||!cook.TryNode(id,out var n))return;
                if(n.ignored){Visit(cook.BypassSource(n)?.id);if(n.op==SopOp.ForEachEnd)refs.Add(n.beginId);return;}
                if(n.op==SopOp.ForEachEnd)Visit(n.beginId);
                if(n.op==SopOp.GetBlackboard && !string.IsNullOrEmpty(n.read.boardId) && cook.TryNode(n.read.boardId,out var board) && board.board!=null){
                    refs.Add(board.id);
                    void Layer(string lid){int slot=board.board.layers.FindIndex(l=>l.id==lid);if(slot>=0 && slot<board.inputs.Length)Visit(board.inputs[slot]);}
                    if(!board.ignored && board.board.updateMode==BoardUpdateMode.Live){Layer(n.read.layerId);if(n.read.additionalLayers!=null)foreach(var r in n.read.additionalLayers)Layer(r?.layerId);}}
                if(n.op!=SopOp.GlobalBlackboard || n.board.updateMode!=BoardUpdateMode.ManualBake)foreach(var src in n.inputs)Visit(src);
            }
            Visit(graph.output);if(SceneSopPreview.IsActive(host))Visit(host.preview);seen.UnionWith(refs);
            var stamp=new System.Text.StringBuilder(graph.output??"");using(var so=new SerializedObject(graph)){var nodes=so.FindProperty("nodes");
                for(int i=0;i<graph.nodes.Count;i++){var n=graph.nodes[i];if(!seen.Contains(n.id))continue;
                    stamp.Append('|').Append(n.id);if(!n.ignored)stamp.Append(nodes.GetArrayElementAtIndex(i).contentHash);else stamp.Append(" bypass:").Append(cook.BypassSource(n)?.id);}}
            return stamp.ToString();
        }
        void ResetAutoUpdate()
        {
            activeStamp=autoUpdate?ActiveStamp():null;
            graphRevision = Revision(graph);
            hostRevision = Revision(host);
            generateAt = -1;
        }

        void PumpAutoUpdate()
        {
            int revision=host?host.issues.Revision:0;
            if(revision!=diagnosticRevision){diagnosticRevision=revision;Repaint();}
            if (stroke && (!strokeView || focusedWindow!=strokeView)) {stroke=false; strokeView=null;}
            if (stroke || !autoUpdate || !graph || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            int g = Revision(graph), h = Revision(host);
            if (g != graphRevision || h != hostRevision)
            {
                var stamp=ActiveStamp();bool changed=stamp!=activeStamp || h!=hostRevision;
                graphRevision=g;hostRevision=h;activeStamp=stamp;
                if(changed)generateAt=EditorApplication.timeSinceStartup+AutoUpdateDelay;
            }
            if (generateAt < 0 || EditorApplication.timeSinceStartup < generateAt) return;
            if(SceneSopPreview.IsActive(host))
            {
                string id=host.preview;int? iteration=host.PreviewIterationIndex;
                Run(()=> {
                    if(!graph.nodes.Any(n=>n.id==id)){SceneSopPreview.Stop(host);return;}
                    if(!string.IsNullOrEmpty(graph.output))host.Generate();
                    SceneSopPreview.Show(host,iteration.HasValue?host.InspectIteration(id,iteration.Value):host.Inspect(id));
                });
                ResetAutoUpdate();Repaint();return;
            }
            if (string.IsNullOrEmpty(graph.output))
            {
                generateAt = -1;
                message = "autoUpdate: connect a SceneOutput to generate.";
                Repaint();
                return;
            }
            GenerateNow();
        }

        void GenerateNow()
        {
            Run(() => { EnsureHost(); host.Generate(); });
            // Consume the revision even on an incomplete wire. Retry on the next edit,
            // not on every editor tick. Generate preserves the last successful output.
            ResetAutoUpdate();
            Repaint();
        }

        internal void ClearOutput()
        {
            if (host) host.Clear();
            message = null;
            ResetAutoUpdate();
            SceneView.RepaintAll();
        }

        internal override float MinimumZoom => .04f;
        internal override Object Asset => graph;
        internal override int SelectedIndex => graph ? graph.nodes.FindIndex(n => n.id == selected) : -1;

        internal override void SelectIndex(int i)
        {
            selected = i < 0 ? null : graph.nodes[i].id;
            if (paintNode != selected) { paintNode = null; SceneView.RepaintAll(); }
        }

        internal override void SetNodePosition(int i, Vector2 p) => graph.nodes[i].position = p;
        internal override void ToggleNodeOption(int i)
        {
            var n = graph.nodes[i];
            if (n.op == SopOp.GlobalBlackboard) SetDebug(n.id,!debugIds.Contains(n.id));
            else if (n.op == SopOp.ForEachEnd) Edit("Toggle loop debug output",()=>n.debugMode=!n.debugMode);
            else if (n.op == SopOp.GetGeo) Edit("Toggle live world mesh", () => n.liveWorldMesh = !n.liveWorldMesh);
        }

        string WireError(SopNode n,Dictionary<string,int> ids)
        {
            bool any=false;
            for(int i=0;i<n.Ports;i++) {
                var id=i<n.inputs.Length?n.inputs[i]:null;
                if(string.IsNullOrEmpty(id)) {
                    if(n.OptionalInput(i))continue;
                    return "Connect " + n.PortName(i);
                }
                any=true;
                if(!ids.TryGetValue(id,out int source) || !n.Accepts(i,graph.nodes[source].Output)) return "Invalid input " + (i+1) + ": " + n.PortName(i);
            }
            return n.op==SopOp.Merge && !any ? "Connect at least one merge input" : null;
        }
        internal override void Describe(List<CanvasNode> list)
        {
            var ids = graph.nodes.Select((n, i) => (n.id, i)).ToDictionary(x => x.id, x => x.i);
            cardErrors.Clear();
            bool hasLoops=graph.nodes.Any(n=>n.op==SopOp.ForEachBegin);
            foreach (var n in graph.nodes)
            {
                var visible = VisibleInputs(n);
                string issue=n.ignored?null:WireError(n,ids)??(host?host.issues.For(graph,n.id):null)??bakeIssues.For(graph,n.id);
                if(issue!=null)cardErrors[n.id]=issue;
                list.Add(new CanvasNode { ignored=n.ignored,error=issue,key = n, pos = n.position, title = n.label, output = n.op==SopOp.GetAssets && n.prefabSet?.pickOncePerCook==false ? "Weighted prototypes" : n.Output.ToString(), actionLabel=n.op==SopOp.GlobalBlackboard ? "Bake" : null, toggleLabel = n.op == SopOp.GetGeo ? "Live World Mesh" : n.op == SopOp.GlobalBlackboard ? "Debug" : n.op == SopOp.ForEachEnd ? "Debug Mode" : null, toggleValue = n.op == SopOp.ForEachEnd ? n.debugMode : n.op == SopOp.GlobalBlackboard ? debugIds.Contains(n.id) : n.liveWorldMesh, inputs = Enumerable.Range(0, visible.Length).Select(n.PortName).ToArray(), sources = visible.Select(s => s != null && ids.TryGetValue(s, out int i) ? i : -1).ToArray() });
                if(hasLoops) DescribeCounters(list[list.Count-1],n,ids);
            }
        }

        // Project old (possibly sparse) Merge arrays into evaluation order, plus a spare socket.
        static string[] VisibleInputs(SopNode n)
        {
            if (n.op != SopOp.Merge)
            {
                if (n.inputs.Length == n.Ports) return n.inputs;
                var slots = new string[n.Ports]; // Older nodes may lack a newly added optional socket.
                Array.Copy(n.inputs, slots, Math.Min(slots.Length, n.inputs.Length));
                return slots;
            }
            var used = n.inputs.Where(s => !string.IsNullOrEmpty(s)).ToList();
            if (used.Count < n.Ports) used.Add(null);
            return used.ToArray();
        }

        static void StoreMergeInputs(SopNode n, string[] visible)
        {
            var slots = new string[n.Ports];
            int i = 0;
            foreach (var id in visible)
                if (!string.IsNullOrEmpty(id)) slots[i++] = id;
            n.inputs = slots;
        }

        void Edit(string name, Action change)
        {
            Undo.RecordObject(graph, name);
            change();
            EditorUtility.SetDirty(graph);
            Repaint();
        }

        internal override bool Accepts(int dst, int slot, int src) => graph.nodes[dst].Accepts(slot, graph.nodes[src].Output);
        internal override void SetInput(int dst, int slot, int src) => Edit("Wire SOP", () =>
        {
            var n = graph.nodes[dst];
            if(CounterIndex(n,slot,out int index)) { if(src<0) BindCounter(n,n.CounterInputs[index],null,LoopParameter.None); return; }
            var visible = VisibleInputs(n);
            visible[slot] = src < 0 ? null : graph.nodes[src].id;
            if (n.op == SopOp.Merge) StoreMergeInputs(n, visible); else n.inputs=visible;
        });
        internal override NodeClip CaptureNodes(int[] indices)
        {
            var selectedIds = new HashSet<string>(indices.Select(i=>graph.nodes[i].id));
            // Begin/End are one structural item, as in DeleteNodes.
            foreach (var end in graph.nodes.Where(n=>n.op==SopOp.ForEachEnd))
                if (selectedIds.Contains(end.id) || selectedIds.Contains(end.beginId)) { selectedIds.Add(end.id); selectedIds.Add(end.beginId); }
            var a=graph.nodes.Where(n=>selectedIds.Contains(n.id)).ToArray();
            return new NodeClip(this,new NodeClip.Data { sop=a, groups=graph.groups?.Where(g=>g.members.Count>0 && g.members.All(selectedIds.Contains)).ToArray() },indices,a.Select(n=>n.position),a.Select(n=>host ? host.Binding(n.id) : null).ToArray());
        }
        internal override object[] PasteNodes(NodeClip clip, Vector2 anchor)
        {
            var data=clip.Unpack(); var a=data.sop; var ids=NodeClip.NewIds(a.Select(n=>n.id));
            Edit("Paste SOP nodes", () => {
                for(int i=0;i<a.Length;i++)
                {
                    var n=a[i]; n.id=ids[n.id]; n.position+=anchor-clip.origin;
                    n.inputs=Array.ConvertAll(n.inputs ?? Array.Empty<string>(),id=>NodeClip.Map(ids,id));
                    n.beginId=NodeClip.Map(ids,n.beginId);
                    n.counterWires=Array.FindAll(n.counterWires ?? Array.Empty<CounterWire>(),w=>w!=null && NodeClip.Map(ids,w.beginId)!=null);
                    foreach(var w in n.counterWires) w.beginId=ids[w.beginId];
                    foreach(var alias in n.aliases ?? Array.Empty<LoopAlias>()) if(alias!=null) alias.beginId=NodeClip.Map(ids,alias.beginId);
                    if(n.read!=null) n.read.boardId=NodeClip.Map(ids,n.read.boardId) ?? (clip.source==graph ? n.read.boardId : null);
                    graph.nodes.Add(n);
                    var go=clip.bindings[i];
                    if(host && go && go.scene==host.gameObject.scene) { Undo.RecordObject(host,"Paste SOP bindings"); host.Bind(n.id,go); EditorUtility.SetDirty(host); }
                }
                foreach(var group in data.groups ?? Array.Empty<SopNodeGroup>()) {
                    group.members=group.members.ConvertAll(id=>ids[id]);
                    (graph.groups ?? (graph.groups=new List<SopNodeGroup>())).Add(group);
                }
            });
            return a;
        }
        internal override void DeleteNodes(int[] indices) => Edit("Delete SOP nodes", () =>
        {
            var ids = new HashSet<string>(indices.Select(i => graph.nodes[i].id));
            // Treat the pair as one structural item for delete/undo, without deleting the body.
            foreach (var end in graph.nodes.Where(n => n.op == SopOp.ForEachEnd))
                if (ids.Contains(end.id) || ids.Contains(end.beginId)) { ids.Add(end.id); ids.Add(end.beginId); }
            ids.Remove(null);
            graph.nodes.RemoveAll(n => ids.Contains(n.id));
            RemoveGroupMembers(ids);
            foreach (var n in graph.nodes)
                for (int i = 0; i < n.inputs.Length; i++)
                    if (ids.Contains(n.inputs[i]))
                        n.inputs[i] = null;
            foreach(var n in graph.nodes) if(n.counterWires?.Length>0) n.counterWires=Array.FindAll(n.counterWires,w=>w!=null && !ids.Contains(w.beginId));
            if (ids.Contains(graph.output))
                graph.output = null;
            selected = null;
        });
        internal override void DisconnectNode(int i, bool outputsOnly) => Edit("Disconnect SOP", () =>
        {
            var n = graph.nodes[i];
            foreach(var m in graph.nodes) if(m.counterWires?.Length>0) m.counterWires=Array.FindAll(m.counterWires,w=>w!=null && (outputsOnly || m!=n) && w.beginId!=n.id);
            foreach (var m in graph.nodes)
                for (int j = 0; j < m.inputs.Length; j++)
                    if ((!outputsOnly && m == n) || m.inputs[j] == n.id)
                        m.inputs[j] = null;
        });
        internal override void NodeContext(int index,Action<string,Action> add)
        {
            var node=graph.nodes[index];add(node.ignored?"Restore node (取消忽略)":"Ignore node (忽略节点)",()=>Edit("Toggle SOP bypass",()=>{
                bool ignore=!node.ignored;node.ignored=ignore;
                if(node.op==SopOp.ForEachEnd || node.op==SopOp.ForEachBegin){string begin=node.op==SopOp.ForEachEnd?node.beginId:node.id;
                    foreach(var n in graph.nodes)if(n.id==begin || n.op==SopOp.ForEachEnd && n.beginId==begin)n.ignored=ignore;}
                SceneView.RepaintAll();}));
        }
        internal override void AddNodeCommands(Vector2 p, Action<string, Action> add)
        {
            add("Create SOP/Loop/For Each Piece", () => Edit("Create For Each Piece", () => selected = graph.AddLoop(p, out _).id));
            foreach (SopOp op in Enum.GetValues(typeof(SopOp)))
                if (op != SopOp.ForEachBegin && op != SopOp.ForEachEnd) add(SopCreateMenu.Path(op), () => Edit("Create SOP", () => selected = graph.Add(op, op.ToString(), p).id));
        }

        internal override void WireDroppedOnCanvas(int node, int port, Vector2 position, Rect anchor)
        {
            var origin = graph.nodes[node];
            if(port < -2 || CounterIndex(origin,port,out _)) { CounterPopup(origin,port,position,anchor); return; }
            var owner = graph;
            string previous = port < 0 ? null : VisibleInputs(origin)[port];
            var popup = new SopCreatePopup(SopWireChoice.For(origin, port), choice =>
            {
                if (!this || !owner || graph != owner) return;
                var current = graph.nodes.Find(n => n.id == origin.id);
                if (current == null) return;
                var visible = VisibleInputs(current);
                if (port >= 0 && (port >= visible.Length || visible[port] != previous)) return;
                if (!choice.CanConnect(current, port)) return;
                Edit("Create and connect SOP", () =>
                {
                    var added = choice.op == SopOp.ForEachBegin ? graph.AddLoop(position, out _) : graph.Add(choice.op, choice.NodeLabel, position);
                    var outgoing = choice.op == SopOp.ForEachBegin ? graph.nodes.Last() : added;
                    added.merge = choice.merge;
                    added.shape = choice.shape;
                    if (port < 0) added.inputs[choice.input] = current.id;
                    else
                    {
                        visible[port] = outgoing.id;
                        if (current.op == SopOp.Merge) StoreMergeInputs(current, visible); else current.inputs=visible;
                    }
                    selected = added.id;
                });
            });
            PopupWindow.Show(anchor, popup);
        }

        void EnsureHost()
        {
            if (host && host.graph == graph)
                return;
            host = FindObjectsOfType<SceneSopHost>().FirstOrDefault(h => h.graph == graph);
            if (!host)
            {
                var go = new GameObject("Scene SOP • " + graph.name);
                Undo.RegisterCreatedObjectUndo(go, "Create SOP host");
                host = Undo.AddComponent<SceneSopHost>(go);
                host.graph = graph;
                EditorUtility.SetDirty(host);
            }
        }

        void SetScene(SopNode node, GameObject go)
        {
            EnsureHost();
            Undo.RecordObject(host, "Bind scene geometry");
            host.Bind(node.id, go);
            EditorUtility.SetDirty(host);
            EditorSceneManager.MarkSceneDirty(host.gameObject.scene);
        }

        internal override bool AssetDrop(Vector2 p, bool perform)
        {
            var objs = DragAndDrop.objectReferences.Where(x => x is Mesh || x is GameObject || IsProjectFolder(x)).ToArray();
            if (objs.Length == 0)
                return false;
            if (perform)
                Edit("Drop SOP sources", () =>
                {
                    bool group = objs.Any(IsProjectFolder) || objs.Count(IsPrefabFile) > 1;
                    if (group)
                    {
                        var paths = new SortedSet<string>(StringComparer.Ordinal);
                        foreach (var obj in objs)
                        {
                            var path = AssetDatabase.GetAssetPath(obj);
                            if (IsProjectFolder(obj))
                            {
                                foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { path }))
                                {
                                    string child = AssetDatabase.GUIDToAssetPath(guid);
                                    if (IsPrefabPath(child)) paths.Add(child);
                                }
                            }
                            else if (IsPrefabFile(obj)) paths.Add(path);
                        }
                        var set = graph.Add(SopOp.GetAssets, "GetAssets", p);
                        foreach (string path in paths)
                        {
                            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                            if (prefab) set.prefabSet.entries.Add(new WeightedPrefab { prefab = prefab });
                        }
                        selected = set.id;
                        p.y += 90;
                    }
                    foreach (var obj in objs)
                    {
                        if (group && (IsProjectFolder(obj) || IsPrefabFile(obj))) continue;
                        bool scene = obj is GameObject && !EditorUtility.IsPersistent(obj);
                        var n = graph.Add(scene ? SopOp.GetGeo : SopOp.GetAsset, obj.name, p);
                        if (scene)
                            SetScene(n, (GameObject)obj);
                        else
                            n.asset = obj;
                        selected = n.id;
                        p.y += 90;
                    }
                });
            return true;
        }

        void Run(Action action)
        {
            try
            {
                action();
                message = null;
                SceneView.RepaintAll();
            }
            catch (Exception e)
            {
                message = e.Message;
            }
        }

        internal Vector2 FxWindowOrigin { get; private set; }
        void OnGUI()
        {
            if(Event.current.type==EventType.Repaint)FxWindowOrigin=GUIUtility.GUIToScreenPoint(Vector2.zero);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var g = (SceneSopGraph)EditorGUILayout.ObjectField(graph, typeof(SceneSopGraph), false, GUILayout.Width(160));
                if (g != graph)
                    Bind(g);
                if (GUILayout.Button("New", EditorStyles.toolbarButton))
                {
                    var path = EditorUtility.SaveFilePanelInProject("Scene SOP Graph", "Scene Graph", "asset", "");
                    if (path.Length > 0)
                    {
                        var fresh = CreateInstance<SceneSopGraph>();
                        AssetDatabase.CreateAsset(fresh, path);
                        Bind(fresh);
                    }
                }

                if (graph)
                {
                    if (GUILayout.Button("Frame all", EditorStyles.toolbarButton))
                        FrameCanvas();
                    if (GUILayout.Button("Find node", EditorStyles.toolbarDropDown))
                    {
                        var menu = new GenericMenu();
                        foreach (var entry in graph.nodes.OrderBy(n => n.op).ThenBy(n => n.label))
                            menu.AddItem(new GUIContent(entry.op + "/" + entry.label), selected == entry.id, () => { selected = entry.id; FrameSelectionNextDraw(); });
                        menu.ShowAsContext();
                    }
                    GroupToolbar();
                    if (GUILayout.Button("Generate / Update", EditorStyles.toolbarButton))
                        GenerateNow();
                    SetAutoUpdate(GUILayout.Toggle(autoUpdate, new GUIContent("autoUpdate", "Generate after node or parameter edits"), EditorStyles.toolbarButton));
                    if(SceneSopPreview.IsActive(host) && GUILayout.Button("Exit Preview",EditorStyles.toolbarButton)) SceneSopPreview.Stop(host);
                    if (GUILayout.Button("Clear", EditorStyles.toolbarButton))
                        ClearOutput();
                }

                GUILayout.FlexibleSpace();
                GUILayout.Label("PDG " + PdgVersion.Tool);
            }

            if (!graph)
            {
                EditorGUILayout.HelpBox("Create or select a Scene SOP Graph. Right-click to add nodes; drop Project assets or Hierarchy geometry on the canvas.", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawCanvas();
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(280)))
                {
                    side = EditorGUILayout.BeginScrollView(side);
                    Panel();
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        void Panel()
        {
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, MessageType.Warning);
            var current = (SceneSopHost)EditorGUILayout.ObjectField("Scene host", host, typeof(SceneSopHost), true);
            if (current != host)
            {
                if (!current || current.graph == graph)
                {
                    bakeIssues.Clear();
                    host = current;
                    ResetAutoUpdate();
                }
                else
                    message = "Host uses a different graph";
            }

            if (host && !string.IsNullOrEmpty(host.error) && host.error != message)
                EditorGUILayout.HelpBox(host.error, MessageType.Warning);
            int i = SelectedIndex;
            if (i < 0)
                return;
            var n = graph.nodes[i];
            GroupPanel(n);
            GUILayout.Label(n.op.ToString(), EditorStyles.boldLabel);
            if(cardErrors.TryGetValue(n.id,out string issue))EditorGUILayout.HelpBox(issue,MessageType.Error);
            var so = new SerializedObject(graph);
            var node = so.FindProperty("nodes").GetArrayElementAtIndex(i);
            void Fields(params string[] names)
            {
                foreach (var name in names)
                    EditorGUILayout.PropertyField(node.FindPropertyRelative(name), true);
            }

            Fields("label");
            switch (n.op)
            {
                case SopOp.GlobalBlackboard: DrawBoardGrid(n,so,node.FindPropertyRelative("board")); break;
                case SopOp.SetLayerBlackboard: DrawBoardBrush(n,node.FindPropertyRelative("paint")); break;
                case SopOp.SetLayerFromGeometryBlackboard:
                    Field(node.FindPropertyRelative("meshLayer"),"dictionaryKey");
                    EditorGUILayout.HelpBox("Geometry / scene → layer. Projects mesh triangles from world +Y onto the receiving GlobalBlackboard XZ grid. In Manual Bake, click Bake Layer to publish changes.",MessageType.None);
                    break;
                case SopOp.SetLayerFromMeshBlackBoard:
                {
                    var bound=host?host.Binding(n.id):null;
                    var parent=(GameObject)EditorGUILayout.ObjectField("Hierarchy Parent",bound,typeof(GameObject),true);
                    var pick=Selection.activeGameObject;
                    using(new EditorGUI.DisabledScope(!pick || !pick.scene.IsValid()))
                        if(GUILayout.Button("Use Selected Parent")) parent=pick;
                    if(parent!=bound && (!parent || parent.scene.IsValid()))
                    {
                        EnsureHost();
                        if(!parent || parent.scene==host.gameObject.scene) SetScene(n,parent);
                        else message="Choose a parent in the same scene as the Scene SOP Host.";
                    }
                    var settings=node.FindPropertyRelative("meshLayer");
                    Field(settings,"includeInactive"); Field(settings,"dictionaryKey");
                    EditorGUILayout.HelpBox("Connect to a GlobalBlackboard layer. Covered XZ cells read true (Dictionary: key = true). In Manual Bake, bake that layer after moving or changing meshes.",MessageType.None);
                    break;
                }
                case SopOp.TextureBlackboard: DrawBoardTexture(node.FindPropertyRelative("image")); break;
                case SopOp.GetBlackboard: DrawBoardRead(node.FindPropertyRelative("read")); break;
                case SopOp.GetAssets:
                    var set=node.FindPropertyRelative("prefabSet");Field(set,"pickOncePerCook");
                    if(!set.FindPropertyRelative("pickOncePerCook").boolValue)EditorGUILayout.HelpBox("Connect to CopyToPoints In1. Each target point picks from this pool using the weights below.",MessageType.None);
                    DrawPrefabSet(set.FindPropertyRelative("entries"), n.id);
                    Fields("seed", "includeChildren");
                    break;
                case SopOp.GetAsset:
                    Fields("asset", "includeChildren");
                    break;
                case SopOp.GetGeo:
                    var was = host ? host.Binding(n.id) : null;
                    var go = (GameObject)EditorGUILayout.ObjectField("Scene object", was, typeof(GameObject), true);
                    if (go != was && (!go || go.scene.IsValid()))
                        SetScene(n, go);
                    Fields("includeChildren", "liveWorldMesh");
                    break;
                case SopOp.Primitive:
                    Fields("shape", "scale", "translate", "rotation", "color");
                    if (n.shape == Shape.Grid)
                        Fields("rows", "columns");
                    if (n.shape == Shape.Tube)
                        Fields("radius", "topRadius", "segments");
                    if (n.shape == Shape.Sphere)
                        Fields("rows", "segments");
                    break;
                case SopOp.SplitFaces:
                    EditorGUILayout.HelpBox("One piece per authored face. Imported triangles without face IDs stay triangles.", MessageType.Info); break;
                case SopOp.ExplodedView: Fields("strength"); break;
                case SopOp.Connectivity: Fields("classStart", "classStep"); break;
                case SopOp.ForEachBegin: Fields("loopMode"); break;
                case SopOp.ForEachEnd:
                    Fields("debugMode");
                    if(n.debugMode) { Fields("debugIteration"); EditorGUILayout.HelpBox("Generate / Update sends only this zero-based iteration downstream.",MessageType.Warning); }
                    var partner = graph.nodes.Find(x => x.id == n.beginId);
                    GUILayout.Label("Begin: " + (partner?.label ?? "Missing - recreate the loop pair"));
                    previewIteration = Mathf.Max(0, EditorGUILayout.IntField("Preview Iteration", previewIteration));
                    if (GUILayout.Button("Preview This Iteration")) Run(() =>
                    {
                        EnsureHost(); SceneSopPreview.Show(host, host.InspectIteration(n.id, previewIteration));
                    });
                    break;
                case SopOp.Transform:
                    bool wired = n.counterWires?.Any(w=>w!=null && w.input==CounterInput.Translate)==true;
                    if (!wired) Fields("translateBinding"); else EditorGUILayout.LabelField("Translation driven by Begin counter wire");
                    if (wired || n.translateBinding != LoopParameter.None) Fields("bindingMultiplier");
                    DrawTransformFx(n,node);
                    break;
                case SopOp.Merge:
                    Fields("merge");
                    var visible = VisibleInputs(n);
                    for (int j = 0; j < visible.Length; j++)
                    {
                        var src = graph.nodes.Find(x => x.id == visible[j]);
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label($"{j + 1}: " + (src == null ? "—" : src.label + " · " + src.Output));
                            int k = j;
                            void Swap(int l) => Edit("Reorder merge", () =>
                            {
                                var tmp = visible[k];
                                visible[k] = visible[l];
                                visible[l] = tmp;
                                StoreMergeInputs(n, visible);
                            });
                            if (j > 0 && visible[j] != null && GUILayout.Button("↑", GUILayout.Width(23)))
                                Swap(j - 1);
                            if (j + 1 < visible.Length && visible[j + 1] != null && GUILayout.Button("↓", GUILayout.Width(23)))
                                Swap(j + 1);
                        }

                        if (src != null && host && host.last != null && host.last.results.TryGetValue(src.id, out var val))
                            GUILayout.Label(val.Summary, EditorStyles.wordWrappedMiniLabel);
                    }

                    break;
                case SopOp.AssignPiece:
                case SopOp.CopyToPoints:
                    var provider=graph.nodes.Find(x=>x.id==n.inputs.ElementAtOrDefault(1));
                    bool fromPool=provider?.op==SopOp.GetAssets && provider.prefabSet?.pickOncePerCook==false;
                    if(fromPool)Fields("overridePoolChoice");
                    if(!fromPool || node.FindPropertyRelative("overridePoolChoice").boolValue){Fields("choice");if(n.choice==PieceMode.Weighted)Fields("weights");}
                    else EditorGUILayout.HelpBox("Per-point selection uses the weights on GetAssets.",MessageType.None);
                    Fields("seed");
                    if (n.op == SopOp.CopyToPoints)
                        RandomFields();
                    break;
                case SopOp.Voronoi:
                    Fields("grayMode", "grayResolution", "grayManualBounds");
                    if(n.grayManualBounds) Fields("grayOriginXZ","graySizeXZ"); else Fields("grayPadding");
                    if(n.grayMode==VoronoiGrayMode.CellValue) Fields("seed"); else Fields("grayDistance");
                    Fields("invert");
                    EditorGUILayout.HelpBox("World XZ. Connect Points to Voronoi; connect GrayTex to a second Scatter's In2. Black = no points, white = full density. Outside the image is black.", MessageType.None);
                    break;
                case SopOp.ScatterBlackboard:
                    Fields("boardScatterMode");
                    if ((BoardScatterMode)node.FindPropertyRelative("boardScatterMode").intValue == BoardScatterMode.OuterBand) Fields("outwardCells");
                    Fields("densityMode"); Fields(n.densityMode ? "density" : "count", "seed", "relax");
                    EditorGUILayout.HelpBox("In0 · Use Layer: connect GetBlackboard to define the scatter area. In1 · World Mask (optional): connect another GetBlackboard to exclude matching world XZ positions after edge / outer band selection.", MessageType.None);
                    break;
                case SopOp.ScatterSurface:
                    Fields("densityMode");
                    Fields(n.densityMode ? "density" : "count", "seed", "relax", "useCluster");
                    break;
                case SopOp.ClusterPoints:
                    Fields("count", "iterations", "seed");
                    break;
                case SopOp.PointAttributes:
                    Fields("seed", "projectY");
                    if (n.projectY)
                        Fields("translate");
                    Fields("writeColor");
                    if (n.writeColor)
                        Fields("color");
                    Fields("writeRotation");
                    if (n.writeRotation) Fields("rotation");
                    Fields("writeScale");
                    if (n.writeScale) Fields("scale");
                    RandomFields();
                    break;
                case SopOp.FilterByDistance:
                case SopOp.DeleteNearVertices:
                    Fields("radius");
                    break;
                case SopOp.FilterByAttribute:
                    Fields("filterAttribute", "comparison");
                    var attr = (PointFilterAttribute)node.FindPropertyRelative("filterAttribute").intValue;
                    if (attr == PointFilterAttribute.VertexColor) Fields("compareColor");
                    else if (PointFilter.IsVector(attr)) Fields("compareVector");
                    else Fields("threshold");
                    if (PointFilter.IsVector(attr))
                        EditorGUILayout.HelpBox("Compare each channel. All must pass, except Not Equal: any differing channel passes.", MessageType.None);
                    break;
                case SopOp.PointReplicate:
                    Fields("count", "distribution", "scale", "retainParents", "seed");
                    if (!string.IsNullOrEmpty(n.inputs.ElementAtOrDefault(1)))
                        EditorGUILayout.HelpBox("World mask tests each output position, including retained parents. Rejected points are not replaced.", MessageType.None);
                    break;
                case SopOp.ConnectNearest:
                    Fields("radius", "avoidMutual");
                    break;
                case SopOp.ResampleCurve:
                    Fields("length");
                    break;
                case SopOp.SweepRibbon:
                    Fields("length", "color");
                    break;
                case SopOp.NoiseOffset:
                    Fields("frequency", "strength", "seed");
                    break;
                case SopOp.SmoothCurve:
                    Fields("iterations", "strength");
                    break;
                case SopOp.ClipPlane:
                    Fields("normal", "planeOffset", "invert");
                    break;
                case SopOp.SceneOutput:
                    if (GUILayout.Button(graph.output == n.id ? "Active scene output" : "Use as scene output"))
                        Edit("Set output", () => graph.output = n.id);
                    break;
            }

            void RandomFields()
            {
                Fields("randomYaw");
                if (n.randomYaw)
                    Fields("yawRange");
                Fields("randomScale");
                if (n.randomScale)
                    Fields("scaleRange");
            }

            so.ApplyModifiedProperties();
            so.Dispose();
            if(n.Output==Kind.Points || n.op==SopOp.CopyToPoints && string.IsNullOrEmpty(n.inputs.ElementAtOrDefault(1)))
                SceneSopPreview.Diameter=EditorGUILayout.Slider(new GUIContent("Preview point size","Screen-space sphere diameter. Preview only; does not change scatter or instance scale."),SceneSopPreview.Diameter,SceneSopPreview.MinDiameter,SceneSopPreview.MaxDiameter);
            if (GUILayout.Button("Preview selected node"))
                Run(() =>
                {
                    EnsureHost();
                    SceneSopPreview.Show(host, host.Inspect(n.id));
                });
            if (host && host.preview == n.id && host.IterationPreview != null)
                EditorGUILayout.HelpBox(host.IterationPreview.Summary, MessageType.None);
            else if (host && host.last != null && host.last.results.TryGetValue(n.id, out var v))
                EditorGUILayout.HelpBox(v.Summary, MessageType.None);
        }
    }
}
