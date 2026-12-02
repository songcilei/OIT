using System;
using System.Linq;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PdgWorld.Sop;
using PdgWorld.Editor;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public sealed class NestedFxTests
    {
        SceneSopGraph graph; SopNode tx,outer,inner,outerEnd,innerEnd;
        [SetUp] public void Setup(){graph=Object.Instantiate(AssetDatabase.LoadAssetAtPath<SceneSopGraph>(NestedFxExample.GraphPath));
            tx=graph.nodes.Single(n=>n.op==SopOp.Transform);outer=graph.nodes.Single(n=>n.label=="Building");inner=graph.nodes.Single(n=>n.label=="Floor");
            innerEnd=graph.nodes.Single(n=>n.beginId==inner.id);outerEnd=graph.nodes.Single(n=>n.beginId==outer.id);}
        [TearDown] public void Cleanup()=>Object.DestroyImmediate(graph);
        static Vector3 Pos(Piece p)=>p.frame.MultiplyPoint3x4(Vector3.zero);
        [Test] public void LocalCountResetsAndQualifiedReferencesSurviveRenameAndSerialization(){outer.label="new label";
            tx.fx[2].formula="@count"; // explicit count on Rotate Y varies by building
            var cook=new SopCook(graph);var pieces=cook.Run().pieces;Assert.AreEqual(9,pieces.Count);
            int at=0;for(int b=0;b<3;b++)for(int f=0;f<b+2;f++){var p=pieces[at++];Assert.AreEqual(new Vector3(6*b,1.5f*f,0),Pos(p));
                Assert.That(p.frame.rotation.eulerAngles.y,Is.EqualTo(2+b).Within(.002f));}
            Assert.AreEqual(4,cook.fxReadings[tx.id].rotation.y);Assert.AreEqual(3,cook.fxReadings[tx.id].iteration);
            Assert.AreEqual(Vector3.zero,tx.translate); Assert.AreEqual(Vector3.zero,tx.rotation);
            outerEnd.debugMode=true;outerEnd.debugIteration=1;var single=new SopCook(graph).PreviewIteration(innerEnd.id,2);
            Assert.AreEqual(new Vector3(6,3,0),Pos(single.pieces.Single()));
            innerEnd.debugMode=true;innerEnd.debugIteration=1;Assert.AreEqual(new Vector3(6,1.5f,0),Pos(new SopCook(graph).Run().pieces.Single()));}
        [Test] public void OuterWireAndFxOverrideOnlyOneAxis(){tx.counterWires=new[]{new CounterWire{beginId=outer.id,input=CounterInput.Translate,output=LoopParameter.Iteration}};
            tx.bindingMultiplier=new Vector3(10,20,30);tx.fx[0].enabled=false;tx.translate=Vector3.one;var p=new SopCook(graph).Run().pieces.Last();
            Assert.AreEqual(new Vector3(21,4.5f,61),Pos(p));tx.fx[1].enabled=false;Assert.AreEqual(41,Pos(new SopCook(graph).Run().pieces.Last()).y);}
        [Test] public void ThirdFrameCanReadAllThreeLevelsAndUnwinds(){
            var third=graph.AddLoop(Vector2.zero,out var last);third.inputs[0]=inner.id;tx.inputs[0]=third.id;last.inputs[0]=tx.id;innerEnd.inputs[0]=last.id;
            tx.aliases=new[]{tx.aliases[0],new LoopAlias{name="floor",beginId=inner.id}};
            tx.fx[1].formula="@floor.iteration * 1.5";tx.fx[2].channel=2;tx.fx[2].formula="@count + @iteration";
            var p=new SopCook(graph).Run().pieces;Assert.AreEqual(9,p.Count);Assert.AreEqual(new Vector3(12,4.5f,1),Pos(p.Last()));
            outerEnd.debugMode=innerEnd.debugMode=true;outerEnd.debugIteration=1;innerEnd.debugIteration=2;
            Assert.AreEqual(new Vector3(6,3,1),Pos(new SopCook(graph).PreviewIteration(last.id,0).pieces.Single()));
        }
        [Test] public void ArithmeticDiagnosticsAndNoReflection(){var f=new FxChannel{formula="clamp(-2 + 3 * (4 % 3), 0, 1) + lerp(min(2, 4),max(5, 8), .5)"};
            Assert.AreEqual(6,f.Compile().Eval(null));Assert.AreSame(f.Compile(),f.Compile());f.formula="System.IO.File()";Assert.NotNull(f.SyntaxError);
            f.formula="1/0"; Assert.Throws<ArithmeticException>(()=>f.Compile().Eval(null));tx.fx[0].formula="@nope.iteration";
            Assert.That(Assert.Throws<InvalidOperationException>(()=>new SopCook(graph).Run()).Message,Does.Contain("Unknown loop alias"));
            tx.fx[0].formula="@building.iteration";tx.aliases[0].beginId="removed-begin";
            Assert.That(Assert.Throws<InvalidOperationException>(()=>new SopCook(graph).Run()).Message,Does.Contain("outside its active scope"));}
        [Test] public void InnerFailureDoesNotReplaceSceneAndPreviewDoesNotPublish(){var scene=EditorSceneManager.OpenScene(NestedFxExample.ScenePath,OpenSceneMode.Additive);
            try{var h=scene.GetRootGameObjects().SelectMany(x=>x.GetComponents<SceneSopHost>()).Single();h.graph=graph;h.Generate();var orig=h.Generated;var m=orig.GetComponentInChildren<MeshFilter>().sharedMesh;
                Assert.AreEqual(9*36,m.triangles.Length);Assert.AreEqual(1,h.InspectIteration(innerEnd.id,1).pieces.Count);Assert.AreSame(orig,h.Generated);
                tx.fx[2].formula="1 / (@count - 3)";Assert.That(Assert.Throws<InvalidOperationException>(()=>h.Generate()).Message,Does.Contain("Rotate Y"));Assert.AreSame(orig,h.Generated);
                tx.fx[2].formula="@iteration";h.Generate();Assert.IsFalse(orig);h.Clear();Assert.IsFalse(h.Generated);
            }finally{EditorSceneManager.CloseScene(scene,true);}}
        [UnityEngine.TestTools.UnityTest] public IEnumerator DragOuterCounterIntoVisibleFxField(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)Assert.Ignore("Needs editor GUI");
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();try{w.Bind(graph);w.SelectIndex(graph.nodes.IndexOf(tx));w.position=new Rect(80,80,1200,780);w.ShowUtility();w.Focus();w.Repaint();
                var rects=(Rect[])typeof(SceneSopWindow).GetField("fxRects",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);
                double stop=EditorApplication.timeSinceStartup+6;while(rects[2].width<=0&&EditorApplication.timeSinceStartup<stop)yield return null;
                Assert.Greater(rects[2].width,0);var from=w.WindowPoint(outer.position+new Vector2(156,72));
                // Screen-space minus the window GUI origin (includes native tab/title/scroll offsets).
                var dest=rects[2].center-w.FxWindowOrigin;
                w.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=from});w.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=dest,delta=dest-from});w.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=dest});
                var ch=tx.fx.Single(x=>x.channel==2);Assert.IsTrue(ch.enabled);Assert.AreEqual("@building.count",ch.formula);Assert.AreEqual(3,Pos(new SopCook(graph).Run().pieces.Last()).z);
            }finally{w.Close();}}
    }
}
