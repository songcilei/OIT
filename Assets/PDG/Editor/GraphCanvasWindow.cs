using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    // Window-local camera. Pan, zoom and an unfinished gesture never touch the graph asset.
    [Serializable]
    internal sealed class CanvasCamera
    {
        public Vector2 pan;
        public float zoom = 1;
        public Vector2 Screen(Vector2 p) => p * zoom + pan;
        public Vector2 Graph(Vector2 p) => (p - pan) / zoom;
        public void ZoomAt(Vector2 anchor, float value, float minimum = .25f)
        {
            var fixedPoint = Graph(anchor);
            zoom = Mathf.Clamp(value, minimum, 2f);
            pan = anchor - fixedPoint * zoom;
        }
        public void Fit(Rect bounds, Vector2 size, float minimum = .25f)
        {
            zoom = Mathf.Clamp(Mathf.Min((size.x - 40) / bounds.width, (size.y - 40) / bounds.height), minimum, 1f);
            pan = size * .5f - bounds.center * zoom;
        }
    }

    internal sealed class CanvasNode
    {
        public object key;
        public Vector2 pos;
        public string title, output, toggleLabel, actionLabel, error;
        public bool toggleValue, ignored;
        public string[] extraOutputs;
        public int[] sourceSlots;
        public int ExtraCount => extraOutputs?.Length ?? 0;
        public int SourceSlot(int i) => sourceSlots == null ? -1 : sourceSlots[i];
        public string[] inputs;
        public int[] sources;
        public Vector2 Size => new Vector2(162, 48 + (inputs.Length + ExtraCount) * 19 + (toggleLabel == null ? 0 : 19) + (actionLabel == null ? 0 : 19));
    }

    internal sealed class CanvasRegion
    {
        public readonly int[] members;
        public readonly string title;
        public readonly bool manual;
        public CanvasRegion(int[] members, string title, bool manual=false)
        { this.members=members; this.title=title; this.manual=manual; }
    }

    public abstract class GraphCanvasWindow : EditorWindow
    {
        internal abstract UnityEngine.Object Asset { get; }
        internal virtual void NodeContext(int i,Action<string,Action> add){}
        internal virtual void InvokeNodeAction(int i) { }
        internal virtual void ToggleNodeOption(int i) { }
        internal virtual float MinimumZoom => .25f;
        internal virtual bool KeepPanelForWire(int slot)=>false;
        internal virtual bool DropWireOnPanel(int node,int slot,Vector2 screen)=>false;
        internal virtual void WireDroppedOnCanvas(int node, int slot, Vector2 position, Rect anchor) { }
        internal virtual bool AssetDrop(Vector2 graphPosition, bool perform) => false;
        internal abstract void Describe(List<CanvasNode> nodes);
        internal abstract int SelectedIndex { get; }
        internal abstract void SelectIndex(int i);
        internal abstract void SetNodePosition(int i, Vector2 position);
        internal abstract void AddNodeCommands(Vector2 position, Action<string, Action> add);
        internal abstract NodeClip CaptureNodes(int[] indices);
        // Append in clipboard order and return the new canvas keys in the same order.
        internal abstract object[] PasteNodes(NodeClip clip, Vector2 anchor);
        static NodeClip clipboard;
        Vector2 pointer;
        bool pointerInside;
        internal abstract void DeleteNodes(int[] indices);
        internal void DeleteNode(int i) => DeleteNodes(new[]{i});
        internal abstract void SetInput(int dst, int slot, int src);
        internal virtual bool AcceptsWire(int dst,int slot,int src,int output) => output == -1 && Accepts(dst,slot,src);
        internal virtual void ConnectWire(int dst,int slot,int src,int output) => SetInput(dst,slot,src);
        internal virtual void Regions(List<CanvasNode> cards,List<CanvasRegion> regions) { }
        readonly List<CanvasRegion> regions = new List<CanvasRegion>();
        internal abstract bool Accepts(int dst, int slot, int src);
        internal abstract void DisconnectNode(int i, bool outputsOnly);

        [SerializeField] CanvasCamera camera2D = new CanvasCamera();
        [SerializeField] UnityEngine.Object viewedAsset;
        readonly List<CanvasNode> nodes = new List<CanvasNode>();
        readonly HashSet<object> selection = new HashSet<object>();
        readonly HashSet<object> liveKeys = new HashSet<object>();
        object primary;
        bool marquee, appendBox, toggleBox, collapseOnClick;
        Vector2 boxEnd;
        internal int SelectionCount => selection.Count;
        internal bool IsNodeSelected(object key) => selection.Contains(key);
        Rect viewport;
        Vector2 size => viewport.size;
        Vector2 start, offset;
        int control, dragging = -1, wire = -1, wireSlot;
        object wireKey, dragKey;
        bool panning, pressedWire, navigatedWire, fit;
        int panButton;
        GUIStyle titleStyle, portStyle;
        static readonly Color Accent = new Color(.34f, .82f, .74f);
        internal Vector2 WindowPoint(Vector2 graphPoint) => viewport.position + camera2D.Screen(graphPoint);
        internal Vector2 CanvasCenter => camera2D.Graph(size * .5f);
        bool frameSelected;
        internal void FrameCanvas() { frameSelected = false; fit = true; Repaint(); }
        internal void FrameSelectionNextDraw() { frameSelected = true; fit = true; Repaint(); }
        void ClearGesture()
        {
            if (control != 0 && GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
            marquee = collapseOnClick = panning = pressedWire = navigatedWire = false;
            dragging = wire = -1;
            dragKey = wireKey = null;
            offset = Vector2.zero;
        }
        protected void OnLostFocus() { ClearGesture(); Repaint(); }
        internal void CanvasUndo() { ClearGesture(); Repaint(); }
        Vector2 Position(int i) => nodes[i].pos + (dragging >= 0 && selection.Contains(nodes[i].key) ? offset : Vector2.zero);
        Rect Box(int i) => new Rect(camera2D.Screen(Position(i)), nodes[i].Size * camera2D.zoom);
        Vector2 Socket(int i, int slot) => camera2D.Screen(Position(i) + (slot < 0 ? new Vector2(156, 34 + (slot == -1 ? 0 : -slot-2)*19) : new Vector2(6, 54 + (slot+nodes[i].ExtraCount) * 19)));
        Vector2 Tangent(Vector2 a, Vector2 b) => Vector2.right * Mathf.Clamp(Mathf.Abs(a.x - b.x) * .45f, 32 * camera2D.zoom, 128 * camera2D.zoom);

        internal void DrawCanvas()
        {
            var r = GUILayoutUtility.GetRect(30, 30, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            control = GUIUtility.GetControlID("PDG graph canvas".GetHashCode(), FocusType.Keyboard, r);
            var e = Event.current;
            if (e.type == EventType.Layout || r.width < 2 || r.height < 2) return;
            if (viewedAsset != Asset) { ClearGesture(); selection.Clear(); primary = null; viewedAsset = Asset; fit = true; }
            viewport = r;
            if (e.isMouse || e.type == EventType.ScrollWheel) { pointer = e.mousePosition - r.position; pointerInside = r.Contains(e.mousePosition); }
            if (e.type == EventType.MouseMove && wire < 0) return;
            nodes.Clear(); Describe(nodes); regions.Clear(); Regions(nodes,regions);
            // Inspector edits, Undo or deletion may replace/reindex serialized nodes.
            liveKeys.Clear(); foreach (var n in nodes) liveKeys.Add(n.key);
            selection.IntersectWith(liveKeys);
            int active = SelectedIndex;
            object inspected = active >= 0 && active < nodes.Count ? nodes[active].key : null;
            if (inspected != primary) { selection.Clear(); if (inspected != null) selection.Add(inspected); primary = inspected; }

            if ((wire >= 0 && (wire >= nodes.Count || wireKey != nodes[wire].key)) ||
                (dragging >= 0 && (dragging >= nodes.Count || dragKey != nodes[dragging].key))) ClearGesture();
            if (fit) { FitNodes(frameSelected && selection.Count != 0); fit = frameSelected = false; }
            GUI.BeginGroup(r);
            try
            {
                if (e.type == EventType.Repaint) Paint(e.mousePosition);
                else Handle(e, new Rect(Vector2.zero, size).Contains(e.mousePosition));
            }
            finally { GUI.EndGroup(); }
        }

        void FitNodes(bool onlySelected = false)
        {
            if (nodes.Count == 0) { camera2D.pan = Vector2.zero; camera2D.zoom = 1; return; }
            var lo = new Vector2(float.PositiveInfinity,float.PositiveInfinity); var hi = -lo;
            foreach (var n in nodes)
            {
                if (onlySelected && !selection.Contains(n.key)) continue;
                lo = Vector2.Min(lo,n.pos); hi = Vector2.Max(hi,n.pos+n.Size);
            }
            foreach(var region in regions)
                if(!onlySelected || System.Array.TrueForAll(region.members,i=>selection.Contains(nodes[i].key))) {
                    var r=RegionBox(region); lo=Vector2.Min(lo,camera2D.Graph(r.min)); hi=Vector2.Max(hi,camera2D.Graph(r.max));
                }
            if (hi.x >= lo.x) camera2D.Fit(new Rect(lo,hi-lo),size,MinimumZoom);
        }

        void SetPrimary(int preferred = -1)
        {
            int i = preferred >= 0 && selection.Contains(nodes[preferred].key) ? preferred :
                nodes.FindIndex(n => n.key == primary && selection.Contains(n.key));
            if (i < 0) i = nodes.FindIndex(n => selection.Contains(n.key));
            primary = i >= 0 ? nodes[i].key : null;
            if (SelectedIndex != i) SelectIndex(i);
        }
        void Solo(int i) { selection.Clear(); selection.Add(nodes[i].key); SetPrimary(i); }
        Rect MarqueeRect => new Rect(Vector2.Min(start,boxEnd),Vector2.Max(start,boxEnd)-Vector2.Min(start,boxEnd));
        bool BoxSelection(int i)
        {
            bool hit = (boxEnd-start).sqrMagnitude >= 9 && MarqueeRect.Overlaps(Box(i));
            bool old = selection.Contains(nodes[i].key);
            return toggleBox ? old != hit : hit || (appendBox && old);
        }
        void CommitMarquee()
        {
            for (int i = 0; i < nodes.Count; i++)
                if (BoxSelection(i)) selection.Add(nodes[i].key); else selection.Remove(nodes[i].key);
            SetPrimary();
        }
        void CommitMove()
        {
            Undo.RecordObject(Asset, selection.Count == 1 ? "Move node" : "Move selected nodes");
            for (int i = 0; i < nodes.Count; i++)
                if (selection.Contains(nodes[i].key)) SetNodePosition(i,nodes[i].pos+offset);
            EditorUtility.SetDirty(Asset);
        }
        internal void DeleteSelection()
        {
            var ids = new List<int>();
            for (int i = 0; i < nodes.Count; i++) if (selection.Contains(nodes[i].key)) ids.Add(i);
            ClearGesture(); selection.Clear(); primary = null;
            if (ids.Count != 0) DeleteNodes(ids.ToArray());
        }

        static readonly Color CounterColor = new Color(.96f,.70f,.32f);
        Rect RegionBox(CanvasRegion region)
        {
            var group=region.members; var b=Box(group[0]); foreach(var i in group) { var r=Box(i); b=Rect.MinMaxRect(Mathf.Min(b.x,r.x),Mathf.Min(b.y,r.y),Mathf.Max(b.xMax,r.xMax),Mathf.Max(b.yMax,r.yMax)); }
            // Leave separate, draggable headers when a manual group also contains a ForEach region.
            float z=camera2D.zoom, pad=(region.manual?20:12)*z;
            return Rect.MinMaxRect(b.x-pad,b.y-(region.manual?56:32)*z,b.xMax+pad,b.yMax+pad);
        }
        CanvasRegion HeaderAt(Vector2 p)
        {
            for(int i=regions.Count-1;i>=0;i--) {
                var b=RegionBox(regions[i]); b.height=19*camera2D.zoom;
                if(b.Contains(p))return regions[i];
            }
            return null;
        }
        void Paint(Vector2 mouse)
        {
            EditorGUI.DrawRect(new Rect(Vector2.zero, size), new Color(.115f, .13f, .15f));
            Grid(24, new Color(.16f, .18f, .20f)); Grid(120, new Color(.21f, .23f, .26f));
            foreach(var group in regions)
            {
                Rect b=RegionBox(group); var header=new Rect(b.x,b.y,b.width,19*camera2D.zoom);
                EditorGUI.DrawRect(b,group.manual ? new Color(.4f,.72f,.46f,.13f) : new Color(.25f,.65f,.88f,.13f));
                EditorGUI.DrawRect(header,group.manual ? new Color(.20f,.37f,.24f) : new Color(.16f,.33f,.46f));
                GUI.Label(header,"  " + group.title,EditorStyles.whiteMiniLabel);
            }
            for (int i = 0; i < nodes.Count; i++)
                for (int j = 0; j < nodes[i].sources.Length; j++)
                {
                    int s = nodes[i].sources[j], output=nodes[i].SourceSlot(j);
                    if (s >= 0 && s < nodes.Count) Curve(Socket(s,output), Socket(i, j), output < -2 ? CounterColor : Accent);
                }
            if (wire >= 0)
            {
                var p = Socket(wire, wireSlot);
                Curve(wireSlot < 0 ? p : mouse, wireSlot < 0 ? mouse : p, Color.yellow);
            }
            var view = new Rect(Vector2.zero, size);
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.whiteBoldLabel);
                portStyle = new GUIStyle(EditorStyles.whiteLabel);
            }
            titleStyle.fontSize = Mathf.Max(5, Mathf.RoundToInt(12 * camera2D.zoom));
            portStyle.fontSize = Mathf.Max(4, Mathf.RoundToInt(11 * camera2D.zoom));

            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i]; var b = Box(i);
                if (!view.Overlaps(b)) continue;
                var z = camera2D.zoom;
                bool marked = marquee ? BoxSelection(i) : selection.Contains(n.key);
                bool failed=!string.IsNullOrEmpty(n.error);
                float inset=(failed || n.ignored)?Mathf.Min(3,b.width*.05f):1;
                EditorGUI.DrawRect(b, n.ignored?new Color(1f,.78f,.12f):failed?new Color(1,.22f,.22f):marked ? Accent : new Color(.33f, .37f, .41f));
                EditorGUI.DrawRect(new Rect(b.x+inset,b.y+inset,b.width-2*inset,b.height-2*inset), new Color(.17f,.19f,.22f));
                EditorGUI.DrawRect(new Rect(b.x+inset,b.y+inset,b.width-2*inset,20*z), failed ? (marked?new Color(.68f,.22f,.20f):new Color(.46f,.12f,.13f)) : marked ? new Color(.17f,.38f,.38f) : new Color(.22f,.28f,.32f));
                var titleRect=new Rect(b.x+8*z,b.y,b.width-12*z,22*z);
                if(failed) GUI.Label(titleRect,new GUIContent("! " + n.title,n.error),titleStyle);
                else GUI.Label(titleRect,n.title,titleStyle);
                void PortLabel(int slot, string text)
                {
                    var p = Socket(i, slot);
                    float d = Mathf.Max(4, 8*z);
                    EditorGUI.DrawRect(new Rect(p.x-d/2,p.y-d/2,d,d), wire == i && wireSlot == slot ? Color.yellow : slot < -2 || (slot >= 0 && n.inputs[slot]?.StartsWith("Int:")==true) ? CounterColor : Accent);
                    portStyle.alignment = slot < 0 ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
                    GUI.Label(new Rect(b.x+14*z,p.y-9*z,b.width-28*z,18*z), text, portStyle);
                }
                if (n.output != null) PortLabel(-1, n.output + "  OUT");
                for (int j=0;j<n.ExtraCount;j++) PortLabel(-3-j,n.extraOutputs[j]+"  OUT");
                for (int j = 0; j < n.inputs.Length; j++) PortLabel(j, "IN " + j + "   " + n.inputs[j]);
                if (n.toggleLabel != null)
                {
                    float y = b.yMax - (n.actionLabel==null ? 19 : 38)*z;
                    EditorGUI.DrawRect(new Rect(b.x+7*z,y+3*z,12*z,12*z),Color.gray);
                    EditorGUI.DrawRect(new Rect(b.x+9*z,y+5*z,8*z,8*z),n.toggleValue ? Accent : Color.black);
                    portStyle.alignment = TextAnchor.MiddleLeft;
                    GUI.Label(new Rect(b.x+25*z,y,b.width-30*z,18*z),n.toggleLabel,portStyle);
                }
                if(n.actionLabel!=null)
                {
                    var button=new Rect(b.x+6*z,b.yMax-19*z,b.width-12*z,17*z);
                    EditorGUI.DrawRect(button,new Color(.24f,.37f,.42f));portStyle.alignment=TextAnchor.MiddleCenter;
                    GUI.Label(button,n.actionLabel,portStyle);
                }
            }
            if (marquee)
            {
                var r = MarqueeRect;
                EditorGUI.DrawRect(r,new Color(.24f,.76f,.8f,.14f));
                EditorGUI.DrawRect(new Rect(r.x,r.y,r.width,1),Accent);
                EditorGUI.DrawRect(new Rect(r.x,r.yMax-1,r.width,1),Accent);
                EditorGUI.DrawRect(new Rect(r.x,r.y,1,r.height),Accent);
                EditorGUI.DrawRect(new Rect(r.xMax-1,r.y,1,r.height),Accent);
            }
        }
        void Grid(int units, Color c)
        {
            float step = units * camera2D.zoom;
            if (step < 4) return;
            for (float x = Mathf.Repeat(camera2D.pan.x, step); x < size.x; x += step) EditorGUI.DrawRect(new Rect(x,0,1,size.y), c);
            for (float y = Mathf.Repeat(camera2D.pan.y, step); y < size.y; y += step) EditorGUI.DrawRect(new Rect(0,y,size.x,1), c);
        }
        void Curve(Vector2 a, Vector2 b, Color c)
        {
            var t = Tangent(a,b);
            Handles.DrawBezier(a,b,a+t,b-t,c,null,2);
        }
        // Input and output each have their own row. Make the label a target too, not just the small square.
        int HitNode(Vector2 p, out int slot)
        {
            slot = -2;
            for (int i = nodes.Count-1; i >= 0; i--)
            {
                var b = Box(i);
                if (!b.Contains(p)) continue;
                var local = (p-b.position)/camera2D.zoom;
                if (nodes[i].output != null && local.y >= 25 && local.y < 43) slot = -1;
                else if (local.y >= 45) {
                    int row=(int)((local.y-45)/19), extra=nodes[i].ExtraCount;
                    if(row<extra) slot=-3-row; else if(row-extra<nodes[i].inputs.Length) slot=row-extra;
                }
                return i;
            }
            return -1;
        }
        bool HitEdge(Vector2 p, out int dst, out int slot)
        {
            dst = slot = -1;
            float nearest = 7;
            for (int i = 0; i < nodes.Count; i++)
                for (int j = 0; j < nodes[i].sources.Length; j++)
                {
                    int s = nodes[i].sources[j];
                    if (s < 0 || s >= nodes.Count) continue;
                    var a = Socket(s,nodes[i].SourceSlot(j)); var b = Socket(i,j); var t = Tangent(a,b);
                    float d = HandleUtility.DistancePointBezier(p,a,b,a+t,b-t);
                    if (d < nearest) { nearest = d; dst = i; slot = j; }
                }
            return dst >= 0;
        }
        internal static bool Cycle(List<CanvasNode> nodes, int src, int dst)
        {
            var seen = new HashSet<int>(); var work = new Stack<int>(); work.Push(src);
            while (work.Count > 0)
            {
                int n = work.Pop(); if (n == dst) return true;
                if (n < 0 || n >= nodes.Count || !seen.Add(n)) continue;
                foreach (int p in nodes[n].sources) if (p >= 0) work.Push(p);
            }
            return false;
        }
        void FinishWire(int i, int s)
        {
            if (i >= 0 && s != -2 && (s < 0) != (wireSlot < 0))
            {
                int src = wireSlot < 0 ? wire : i, dst = wireSlot < 0 ? i : wire, input = wireSlot < 0 ? s : wireSlot;
                int output=wireSlot < 0 ? wireSlot : s;
                if (AcceptsWire(dst,input,src,output) && !Cycle(nodes,src,dst)) { ConnectWire(dst,input,src,output); Solo(dst); }
                else ShowNotification(new GUIContent("Incompatible ports or cycle"));
            }
            ClearGesture();
        }
        bool ClipboardCommand(Event e)
        {
            bool validate = e.type == EventType.ValidateCommand;
            string cmd;
            if (validate || e.type == EventType.ExecuteCommand) cmd = e.commandName;
            else if (e.type == EventType.KeyDown && (e.control || e.command) && !e.alt && !e.shift)
                cmd = e.keyCode == KeyCode.C ? "Copy" : e.keyCode == KeyCode.V ? "Paste" : null;
            else return false;
            if (cmd == "Copy" && selection.Count != 0)
            {
                if (!validate)
                {
                    var ids = new List<int>();
                    for (int i = 0; i < nodes.Count; i++) if (selection.Contains(nodes[i].key)) ids.Add(i);
                    clipboard = CaptureNodes(ids.ToArray());
                }
            }
            else if (cmd == "Paste" && clipboard?.kind == GetType() && pointerInside)
            {
                if (!validate)
                {
                    var added = PasteNodes(clipboard, camera2D.Graph(pointer));
                    selection.Clear(); selection.UnionWith(added); primary = added[0]; SelectIndex(nodes.Count);
                }
            }
            else if ((cmd == "Delete" || cmd == "SoftDelete") && selection.Count != 0)
            { if (!validate) DeleteSelection(); }
            else return false;
            e.Use(); Repaint(); return true;
        }
        void Handle(Event e, bool inside)
        {
            var p = e.mousePosition;
            if (inside && (e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && AssetDrop(camera2D.Graph(p), e.type == EventType.DragPerform))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (e.type == EventType.DragPerform) DragAndDrop.AcceptDrag();
                e.Use(); Repaint(); return;
            }
            if (GUIUtility.keyboardControl == control && !EditorGUIUtility.editingTextField &&
                !marquee && dragging < 0 && wire < 0 && !panning && ClipboardCommand(e)) return;
            if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == control && !EditorGUIUtility.editingTextField)
            {
                if (e.keyCode == KeyCode.Escape) ClearGesture();
                else if (marquee || dragging >= 0 || wire >= 0 || panning) return;
                else if (e.keyCode == KeyCode.A && (e.control || e.command)) { selection.UnionWith(liveKeys); SetPrimary(); }
                else if (e.keyCode == KeyCode.F && e.shift) FitNodes(true);
                else if (e.keyCode == KeyCode.F) FrameCanvas();
                else if (e.keyCode == KeyCode.Delete && selection.Count != 0) DeleteSelection();
                else return;
                e.Use(); Repaint(); return;
            }
            if (e.type == EventType.MouseMove && wire >= 0) { Repaint(); return; }
            if (!inside && GUIUtility.hotControl != control) return;
            if (e.type == EventType.ScrollWheel && inside && dragging < 0 && !marquee)
            { camera2D.ZoomAt(p,camera2D.zoom * Mathf.Pow(1.12f,-e.delta.y),MinimumZoom); navigatedWire |= pressedWire; }
            else if (e.type == EventType.ContextClick && inside)
            { ClearGesture();
                var menu = new GenericMenu();
                ContextCommands(camera2D.Graph(p), (label, action) => menu.AddItem(new GUIContent(label),false,() => { action(); Repaint(); }));
                menu.ShowAsContext(); }
            else if (e.type == EventType.MouseDown && (e.button == 2 || (e.button == 0 && e.alt)))
            {
                if (wire < 0) ClearGesture(); else navigatedWire |= pressedWire;
                GUIUtility.hotControl = GUIUtility.keyboardControl = control;
                panning = true; panButton = e.button;
            }
            else if (panning && e.rawType == EventType.MouseUp && GUIUtility.hotControl == control)
            {
                // Navigation owns only its own button. Releasing left first leaves the wire armed.
                if (e.button == panButton)
                {
                    panning = false;
                    if (!pressedWire) GUIUtility.hotControl = 0;
                }
                else if (e.button == 0) pressedWire = false;
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && inside && !panning)
            {
                GUIUtility.keyboardControl = control;
                int i = HitNode(p,out int s);
                if ((e.control || e.command) && i >= 0 && s >= 0)
                { ClearGesture(); if (s < nodes[i].sources.Length && nodes[i].sources[s] >= 0) SetInput(i,s,-1); }
                else if (wire >= 0) FinishWire(i,s);
                else if (i>=0 && nodes[i].actionLabel!=null && p.y>=Box(i).yMax-19*camera2D.zoom)
                { Solo(i); InvokeNodeAction(i); }
                else if (i >= 0 && nodes[i].toggleLabel != null && p.y >= Box(i).yMax - (nodes[i].actionLabel==null?19:38)*camera2D.zoom)
                { Solo(i); ToggleNodeOption(i); }
                else if (i < 0 && HeaderAt(p) is CanvasRegion region)
                {
                    var group=region.members;
                    selection.Clear(); foreach(int member in group) selection.Add(nodes[member].key);
                    dragging=group[0]; dragKey=nodes[dragging].key; SetPrimary(dragging); start=p; offset=Vector2.zero; GUIUtility.hotControl=control;
                }
                else if (i >= 0)
                {
                    var key = nodes[i].key;
                    if (s == -2 && (e.control || e.command) && selection.Remove(key)) SetPrimary();
                    else
                    {
                        GUIUtility.hotControl = control; start = p;
                        if (s == -2)
                        {
                            bool modified = e.shift || e.control || e.command;
                            collapseOnClick = !modified && selection.Contains(key) && selection.Count > 1;
                            if (!modified && !selection.Contains(key)) selection.Clear();
                            selection.Add(key); SetPrimary(i);
                            dragging = i; dragKey = key; offset = Vector2.zero;
                        }
                        else { if (!KeepPanelForWire(s)) Solo(i); wire = i; wireKey = key; wireSlot = s; pressedWire = true; }
                    }
                }
                else
                {
                    GUIUtility.hotControl = control; start = boxEnd = p;
                    marquee = true; appendBox = e.shift; toggleBox = e.control || e.command;
                }
            }
            else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == control)
            {
                if (panning) camera2D.pan += e.delta;
                else if (marquee) boxEnd = p;
                else if (dragging >= 0) offset = (p-start)/camera2D.zoom;
            }
            else if (e.rawType == EventType.MouseUp && e.button == 0 && GUIUtility.hotControl == control)
            {
                GUIUtility.hotControl = 0;
                if (pressedWire)
                {
                    pressedWire = false;
                    int i = HitNode(p,out int s);
                    if (!inside && DropWireOnPanel(wire,wireSlot,GUIUtility.GUIToScreenPoint(p))) ClearGesture();
                    else if (inside && i >= 0 && s != -2 && (i != wire || s != wireSlot)) FinishWire(i,s);
                    else if (!navigatedWire && inside && i < 0 && (p - start).sqrMagnitude >= 9 && !HitEdge(p, out _, out _))
                    {
                        int origin = wire, port = wireSlot;
                        ClearGesture();
                        WireDroppedOnCanvas(origin, port, camera2D.Graph(p), new Rect(p, Vector2.zero));
                    }
                    else if (!navigatedWire && (!inside || i != wire || s != wireSlot)) ClearGesture();
                    navigatedWire = false;
                }
                else
                {
                    if (marquee) { boxEnd = p; CommitMarquee(); }
                    else if (dragging >= 0)
                    {
                        offset = (p-start)/camera2D.zoom;
                        if ((p-start).sqrMagnitude >= 4) CommitMove();
                        else if (collapseOnClick) Solo(dragging);
                    }
                    ClearGesture();
                }
            }
            else return;
            e.Use(); Repaint();
        }
        // Build the same commands for both windows; capture graph coordinates before the native menu opens.
        internal void ContextCommands(Vector2 point, Action<string, Action> add)
        {
            var p = camera2D.Screen(point);
            int i = HitNode(p,out int s);
            if (i >= 0)
            {
                if (!selection.Contains(nodes[i].key)) Solo(i); else SetPrimary(i);
                if (s >= 0 && s < nodes[i].sources.Length && nodes[i].sources[s] >= 0)
                    add("Disconnect input " + s,() => SetInput(i,s,-1));
                if (s < 0 && s != -2) add("Disconnect all outgoing",() => DisconnectNode(i,true));
                NodeContext(i,add);
                add("Disconnect all on node",() => DisconnectNode(i,false));
                add(selection.Count > 1 ? "Delete selected nodes" : "Delete node",DeleteSelection);
            }
            else if (HitEdge(p,out int dst,out int port)) add("Disconnect wire",() => SetInput(dst,port,-1));
            else AddNodeCommands(point,add);
            if (selection.Count != 0) add("Frame selection",() => FitNodes(true));
            add("Frame all",FrameCanvas);
            add("Zoom to 100%",() => camera2D.ZoomAt(p,1));
        }
    }
}
