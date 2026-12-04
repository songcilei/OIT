using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld.Sop
{
    // Track only sources upstream of the published output (or explicitly inspected node).
    // Poll transforms/mesh metadata, never mesh vertex arrays. Keep scratch lists for steady-state use.
    internal sealed class LiveGeoWatch
    {
        struct State
        {
            public int id, mesh, vertices, submeshes, dirty;
            public uint revision;
            public Matrix4x4 matrix;
            public Bounds bounds;
            public bool Same(State b) => id == b.id && mesh == b.mesh && vertices == b.vertices &&
                submeshes == b.submeshes && dirty == b.dirty && revision == b.revision && matrix.Equals(b.matrix) && bounds.Equals(b.bounds);
        }
        readonly List<SopNode> inputs = new List<SopNode>();
        readonly List<MeshFilter> filters = new List<MeshFilter>();
        List<State> previous = new List<State>(), scratch = new List<State>();
        SceneSopGraph graph;
        // Keep changes latched even when subsequent samples compare equal. A new cook/clear
        // establishes a new baseline and cancels any outstanding refresh for this watch.
        public bool Pending { get; private set; }
        public bool Observe(SceneSopHost host, uint revision)
        {
            bool changed = Poll(host, revision);
            Pending |= changed;
            return changed;
        }
        public void Consume() => Pending = false;
        public bool Armed => inputs.Count != 0;
        internal static bool IsSopOutput(MeshFilter f) => f.GetComponentInParent<SceneSopOutputMarker>(true) != null;
        public void Clear() { Pending = false; graph = null; inputs.Clear(); previous.Clear(); scratch.Clear(); filters.Clear(); }

        public void Track(SceneSopHost host, SopCook cook, string root, uint revision)
        {
            Clear(); graph = host.graph;
            var visited = new HashSet<string>();
            void Visit(string id)
            {
                if (string.IsNullOrEmpty(id) || !visited.Add(id) || !cook.TryNode(id, out var n)) return;
                if(n.ignored){Visit(cook.BypassSource(n)?.id);return;}
                if (n.op == SopOp.GetGeo) inputs.Add(n);
                if (n.op == SopOp.ForEachEnd) Visit(n.beginId); // Body may consume only counters, not Begin geometry.
                if(n.op==SopOp.GetBlackboard)foreach(var layer in cook.LiveLayerInputs(n))Visit(layer.id);
                if(n.op==SopOp.GlobalBlackboard && n.board.updateMode==BoardUpdateMode.ManualBake)return;
                foreach (var src in n.inputs) Visit(src);
            }
            Visit(root); Poll(host,revision);
        }

        bool Poll(SceneSopHost host, uint revision)
        {
            if (!Armed) return false;
            if (host.graph != graph) { Clear(); return false; }
            scratch.Clear();
            foreach (var n in inputs)
            {
                if (n.ignored || !n.liveWorldMesh) continue;
                var source = host.Binding(n.id);
                scratch.Add(new State { id = source ? source.GetInstanceID() : 0, matrix = host.transform.worldToLocalMatrix, revision = revision });
                if (!source) continue;
                if (n.includeChildren) source.GetComponentsInChildren(true,filters); else source.GetComponents(filters);
                foreach (var f in filters)
                {
                    if (IsSopOutput(f)) continue;
                    var m = f.sharedMesh;
                    var s = new State { id = f.GetInstanceID(), matrix = f.transform.localToWorldMatrix };
                    if (m)
                    {
                        s.mesh=m.GetInstanceID(); s.vertices=m.vertexCount; s.submeshes=m.subMeshCount; s.bounds=m.bounds;
#if UNITY_EDITOR
                        s.dirty = UnityEditor.EditorUtility.GetDirtyCount(m);
#endif
                    }
                    scratch.Add(s);
                }
                filters.Clear();
            }
            bool different = previous.Count != scratch.Count;
            for (int i=0; !different && i<previous.Count; i++) different = !previous[i].Same(scratch[i]);
            var temp=previous; previous=scratch; scratch=temp;
            return different;
        }
    }
#if UNITY_EDITOR
    // A stationary mouse midway through a Scene handle drag is not the end of the edit.
    // Observe (never consume) raw events, including MouseUp used by Unity's transform tools.
    [UnityEditor.InitializeOnLoad]
    internal static class LiveGeoSceneGesture
    {
        static UnityEditor.SceneView heldView;
        static LiveGeoSceneGesture() { UnityEditor.SceneView.beforeSceneGui += OnSceneGUI; }
        internal static bool Active => heldView && heldView == UnityEditor.EditorWindow.focusedWindow;
        static void OnSceneGUI(UnityEditor.SceneView view)
        {
            var e = Event.current;
            if (e.rawType == EventType.MouseDown && e.button == 0 && !e.alt) heldView = view;
            else if (view == heldView && ((e.rawType == EventType.MouseUp && e.button == 0) ||
                e.rawType == EventType.Ignore || e.rawType == EventType.MouseMove ||
                (e.rawType == EventType.KeyDown && e.keyCode == KeyCode.Escape))) heldView = null;
        }
    }
#endif

}
