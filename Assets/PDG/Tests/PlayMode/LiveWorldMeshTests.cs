using System.Collections;
using NUnit.Framework;
using PdgWorld.Sop;
using UnityEngine;
using UnityEngine.TestTools;

namespace PdgWorld.PlayModeTests
{
    public sealed class LiveWorldMeshTests
    {
        [UnityTest]
        public IEnumerator MovingAParentUpdatesGeneratedGeometryWhilePlaying()
        {
            Assert.IsTrue(Application.isPlaying);
            var graph = ScriptableObject.CreateInstance<SceneSopGraph>();
            var root = new GameObject("Live Geo source");
            var host = new GameObject("Play Mode SOP Host").AddComponent<SceneSopHost>();
            var shape = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                shape.transform.SetParent(root.transform, false);
                shape.transform.localPosition = Vector3.right;
                host.transform.position = Vector3.up * 4;
                var geo = graph.Add(SopOp.GetGeo, "Live source", Vector2.zero);
                geo.liveWorldMesh = true;
                graph.Add(SopOp.SceneOutput, "Output", Vector2.right, geo);
                host.graph = graph; host.Bind(geo.id, root); host.Generate();
                var before = host.Generated;
                // Move throughout several polling and settle intervals: do not publish intermediate meshes.
                double movingUntil = Time.realtimeSinceStartupAsDouble + .8;
                while (Time.realtimeSinceStartupAsDouble < movingUntil)
                {
                    root.transform.position += Vector3.right * .05f;
                    yield return null;
                    Assert.AreSame(before,host.Generated,"Cooked during continuous motion");
                }
                root.transform.SetPositionAndRotation(new Vector3(6,1,-2), Quaternion.Euler(0,90,0));
                double limit = Time.realtimeSinceStartupAsDouble + 4;
                while (ReferenceEquals(before,host.Generated) && Time.realtimeSinceStartupAsDouble < limit) yield return null;
                Assert.AreNotSame(before,host.Generated,"LateUpdate did not publish the changed source");
                var mesh = host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh;
                Assert.Less(Vector3.Distance(host.transform.TransformPoint(mesh.bounds.center),shape.transform.position), .001f);
                yield return null;
                Assert.IsFalse(before,"Replaced root should be destroyed by end of frame");
                var settled = host.Generated;
                yield return new WaitForSecondsRealtime(.55f);
                Assert.AreSame(settled,host.Generated,"Repeated the settled cook");
                host.Clear(); root.transform.position += Vector3.right; yield return new WaitForSecondsRealtime(.25f);
                Assert.IsFalse(host.Generated);
            }
            finally {Object.Destroy(host.gameObject); Object.Destroy(root); Object.Destroy(graph);}
        }
    }
}
