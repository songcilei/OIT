using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    public sealed class GeometryCanvas : GraphCanvasWindow
    {
        [SerializeField] GeometryGraph graph;
        Vector2 side;
        GeometryGraphInspector inspector;
        [MenuItem("Tools/PDG/Geometry Graph")]
        static void ShowCanvas() => Open(Selection.activeObject as GeometryGraph);
        [UnityEditor.Callbacks.OnOpenAsset]
        static bool OnAsset(int id, int line)
        {
            if (!(EditorUtility.InstanceIDToObject(id) is GeometryGraph g)) return false;
            Open(g); return true;
        }
        public static void Open(GeometryGraph g)
        {
            var w = GetWindow<GeometryCanvas>("Geometry DAG");
            if (g && (w.graph != g || !w.inspector)) w.Bind(g);
            w.Show();
        }
        internal void Bind(GeometryGraph g)
        {
            if (inspector) DestroyImmediate(inspector);
            graph = g;
            inspector = g ? UnityEditor.Editor.CreateEditor(g) as GeometryGraphInspector : null;
        }
        void OnEnable() { wantsMouseMove = true; Undo.undoRedoPerformed += CanvasUndo; }
        void OnDisable()
        {
            Undo.undoRedoPerformed -= CanvasUndo;
            if (inspector) DestroyImmediate(inspector);
        }
        internal override UnityEngine.Object Asset => graph;
        internal override int SelectedIndex => inspector.selected;
        internal override void SelectIndex(int i) => inspector.SelectNode(i);
        internal static Vector2 DefaultPosition(int i) => new Vector2(24+(i%4)*205,35+(i/4)*158);
        internal override void Describe(List<CanvasNode> view)
        {
            for (int i = 0; i < graph.nodes.Count; i++)
            {
                var n = graph.nodes[i];
                var types = GeometryGraphInspector.Ports(n);
                var names = new string[Math.Max(n.inputs.Length, types.Length)];
                for (int j = 0; j < names.Length; j++) names[j] = j < types.Length ? types[j].ToString() : "(obsolete)";
                view.Add(new CanvasNode { key = n, pos = n.placed ? n.position : DefaultPosition(i),
                    title = "#"+i+"  "+n.op, output = GeometryGraphInspector.TypeOf(n,0)?.ToString(), inputs = names, sources = n.inputs });
            }
        }
        internal override bool Accepts(int dst, int slot, int src)
        {
            var ports = GeometryGraphInspector.Ports(graph.nodes[dst]);
            return slot < ports.Length && GeometryGraphInspector.TypeOf(graph.nodes[src],0) == ports[slot];
        }
        internal override void SetInput(int dst, int slot, int src)
        {
            var n = graph.nodes[dst];
            if (slot < n.inputs.Length && n.inputs[slot] == src) return;
            inspector.Modify("Change geometry connection", () => {
                if (slot >= n.inputs.Length)
                {
                    int old = n.inputs.Length;
                    Array.Resize(ref n.inputs,GeometryGraphInspector.Ports(n).Length);
                    for (int j = old; j < n.inputs.Length; j++) n.inputs[j] = -1;
                }
                n.inputs[slot] = src;
            });
        }
        internal override void DisconnectNode(int i, bool outputsOnly) => inspector.Modify("Disconnect geometry node", () => {
            for (int k = 0; k < graph.nodes.Count; k++)
            {
                var inputs = graph.nodes[k].inputs;
                for (int j = 0; j < inputs.Length; j++) if ((!outputsOnly && k == i) || inputs[j] == i) inputs[j] = -1;
            }
        });
        internal override void SetNodePosition(int i, Vector2 p)
        {
            var n = graph.nodes[i]; n.placed = true; n.position = p;
        }
        internal override NodeClip CaptureNodes(int[] indices)
        {
            var a = indices.Select(i=>graph.nodes[i]).ToArray();
            return new NodeClip(this,new NodeClip.Data { geo=a },indices,indices.Select(i=>graph.nodes[i].placed ? graph.nodes[i].position : DefaultPosition(i)));
        }
        internal override object[] PasteNodes(NodeClip clip, Vector2 anchor)
        {
            var a=clip.Unpack().geo; var map=new Dictionary<int,int>();
            for(int i=0;i<a.Length;i++) map.Add(clip.indices[i],graph.nodes.Count+i);
            inspector.Modify("Paste geometry nodes", () => {
                for(int i=0;i<a.Length;i++) { var n=a[i]; n.position=(n.placed ? n.position : DefaultPosition(clip.indices[i]))+anchor-clip.origin;
                    n.placed=true; n.inputs=Array.ConvertAll(n.inputs,j=>map.TryGetValue(j,out var k)?k:-1); graph.nodes.Add(n); }
            });
            return a;
        }
        internal override void DeleteNodes(int[] indices) => inspector.DeleteNodes(indices);
        internal override void AddNodeCommands(Vector2 p, Action<string, Action> addCommand)
        {
            foreach (GeoOp op in Enum.GetValues(typeof(GeoOp)))
                addCommand("Add node/"+op,() => inspector.AddAt(op,p));
        }
        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var g = (GeometryGraph)EditorGUILayout.ObjectField(graph, typeof(GeometryGraph), false, GUILayout.Width(200));
                if (g != graph) Bind(g);
                if (GUILayout.Button("Frame all", EditorStyles.toolbarButton)) FrameCanvas();
                GUILayout.FlexibleSpace(); GUILayout.Label("PDG " + PdgVersion.Tool);
            }
            if (!graph)
            {
                EditorGUILayout.HelpBox("Select a GeometryGraph, or create Assets → Create → PDG → Road World Example.", MessageType.Info);
                return;
            }
            if (!inspector) Bind(graph);
            EditorGUILayout.HelpBox("Drag blank: box select   ·   Drag title: move selection   ·   Wheel: zoom   ·   MMB: pan   ·   RMB: menu",MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawCanvas();
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(290)))
                {
                    side = EditorGUILayout.BeginScrollView(side);
                    inspector.DrawInspector(SelectionCount, DeleteSelection);
                    EditorGUILayout.EndScrollView();
                }
            }
        }
    }
}
