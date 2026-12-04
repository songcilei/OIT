using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace PdgWorld.Tests
{
    public sealed class CanvasTests
    {
        [UnityTest] public IEnumerator SopKeyboardPasteAtPointerAndDelete()
        {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("Needs editor GUI");
            var g=ScriptableObject.CreateInstance<SceneSopGraph>(); var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try {
                var source=g.Add(SopOp.Primitive,"box",Vector2.zero);
                w.Bind(g); w.position=new Rect(60,60,1120,640); w.ShowUtility(); w.Focus(); w.Repaint();
                double limit=EditorApplication.timeSinceStartup+5; while(w.CanvasCenter==Vector2.zero && EditorApplication.timeSinceStartup<limit) yield return null;
                void Mouse(EventType type,Vector2 at)=>w.SendEvent(new Event{type=type,button=0,mousePosition=w.WindowPoint(at)});
                void Key(KeyCode code,bool ctrl=false)=>w.SendEvent(new Event{type=EventType.KeyDown,keyCode=code,control=ctrl});
                var title=new Vector2(30,12); Mouse(EventType.MouseDown,title); Mouse(EventType.MouseUp,title); Key(KeyCode.C,true);
                var at=w.CanvasCenter+new Vector2(50,80); Mouse(EventType.MouseMove,at); Undo.IncrementCurrentGroup(); Key(KeyCode.V,true);
                Assert.AreEqual(2,g.nodes.Count); Assert.AreNotEqual(source.id,g.nodes[1].id); Assert.Less((at-g.nodes[1].position).magnitude,.02f);
                Assert.AreEqual(1,w.SelectedIndex); Undo.FlushUndoRecordObjects(); Undo.IncrementCurrentGroup(); Key(KeyCode.Delete);
                Assert.AreEqual(1,g.nodes.Count); Assert.AreEqual(source.id,g.nodes[0].id); Undo.FlushUndoRecordObjects(); Undo.PerformUndo(); Assert.AreEqual(2,g.nodes.Count);
            } finally { w.Close(); Object.DestroyImmediate(g); }
        }

        [Test] public void SopClipboardIsDeepAndRemapsLoopAndPrefabReferences()
        {
            var g=ScriptableObject.CreateInstance<SceneSopGraph>(); var w=ScriptableObject.CreateInstance<SceneSopWindow>(); var go=new GameObject("source");
            try {
                w.Bind(g); var a=g.Add(SopOp.GetAssets,"prefabs",Vector2.zero); a.prefabSet.entries.Add(new WeightedPrefab{prefab=go,weight=.2f});
                var begin=g.AddLoop(Vector2.right*200,out var end); begin.inputs[0]=a.id;
                var clip=w.CaptureNodes(new[]{0,2}); a.prefabSet.entries[0].weight=1;
                w.PasteNodes(clip,Vector2.one); var copied=g.nodes[3]; Assert.AreEqual(Vector2.one,copied.position);
                Assert.AreSame(go,copied.prefabSet.entries[0].prefab); Assert.AreEqual(.2f,copied.prefabSet.entries[0].weight);
                Assert.AreEqual(copied.id,g.nodes[4].inputs[0]); Assert.AreEqual(g.nodes[4].id,g.nodes[5].beginId);
                Assert.AreNotEqual(begin.id,g.nodes[4].id); w.PasteNodes(clip,Vector2.zero); Assert.AreNotEqual(copied.id,g.nodes[6].id);
            } finally { Object.DestroyImmediate(w); Object.DestroyImmediate(go); Object.DestroyImmediate(g); }
        }

        [Test]
        public void CursorZoomAndFrameUseGraphCoordinates()
        {
            var c = new CanvasCamera { pan = new Vector2(-250,80) };
            var p = new Vector2(42,120); var q = c.Graph(p);
            c.ZoomAt(p,200); Assert.AreEqual(2,c.zoom); Assert.AreEqual(p,c.Screen(q));
            c.ZoomAt(p,.01f); Assert.AreEqual(.25f,c.zoom); Assert.AreEqual(q,c.Graph(p));
            var bounds = new Rect(-1400,-200,1800,360); var size = new Vector2(600,400);
            c.Fit(bounds,size); Assert.Less((c.Screen(bounds.center)-size/2).magnitude,.001f);
        }

        [Test]
        public void DetectsCyclesThroughAnyInputButAllowsFanout()
        {
            var nodes = new List<CanvasNode> { new CanvasNode { sources = new int[0] },
                new CanvasNode { sources = new[]{0} }, new CanvasNode { sources = new[]{-1,1} } };
            Assert.IsTrue(GraphCanvasWindow.Cycle(nodes,2,0));
            Assert.IsTrue(GraphCanvasWindow.Cycle(nodes,1,1));
            Assert.IsFalse(GraphCanvasWindow.Cycle(nodes,0,2));
        }

        [Test]
        public void GeometryDeleteRemapsReferencesAndUndoRestoresThem()
        {
            var g = ScriptableObject.CreateInstance<GeometryGraph>();
            var w = ScriptableObject.CreateInstance<GeometryCanvas>();
            try
            {
                g.nodes.Add(new GeoNode { op = GeoOp.Points }); g.nodes.Add(new GeoNode { op = GeoOp.Height });
                g.nodes.Add(new GeoNode { op = GeoOp.Flatten, inputs = new[]{1,-1} }); g.heightOutput = 2;
                w.Bind(g); Assert.IsFalse(w.Accepts(2,0,0)); Assert.IsTrue(w.Accepts(2,0,1));
                Undo.IncrementCurrentGroup(); w.DeleteNode(1); Undo.FlushUndoRecordObjects();
                Assert.AreEqual(-1,g.nodes[1].inputs[0]); Assert.AreEqual(1,g.heightOutput);
                Assert.IsTrue(g.nodes[1].placed); Assert.AreEqual(GeometryCanvas.DefaultPosition(2),g.nodes[1].position);
                Undo.PerformUndo(); Assert.AreEqual(1,g.nodes[2].inputs[0]); Assert.AreEqual(2,g.heightOutput);
            }
            finally { Object.DestroyImmediate(w); Object.DestroyImmediate(g); }
        }

        [UnityTest] public IEnumerator WorldGroupSelection() => GroupSelection(false);
        [UnityTest] public IEnumerator GeometryGroupSelection() => GroupSelection(true);
        static IEnumerator GroupSelection(bool geometry)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("GUI event tests require an editor graphics device.");
            var world = ScriptableObject.CreateInstance<WorldGraph>();
            var geo = ScriptableObject.CreateInstance<GeometryGraph>();
            GraphCanvasWindow w = geometry ? (GraphCanvasWindow)ScriptableObject.CreateInstance<GeometryCanvas>() : ScriptableObject.CreateInstance<WorldGraphWindow>();
            var a = new Vector2(40,60); var b = new Vector2(260,60); var c = new Vector2(80,190);
            try
            {
                foreach (var pos in new[]{a,b,c})
                {
                    world.nodes.Add(WorldNode.Create(Op.PointWrangle,pos));
                    geo.nodes.Add(new GeoNode { op = GeoOp.Wrangle, placed = true, position = pos, inputs = new[]{-1} });
                }
                world.nodes[2].input = world.nodes[1].id; geo.nodes[2].inputs[0] = 1; geo.meshOutput = 2;
                if (geometry) ((GeometryCanvas)w).Bind(geo); else ((WorldGraphWindow)w).Bind(world);
                w.position = new Rect(100,100,1010,580); w.ShowUtility(); w.Focus(); w.Repaint();
                double until = EditorApplication.timeSinceStartup + 8;
                while (w.CanvasCenter == Vector2.zero && EditorApplication.timeSinceStartup < until) yield return null;
                Assert.AreNotEqual(Vector2.zero,w.CanvasCenter);
                void Pointer(EventType type,Vector2 pos, bool shift=false,bool ctrl=false) => w.SendEvent(new Event {
                    type = type, mousePosition = w.WindowPoint(pos), button = 0, shift = shift, control = ctrl });
                void Key(KeyCode key,bool ctrl=false) => w.SendEvent(new Event { type = EventType.KeyDown,keyCode=key,control=ctrl });
                void Gesture(Vector2 from,Vector2 to,bool shift=false,bool ctrl=false)
                {
                    Pointer(EventType.MouseDown,from,shift,ctrl); Pointer(EventType.MouseDrag,to,shift,ctrl); Pointer(EventType.MouseUp,to,shift,ctrl);
                }
                Vector2 Pos(int i) => geometry ? geo.nodes[i].position : world.nodes[i].position;
                int Count() => geometry ? geo.nodes.Count : world.nodes.Count;
                var origin = a-new Vector2(10,10); var end = b+new Vector2(130,75); var title = new Vector2(30,10);
                w.SendEvent(new Event { type = EventType.ScrollWheel,mousePosition = w.WindowPoint(a),delta = Vector2.up });
                Gesture(end,origin); Assert.AreEqual(2,w.SelectionCount,"reverse marquee with partially intersecting node");
                Gesture(c-title,c+title,true); Assert.AreEqual(3,w.SelectionCount,"shift adds to selection");
                Gesture(c+title,c+title,ctrl:true); Assert.AreEqual(2,w.SelectionCount,"toggle removes one node");
                var delta = new Vector2(-15,24);
                Pointer(EventType.MouseDown,a+title); Pointer(EventType.MouseDrag,a+title+delta); Key(KeyCode.Escape); Pointer(EventType.MouseUp,a+title+delta);
                Assert.AreEqual(a,Pos(0),"cancel group drag"); Assert.AreEqual(2,w.SelectionCount);
                Undo.IncrementCurrentGroup(); Gesture(b+title,b+title+delta);
                Assert.Less((Pos(0)-a-delta).magnitude,.01f); Assert.Less((Pos(1)-b-delta).magnitude,.01f); Assert.AreEqual(c,Pos(2));
                Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
                Assert.AreEqual(a,Pos(0)); Assert.AreEqual(b,Pos(1),"single undo restores both");
                Gesture(origin,origin); Assert.AreEqual(0,w.SelectionCount,"blank click clears");
                Key(KeyCode.A,ctrl:true); Assert.AreEqual(3,w.SelectionCount,"select all");
                Key(KeyCode.C,ctrl:true);
                var target = w.CanvasCenter + Vector2.right*20;
                Pointer(EventType.MouseMove,target); Key(KeyCode.V,ctrl:true);
                Assert.AreEqual(6,Count()); Assert.AreEqual(3,w.SelectionCount);
                Assert.Less((Pos(3)-target).magnitude,.02f); Assert.Less((Pos(4)-Pos(3)-(b-a)).magnitude,.02f);
                if(geometry) Assert.AreEqual(4,geo.nodes[5].inputs[0]); else Assert.AreEqual(world.nodes[4].id,world.nodes[5].input);
                Key(KeyCode.Delete); Assert.AreEqual(3,Count(),"Del removes pasted selection only");
                Key(KeyCode.A,ctrl:true);
                Gesture(c-title,c+title,ctrl:true); Assert.AreEqual(2,w.SelectionCount,"toggle marquee");
                Undo.IncrementCurrentGroup(); Key(KeyCode.Delete); Assert.AreEqual(1,Count());
                if (geometry) { Assert.AreEqual(0,geo.meshOutput); Assert.AreEqual(-1,geo.nodes[0].inputs[0]); }
                else Assert.IsTrue(string.IsNullOrEmpty(world.nodes[0].input));
                Undo.FlushUndoRecordObjects(); Undo.PerformUndo(); Assert.AreEqual(3,Count());
                if (geometry) { Assert.AreEqual(2,geo.meshOutput); Assert.AreEqual(1,geo.nodes[2].inputs[0]); }
                else Assert.AreEqual(world.nodes[1].id,world.nodes[2].input);
            }
            finally { w.Close(); Object.DestroyImmediate(world); Object.DestroyImmediate(geo); }
        }

        [UnityTest] public IEnumerator WorldWindowGestures() => WindowGestures(false);
        [UnityTest] public IEnumerator GeometryWindowGestures() => WindowGestures(true);
        static IEnumerator WindowGestures(bool geometry)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("GUI event tests require an editor graphics device.");
            var world = ScriptableObject.CreateInstance<WorldGraph>();
            var geo = ScriptableObject.CreateInstance<GeometryGraph>();
            GraphCanvasWindow w = geometry ? (GraphCanvasWindow)ScriptableObject.CreateInstance<GeometryCanvas>() : ScriptableObject.CreateInstance<WorldGraphWindow>();
            var a = new Vector2(40,60); var b = new Vector2(340,60);
            try
            {
                if (geometry)
                {
                    geo.nodes.Add(new GeoNode { op = GeoOp.Height, placed = true, position = a });
                    geo.nodes.Add(new GeoNode { op = GeoOp.Flatten, placed = true, position = b, inputs = new[]{-1,-1} });
                    ((GeometryCanvas)w).Bind(geo);
                }
                else
                {
                    world.nodes.Add(WorldNode.Create(Op.HeightField,a)); world.nodes.Add(WorldNode.Create(Op.PointWrangle,b));
                    ((WorldGraphWindow)w).Bind(world);
                }
                w.position = new Rect(100,100,1010,580); w.ShowUtility(); w.Focus(); w.Repaint();
                double timeout = EditorApplication.timeSinceStartup + 8;
                while (w.CanvasCenter == Vector2.zero && EditorApplication.timeSinceStartup < timeout) yield return null;
                Assert.AreNotEqual(Vector2.zero,w.CanvasCenter,"Canvas was not laid out");
                void Send(EventType type, Vector2 at, Vector2 delta = default, int button = 0, bool ctrl = false) =>
                    w.SendEvent(new Event { type = type, mousePosition = at, delta = delta, button = button, control = ctrl });
                bool Linked() => geometry ? geo.nodes[1].inputs[0] == 0 : world.nodes[1].input == world.nodes[0].id;
                var title = w.WindowPoint(a + new Vector2(40,10));
                Send(EventType.ScrollWheel,title,new Vector2(0,-1));
                Assert.Less((w.WindowPoint(a+new Vector2(40,10))-title).magnitude,.02f,"zoom anchor");
                var pan = new Vector2(-24,31);
                Send(EventType.MouseDown,title,button:2); Send(EventType.MouseDrag,title+pan,pan,2); Send(EventType.MouseUp,title+pan,button:2);
                Assert.Less((w.WindowPoint(a+new Vector2(40,10))-title-pan).magnitude,.02f,"pan");
                var src = w.WindowPoint(a + new Vector2(156,34)); var dst = w.WindowPoint(b + new Vector2(6,54));
                Send(EventType.MouseDown,src); Send(EventType.MouseDrag,dst,dst-src); Send(EventType.MouseUp,dst);
                Assert.IsTrue(Linked(),"drag to connect");
                Send(EventType.MouseDown,dst,ctrl:true); Send(EventType.MouseUp,dst); Assert.IsFalse(Linked(),"disconnect single input");
                Send(EventType.MouseDown,dst); Send(EventType.MouseUp,dst); Send(EventType.MouseDown,src); Send(EventType.MouseUp,src);
                Assert.IsTrue(Linked(),"reverse click-click");
                // Both click-click and drag wiring must survive camera changes in either direction.
                void Navigate(Vector2 at, bool releaseLeftFirst)
                {
                    var shift = new Vector2(12,-8);
                    Send(EventType.MouseDown,at,button:2);
                    Send(EventType.MouseDrag,at+shift,shift,2);
                    Send(EventType.ScrollWheel,at+shift,new Vector2(0,1));
                    if (releaseLeftFirst) Send(EventType.MouseUp,at+shift);
                    Send(EventType.MouseUp,at+shift,button:2);
                }
                Vector2 Out() => w.WindowPoint(a + new Vector2(156,34));
                Vector2 In() => w.WindowPoint(b + new Vector2(6,54));
                void Unlink() { Send(EventType.MouseDown,In(),ctrl:true); Send(EventType.MouseUp,In()); }
                Unlink();
                Send(EventType.MouseDown,In()); Send(EventType.MouseUp,In());
                Navigate(In(),false);
                Assert.IsFalse(Linked());
                Send(EventType.MouseDown,Out()); Send(EventType.MouseUp,Out());
                Assert.IsTrue(Linked(),"input-first click wire survived pan and zoom");
                Unlink(); Send(EventType.MouseDown,Out()); Navigate(Out(),false);
                Send(EventType.MouseDrag,In(),In()-Out()); Send(EventType.MouseUp,In());
                Assert.IsTrue(Linked(),"held output wire survived middle release");
                Unlink(); Send(EventType.MouseDown,Out()); Navigate(Out(),true);
                Send(EventType.MouseDown,In()); Send(EventType.MouseUp,In());
                Assert.IsTrue(Linked(),"left release during pan kept wire pending");
                var d = new Vector2(0,32); var from = w.WindowPoint(a+new Vector2(40,10)); var to = w.WindowPoint(a+new Vector2(40,10)+d);
                Send(EventType.MouseDown,from); Send(EventType.MouseDrag,to,to-from); Send(EventType.MouseUp,to);
                var newPos = geometry ? geo.nodes[0].position : world.nodes[0].position;
                Assert.Less((newPos-a-d).magnitude,.02f,"node drag at non-unit zoom");
                // Build the actual right-click menu at the midpoint of the Bezier, not its bounding box.
                // Control handles are symmetric, so t=.5 is the midpoint of the endpoints.
                w.Repaint(); yield return null;
                Send(EventType.MouseDown,to); Send(EventType.MouseUp,to);
                var actions = new Dictionary<string,System.Action>();
                Vector2 edgeMid = (newPos+new Vector2(156,34)+b+new Vector2(6,54))/2;
                w.ContextCommands(edgeMid,actions.Add);
                Assert.IsTrue(actions.ContainsKey("Disconnect wire"),"edge context menu");
                actions["Disconnect wire"](); Assert.IsFalse(Linked());
                var spawn = a + new Vector2(40,180);
                actions.Clear(); w.ContextCommands(spawn,actions.Add);
                actions[geometry ? "Add node/Spline" : "Add node/Scatter"]();
                Assert.AreEqual(spawn,geometry ? geo.nodes[2].position : world.nodes[2].position,"menu spawn in graph coordinates");
            }
            finally { w.Close(); Object.DestroyImmediate(world); Object.DestroyImmediate(geo); }
        }
    }
}
