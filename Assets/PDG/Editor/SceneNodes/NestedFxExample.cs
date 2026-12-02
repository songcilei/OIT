using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using PdgWorld.Sop;

namespace PdgWorld.Editor
{
    public static class NestedFxExample
    {
        public const string GraphPath="Assets/PDG/Samples/NestedLoopFx.asset", ScenePath="Assets/PDG/Samples/NestedLoopFx.unity";
        [MenuItem("Tools/PDG/Open Nested Loop FX Demo")]
        public static void Open()
        {
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            EditorSceneManager.OpenScene(ScenePath);var host=Object.FindObjectOfType<SceneSopHost>();host.Generate();SceneSopWindow.OpenForHost(host);
            SceneView.lastActiveSceneView?.LookAt(new Vector3(6,2,0),Quaternion.Euler(20,-15,0),12);
        }
        public static void Build()
        {
            if(File.Exists(GraphPath)||File.Exists(ScenePath))throw new IOException("Refusing to overwrite nested sample");
            var g=ScriptableObject.CreateInstance<SceneSopGraph>();
            SopNode N(SopOp op,string name,int x,int y,params SopNode[] src)=>g.Add(op,name,new Vector2(x,y),src);
            var slab=N(SopOp.Primitive,"Floor slab",0,0);slab.shape=Shape.Box;slab.scale=new Vector3(3,.7f,2);slab.color=new Color(.22f,.68f,.76f);
            var three=N(SopOp.Merge,"3 buildings",215,0,slab,slab,slab);
            var cls=N(SopOp.Connectivity,"Floor counts: 2, 3, 4",430,0,three);cls.classStart=2;
            var outer=g.AddLoop(new Vector2(0,220),out var eo);outer.label="Building";outer.loopMode=LoopMode.IntegerClass;outer.inputs[0]=cls.id;eo.position=new Vector2(930,245);eo.label="Building End";
            var center=N(SopOp.ExtractCentroid,"Origin",215,245,outer);
            var points=N(SopOp.PointReplicate,"Floor slots",430,245,center);points.scale=Vector3.zero;
            points.counterWires=new[]{new CounterWire{input=CounterInput.Count,output=LoopParameter.Value,beginId=outer.id}};
            var copies=N(SopOp.CopyToPoints,"Floor pieces",650,245,points,slab);
            var inner=g.AddLoop(new Vector2(225,475),out var ei);inner.label="Floor";inner.inputs[0]=copies.id;ei.label="Floor End";ei.position=new Vector2(650,475);
            var tx=N(SopOp.Transform,"Place floor (fx)",435,475,inner);ei.inputs[0]=tx.id;eo.inputs[0]=ei.id;
            tx.aliases=new[]{new LoopAlias{name="building",beginId=outer.id}};
            tx.fx=new[]{new FxChannel{channel=0,enabled=true,formula="@building.iteration * 6"},new FxChannel{channel=1,enabled=true,formula="@iteration * 1.5"},new FxChannel{channel=4,enabled=true,formula="30 * @iteration / max(@count, 1)"}};
            N(SopOp.SceneOutput,"Output",1140,245,eo);AssetDatabase.CreateAsset(g,GraphPath);AssetDatabase.SaveAssets();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects,NewSceneMode.Single);var host=new GameObject("Buildings · Scene SOP").AddComponent<SceneSopHost>();host.graph=g;host.useVertexColors=true;
            var cam=Camera.main;cam.transform.position=new Vector3(10,9,-18);cam.transform.LookAt(new Vector3(6,2,0));cam.orthographic=true;cam.orthographicSize=6;
            if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException("Could not save nested sample");
        }
    }
}
