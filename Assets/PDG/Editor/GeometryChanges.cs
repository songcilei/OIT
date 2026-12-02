using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    // Coalesce slider/handle drags and rebuild only hosts that use the changed graph (including nested assets).
    [InitializeOnLoad]
    internal static class GeometryChanges
    {
        static readonly HashSet<UnityEngine.Object> pending = new HashSet<UnityEngine.Object>();
        static double due;
        static bool all;
        static GeometryChanges()
        {
            EditorApplication.update += Pump;
            Undo.undoRedoPerformed += () =>
            {
                all = true;
                due = EditorApplication.timeSinceStartup + .22;
            };
        }

        internal static void Mark(UnityEngine.Object asset)
        {
            if (asset)
                pending.Add(asset);
            due = EditorApplication.timeSinceStartup + .22;
        }

        static bool Uses(GeometryGraph g, HashSet<GeometryGraph> seen)
        {
            if (!g || !seen.Add(g))
                return false;
            if (all || pending.Contains(g))
                return true;
            foreach (var n in g.nodes)
            {
                if (n.extension && pending.Contains(n.extension) || n.subgraph && Uses(n.subgraph, seen))
                    return true;
            }

            return false;
        }

        static void Pump()
        {
            if (due <= 0 || EditorApplication.timeSinceStartup < due)
                return;
            due = 0;
            foreach (var h in UnityEngine.Object.FindObjectsOfType<WorldHost>())
                if (!h.bakedOnly && h.graph && Uses(h.graph.geometry, new HashSet<GeometryGraph>()))
                    h.RefreshGraph();
            pending.Clear();
            all = false;
            SceneView.RepaintAll();
        }
    }

    [CustomEditor(typeof(GeometryOperator), true)]
    sealed class GeometryOperatorInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (DrawDefaultInspector())
                GeometryChanges.Mark(target);
        }
    }
}
