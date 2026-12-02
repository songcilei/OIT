using System.Collections;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Sop;
using UnityEngine;
using UnityEngine.TestTools;

namespace PdgWorld.PlayModeTests
{
    public sealed class BakedBlackboardHostTests
    {
        [UnityTest] public IEnumerator RepeatedWorldGenerationReadsOnlyPublishedMask()
        {
            var graph=ScriptableObject.CreateInstance<SceneSopGraph>();var go=new GameObject("Baked board host");
            try
            {
                var host=go.AddComponent<SceneSopHost>();host.graph=graph;host.Clear();
                SopNode N(SopOp op,params SopNode[] src)=>graph.Add(op,op.ToString(),Vector2.zero,src);
                var source=N(SopOp.SetLayerBlackboard);var board=N(SopOp.GlobalBlackboard,source);var get=N(SopOp.GetBlackboard);
                var surface=N(SopOp.Primitive);var scatter=N(SopOp.ScatterSurface,surface,get);scatter.count=24;
                var box=N(SopOp.Primitive);box.shape=Shape.Box;N(SopOp.SceneOutput,N(SopOp.CopyToPoints,scatter,box));
                source.paint.Set(Vector2Int.zero,false);BoardBake.Bake(graph,board);host.Generate();
                var positions=host.last.results[scatter.id].points.Select(p=>p.v.p).ToArray();Assert.AreEqual(24,positions.Length);
                var first=host.last.results[get.id].mask.Layer;source.paint.marks.Clear();yield return null;host.Generate();
                Assert.AreSame(first,host.last.results[get.id].mask.Layer);CollectionAssert.AreEqual(positions,host.last.results[scatter.id].points.Select(p=>p.v.p));
                Assert.NotNull(host.Generated.GetComponentInChildren<MeshFilter>());
                BoardBake.Bake(graph,board);host.Generate();Assert.IsEmpty(host.last.results[scatter.id].points);
                Assert.IsNull(host.Generated.GetComponentInChildren<MeshFilter>());host.Clear();Assert.IsFalse(host.Generated);
            }
            finally {Object.Destroy(go);Object.Destroy(graph);}
        }
    }
}
