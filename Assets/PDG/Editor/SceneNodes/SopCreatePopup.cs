using System;
using System.Collections.Generic;
using System.Linq;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    internal static class SopCreateMenu
    {
        internal const string Blackboard = "Blackboard";
        internal static bool IsBlackboard(SopOp op) => op == SopOp.GlobalBlackboard || op == SopOp.TextureBlackboard ||
            op == SopOp.SetLayerFromGeometryBlackboard || op == SopOp.SetLayerFromMeshBlackBoard || op == SopOp.SetLayerBlackboard || op == SopOp.GetBlackboard || op == SopOp.FilterPointsByBlackboard || op == SopOp.ScatterBlackboard;
        internal static string Path(SopOp op) => "Create SOP/" + (IsBlackboard(op) ? Blackboard + "/" : "") + op;
    }

    // A menu item describes both the node preset and the exact socket it will wire.
    internal sealed class SopWireChoice
    {
        internal SopOp op;
        internal Shape shape;
        internal MergeMode merge;
        internal int input;
        internal string label, sourceId;
        internal string NodeLabel => op == SopOp.Primitive ? shape.ToString() : op.ToString();
        internal bool CanConnect(SopNode origin, int port)
        {
            var preset = new SopNode { op = op, merge = merge };
            return port < 0 ? preset.Accepts(input, origin.Output) : origin.Accepts(port, preset.Output);
        }

        internal static List<SopWireChoice> For(SopNode origin, int port)
        {
            var items = new List<SopWireChoice>();
            foreach (SopOp op in Enum.GetValues(typeof(SopOp)))
            {
                if (op == SopOp.ForEachEnd) continue; // Created as a paired block.
                if (port >= 0 && op == SopOp.SceneOutput) continue; // Terminal, not an upstream source.
                int variants = op == SopOp.Primitive ? Enum.GetValues(typeof(Shape)).Length :
                    op == SopOp.Merge ? Enum.GetValues(typeof(MergeMode)).Length : 1;
                for (int variant = 0; variant < variants; variant++)
                {
                    var n = new SopNode { op = op };
                    string name = op == SopOp.ForEachBegin ? "Loop / For Each Piece (ForEach)" : op.ToString();
                    if (op == SopOp.Primitive) { n.shape = (Shape)variant; name += " / " + n.shape; }
                    if (op == SopOp.Merge) { n.merge = (MergeMode)variant; name += " / " + n.merge; }
                    int sockets = port >= 0 || op == SopOp.Merge ? 1 : n.Ports;
                    for (int i = 0; i < sockets; i++)
                    {
                        if (port < 0 ? !n.Accepts(i, origin.Output) : !origin.Accepts(port, n.Output)) continue;
                        string suffix = port < 0 && n.Ports > 1 && op != SopOp.Merge ? "  ·  IN " + i + " " + n.PortName(i) : "";
                        items.Add(new SopWireChoice { op = op, shape = n.shape, merge = n.merge, input = i, label = name + suffix });
                    }
                }
            }
            return items.OrderBy(x => SopCreateMenu.IsBlackboard(x.op)).ThenBy(x => x.label, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    internal sealed class SopCreatePopup : PopupWindowContent
    {
        readonly List<SopWireChoice> choices;
        readonly Action<SopWireChoice> commit;
        List<SopWireChoice> matches;
        string query = "";
        bool focus = true;
        int active, blackboardStart;
        Vector2 scroll;
        const float Row = 22;
        internal SopCreatePopup(List<SopWireChoice> choices, Action<SopWireChoice> commit)
        { this.choices = choices; this.commit = commit; SetMatches(choices); }

        void SetMatches(List<SopWireChoice> items)
        {
            matches = items;
            blackboardStart = items.FindIndex(c => SopCreateMenu.IsBlackboard(c.op));
            active = 0; scroll = Vector2.zero;
        }
        float RowY(int i) => (i + (blackboardStart >= 0 && i >= blackboardStart ? 1 : 0)) * Row;
        public override Vector2 GetWindowSize() => new Vector2(348, 310);

        void Choose()
        {
            if (matches.Count == 0) return;
            var item = matches[active];
            editorWindow.Close();
            commit(item);
        }

        public override void OnGUI(Rect rect)
        {
            GUI.Label(new Rect(8, 3, rect.width-16, 20), "Create SOP", EditorStyles.boldLabel);
            var e = Event.current;
            var list = new Rect(4, 52, rect.width-8, rect.height-56);
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Escape) { e.Use(); editorWindow.Close(); return; }
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { e.Use(); Choose(); return; }
                if (e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow)
                {
                    active = Mathf.Clamp(active + (e.keyCode == KeyCode.DownArrow ? 1 : -1), 0, Mathf.Max(0, matches.Count-1));
                    scroll.y = Mathf.Clamp(scroll.y, RowY(active)+Row-list.height, RowY(active));
                    e.Use(); editorWindow.Repaint();
                }
            }
            GUI.SetNextControlName("SopCreateSearch");
            string text = EditorGUI.TextField(new Rect(8, 27, rect.width-16, 20), query, EditorStyles.toolbarSearchField);
            if (focus) { EditorGUI.FocusTextInControl("SopCreateSearch"); focus = false; }
            if (text != query)
            {
                query = text;
                var terms = query.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries);
                SetMatches(choices.Where(c => terms.All(t => c.label.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)).ToList());
            }
            if (matches.Count == 0) { GUI.Label(list, "No compatible nodes found.", EditorStyles.centeredGreyMiniLabel); return; }
            bool pick = false;
            scroll = GUI.BeginScrollView(list, scroll, new Rect(0, 0, list.width-16, RowY(matches.Count)));
            if (blackboardStart >= 0)
                GUI.Label(new Rect(5, blackboardStart*Row, list.width-21, Row), SopCreateMenu.Blackboard, EditorStyles.boldLabel);
            for (int i = 0; i < matches.Count; i++)
            {
                var row = new Rect(0, RowY(i), list.width-16, Row);
                if (i == active && e.type == EventType.Repaint) EditorGUI.DrawRect(row, new Color(.19f,.43f,.47f));
                GUI.Label(new Rect(row.x+5,row.y,row.width-5,row.height), matches[i].label);
                if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition))
                { active = i; pick = true; e.Use(); }
            }
            GUI.EndScrollView();
            if (pick) Choose();
        }
    }
}
