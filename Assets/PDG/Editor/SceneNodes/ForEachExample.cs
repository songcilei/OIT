using System.IO;
using PdgWorld.Sop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PdgWorld.Editor
{
    public static class ForEachExample
    {
        public const string GraphPath="Assets/PDG/Samples/ForEachPieces.asset", ScenePath="Assets/PDG/Samples/ForEachPieces.unity";
        [MenuItem("Tools/PDG/Open ForEach Pieces Demo")]
        public static void Open()
        {
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
            var host=Object.FindObjectOfType<SceneSopHost>(); host.Generate(); SceneSopWindow.OpenForHost(host);
            SceneView.lastActiveSceneView?.LookAt(new Vector3(2.5f,0,0),Quaternion.Euler(23,-22,0),7);
        }
        public static void Build()
        {
            if(File.Exists(GraphPath)||File.Exists(ScenePath)) throw new IOException("Refusing to overwrite the ForEach sample");
            var g=ScriptableObject.CreateInstance<SceneSopGraph>();
            SopNode Add(SopOp op,int x,int y,params SopNode[] inputs)=>g.Add(op,op.ToString(),new Vector2(220*x,145*y),inputs);
            var box=Add(SopOp.Primitive,0,0); box.shape=Shape.Box; box.label="Box";
            var split=Add(SopOp.SplitFaces,1,0,box);
            var explode=Add(SopOp.ExplodedView,2,0,split);
            var classes=Add(SopOp.Connectivity,3,0,explode);
            var begin=g.AddLoop(new Vector2(0,210),out var end); begin.loopMode=LoopMode.IntegerClass; begin.inputs[0]=classes.id;
            var move=g.Add(SopOp.Transform,"Transform · X by Iteration",new Vector2(210,210),begin);
            move.counterWires=new[]{new CounterWire{beginId=begin.id,output=LoopParameter.Iteration,input=CounterInput.Translate}}; end.inputs[0]=move.id;
            g.Add(SopOp.SceneOutput,"SceneOutput",new Vector2(660,210),end);
            AssetDatabase.CreateAsset(g,GraphPath); AssetDatabase.SaveAssets();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects,NewSceneMode.Single);
            var host=new GameObject("ForEach Pieces · Scene SOP").AddComponent<SceneSopHost>(); host.graph=g; host.useVertexColors=true;
            var cam=Camera.main; cam.transform.position=new Vector3(5,4,-9); cam.transform.LookAt(new Vector3(2.5f,0,0)); cam.orthographic=true;cam.orthographicSize=3.5f;
            if(!EditorSceneManager.SaveScene(scene,ScenePath)) throw new IOException("Could not save ForEach scene");
        }
    }
}
