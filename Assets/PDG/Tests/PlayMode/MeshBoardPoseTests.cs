using System.Collections;
using NUnit.Framework;
using PdgWorld.Sop;
using UnityEngine;
using UnityEngine.TestTools;

namespace PdgWorld.PlayModeTests
{
    public class MeshBoardPoseTests
    {
        [UnityTest] public IEnumerator ReBakeTracksBonePoseAndSnapshotSurvivesSourceRemoval()
        {
            var graph=ScriptableObject.CreateInstance<SceneSopGraph>();var go=new GameObject("host");var parent=new GameObject("source");var mesh=new Mesh();
            try {
                go.SetActive(false);var host=go.AddComponent<SceneSopHost>();host.generateOnEnable=false;host.graph=graph;go.SetActive(true);
                var source=graph.Add(SopOp.SetLayerFromMeshBlackBoard,"mesh",Vector2.zero);var board=graph.Add(SopOp.GlobalBlackboard,"board",Vector2.zero,source);
                var read=graph.Add(SopOp.GetBlackboard,"read",Vector2.zero);host.Bind(source.id,parent);
                var bone=new GameObject("bone").transform;bone.SetParent(parent.transform,false);
                mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.forward};mesh.triangles=new[]{0,1,2};
                var weight=new BoneWeight{boneIndex0=0,weight0=1};mesh.bindposes=new[]{Matrix4x4.identity};mesh.boneWeights=new[]{weight,weight,weight};
                var skin=parent.AddComponent<SkinnedMeshRenderer>();skin.bones=new[]{bone};skin.rootBone=bone;skin.sharedMesh=mesh;skin.updateWhenOffscreen=true;
                WorldBoardMask Read()=>new SopCook(graph,host).Run(read.id).mask;
                BoardBake.Bake(graph,board,host);Assert.True(Read().Contains(Vector3.zero));
                bone.localPosition=Vector3.right*4;Assert.False(Read().Contains(Vector3.right*4));
                BoardBake.BakeLayer(graph,board,read.read.layerId,host);Assert.False(Read().Contains(Vector3.zero));
                Object.Destroy(parent);yield return null;Assert.True(Read().Contains(Vector3.right*4));
            } finally {Object.Destroy(go);if(parent)Object.Destroy(parent);Object.Destroy(graph);Object.Destroy(mesh);}
        }
    }
}
