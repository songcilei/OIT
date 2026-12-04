using System.Collections;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public class SoloPreviewTests
    {
        [Test] public void PreviewTransfersBetweenHostsWithoutDestroyingEitherOutput()
        {
            var g=ScriptableObject.CreateInstance<SceneSopGraph>();
            var a=new GameObject("first").AddComponent<SceneSopHost>();var b=new GameObject("second").AddComponent<SceneSopHost>();
            try {
                a.graph=b.graph=g;var grid=g.Add(SopOp.Primitive,"grid",Vector2.zero);
                var scatter=g.Add(SopOp.ScatterSurface,"points",Vector2.zero,grid);
                g.Add(SopOp.SceneOutput,"output",Vector2.zero,grid);a.Generate();b.Generate();
                var first=a.Generated;var second=b.Generated;
                SceneSopPreview.Show(a,a.Inspect(grid.id));SceneSopPreview.Show(b,b.Inspect(scatter.id));
                Assert.IsNull(a.preview);Assert.False(SceneSopPreview.IsActive(a));Assert.True(SceneSopPreview.IsSoloNode(b,scatter.id));
                SceneSopPreview.Stop(a);Assert.True(SceneSopPreview.IsActive(b));
                SceneSopPreview.Stop(b);Assert.IsNull(b.preview);Assert.AreSame(first,a.Generated);Assert.AreSame(second,b.Generated);
            } finally {SceneSopPreview.Stop(a);SceneSopPreview.Stop(b);Object.DestroyImmediate(a.gameObject);Object.DestroyImmediate(b.gameObject);Object.DestroyImmediate(g);}
        }
        [UnityTest] public IEnumerator CopyPreviewShowsLastOf4101InstancesAndMarkers()
        {
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null) Assert.Ignore("Needs SceneView graphics");
            var g=ScriptableObject.CreateInstance<SceneSopGraph>(); var go=new GameObject("preview host"); var h=go.AddComponent<SceneSopHost>();h.generateOnEnable=false;h.graph=g;
            var view=ScriptableObject.CreateInstance<SceneView>();var tex=new Texture2D(128,128,TextureFormat.RGB24,false);int yellow=-1;float oldDiameter=SceneSopPreview.Diameter;
            void Grab(SceneView v) {
                if(v!=view || Event.current.type!=EventType.Repaint || !RenderTexture.active)return;
                var rt=RenderTexture.active;tex.ReadPixels(new Rect((rt.width-128)/2,(rt.height-128)/2,128,128),0,0);tex.Apply();
                yellow=tex.GetPixels32().Count(c=>c.r>80 && c.g>80 && c.b*1.8f<Mathf.Min(c.r,c.g));
            }
            IEnumerator Capture(){SceneView.duringSceneGui-=Grab;SceneView.duringSceneGui+=Grab;
                for(int i=0;i<2;i++){yellow=-1;double end=EditorApplication.timeSinceStartup+5;
                    while(yellow<0 && EditorApplication.timeSinceStartup<end){view.Repaint();yield return null;}Assert.GreaterOrEqual(yellow,0);}}
            try {
                var grid=g.Add(SopOp.Primitive,"grid",Vector2.zero);var scatter=g.Add(SopOp.ScatterSurface,"points",Vector2.zero,grid);scatter.count=4101;
                var box=g.Add(SopOp.Primitive,"box",Vector2.zero);box.shape=Shape.Box;
                var copy=g.Add(SopOp.CopyToPoints,"copy",Vector2.zero,scatter,box);
                var centre=go.transform.position=new Vector3(200,50,80);var away=Vector3.right*500;
                view.position=new Rect(100,100,600,460);view.ShowUtility();view.drawGizmos=true;view.showGrid=false;view.LookAt(centre,Quaternion.identity,5,true,true);
                var value=h.Inspect(copy.id);Assert.AreEqual(4101,value.pieces.Count);
                foreach(var piece in value.pieces)piece.frame=Matrix4x4.Translate(away);
                SceneSopPreview.Show(h,value);yield return Capture();Assert.Less(yellow,4,"offscreen baseline");
                value.pieces[4100].frame=Matrix4x4.identity;SceneSopPreview.Show(h,value);yield return Capture();Assert.Greater(yellow,12,"last wire instance missing");
                SceneSopPreview.Diameter=24;copy.inputs[1]=null;value=h.Inspect(copy.id);Assert.AreEqual(4101,value.points.Count);
                for(int i=0;i<value.points.Count;i++){var site=value.points[i];site.v.p=i==4100?Vector3.zero:away;value.points[i]=site;}
                SceneSopPreview.Show(h,value);yield return Capture();Assert.Greater(yellow,8,"last point sphere missing");
            } finally { SceneView.duringSceneGui-=Grab;SceneSopPreview.Stop(h);SceneSopPreview.Diameter=oldDiameter;view.Close();Object.DestroyImmediate(tex);Object.DestroyImmediate(go);Object.DestroyImmediate(g); }
        }

        [UnityTest] public IEnumerator ScatterSoloRestoresOutputAndKeepsPointScreenSize()
        {
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null) Assert.Ignore("Needs a SceneView graphics device");
            var g=ScriptableObject.CreateInstance<SceneSopGraph>();var go=new GameObject("solo preview QA");
            var h=go.AddComponent<SceneSopHost>();h.graph=g;
            var view=ScriptableObject.CreateInstance<SceneView>();var tex=new Texture2D(96,96,TextureFormat.RGB24,false);
            var material=new Material(Shader.Find(GraphicsSettings.currentRenderPipeline?"Universal Render Pipeline/Unlit":"Unlit/Color"));
            material.color=Color.red;var old=SceneSopPreview.Diameter;int reds=-1,yellows=-1;
            // The SceneView clears the scene colour before duringSceneGui to composite handles separately.
            // Sample scene geometry at camera completion, and sample sphere pixels in the later overlay pass.
            void SceneColour(Camera camera) {
                if(camera!=view.camera || !camera.targetTexture)return;
                var prev=RenderTexture.active;var rt=camera.targetTexture;
                try { RenderTexture.active=rt;tex.ReadPixels(new Rect((rt.width-96)/2,(rt.height-96)/2,96,96),0,0);tex.Apply();
                    reds=tex.GetPixels32().Count(c=>c.r>80 && c.g<c.r*.3f && c.b<c.r*.3f);
                } finally {RenderTexture.active=prev;}
            }
            void EndSRP(ScriptableRenderContext _,Camera camera)=>SceneColour(camera);
            Camera.onPostRender+=SceneColour;RenderPipelineManager.endCameraRendering+=EndSRP;
            void Grab(SceneView v) {
                if(v!=view || Event.current.type!=EventType.Repaint || !RenderTexture.active)return;
                var rt=RenderTexture.active;tex.ReadPixels(new Rect((rt.width-96)/2,(rt.height-96)/2,96,96),0,0);tex.Apply();var pixels=tex.GetPixels32();
                yellows=pixels.Count(c=>c.r>80 && c.g>80 && c.b*1.8f<Mathf.Min(c.r,c.g));
            }
            IEnumerator Capture() {
                SceneView.duringSceneGui-=Grab;SceneView.duringSceneGui+=Grab;
                for(int frame=0;frame<2;frame++) {
                    reds=-1;double end=EditorApplication.timeSinceStartup+5;
                    while(reds<0 && EditorApplication.timeSinceStartup<end){view.Repaint();yield return null;}Assert.GreaterOrEqual(reds,0);
                }
            }
            try {
                SopNode N(SopOp op,params SopNode[] inputs)=>g.Add(op,op.ToString(),Vector2.zero,inputs);
                var box=N(SopOp.Primitive);box.shape=Shape.Box;box.scale=Vector3.one*5;N(SopOp.SceneOutput,box);
                var grid=N(SopOp.Primitive);var scatter=N(SopOp.ScatterSurface,grid);scatter.count=1;
                h.transform.position=new Vector3(200,50,80);h.transform.localScale=new Vector3(2,3,1);
                h.Generate();var output=h.Generated;var renderer=output.GetComponentInChildren<MeshRenderer>();renderer.sharedMaterial=material;
                var sample=h.Inspect(scatter.id);var center=h.transform.TransformPoint(sample.points.Single().v.p);
                view.position=new Rect(100,100,600,460);view.ShowUtility();view.drawGizmos=true;view.showGrid=false;
                void Look(float zoom,bool ortho)=>view.LookAt(center,Quaternion.identity,zoom,ortho,true);
                Look(4,true);yield return Capture();Assert.Greater(reds,100,"Reference generated geometry not visible");
                SceneSopPreview.Diameter=18;SceneSopPreview.Show(h,sample);yield return Capture();
                Assert.Less(reds,4,"Generated geometry still visible in solo mode");int near=yellows;Assert.Greater(near,12);
                var previous=h.last;Look(36,true);yield return Capture();Assert.That(yellows,Is.InRange((int)(near*.75f),(int)(near*1.25f)+4));
                Look(18,false);yield return Capture();Assert.That(yellows,Is.InRange((int)(near*.65f),(int)(near*1.35f)+4));
                SceneSopPreview.Diameter=36;yield return Capture();Assert.Greater(yellows,near*2);Assert.AreSame(previous,h.last);
                Assert.True(output.activeSelf&&renderer.enabled);SceneSopPreview.Stop(h);Look(4,true);yield return Capture();
                Assert.Greater(reds,100);Assert.Less(yellows,4);Assert.AreSame(output,h.Generated);
            } finally {
                Camera.onPostRender-=SceneColour;RenderPipelineManager.endCameraRendering-=EndSRP;
                SceneView.duringSceneGui-=Grab;SceneSopPreview.Stop(h);SceneSopPreview.Diameter=old;
                view.Close();Object.DestroyImmediate(go);Object.DestroyImmediate(g);Object.DestroyImmediate(material);Object.DestroyImmediate(tex);
            }
        }
    }
}
