using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PdgWorld.Sop
{
    [ExecuteAlways]
    public sealed class SceneSopHost : MonoBehaviour
    {
        [Serializable]
        public sealed class Link
        {
            public string node;
            public GameObject source;
        }

        public SceneSopGraph graph;
        public List<Link> bindings = new List<Link>();
        public bool generateOnEnable = true, useVertexColors;
        [NonSerialized]
        public SopCook last;
        [NonSerialized]
        public string error, preview;
        internal readonly SopIssues issues=new SopIssues();
        GameObject generated;
        readonly List<Mesh> owned = new List<Mesh>();
        Material vertexMaterial;
        bool pending;
        readonly LiveGeoWatch outputWatch = new LiveGeoWatch(), previewWatch = new LiveGeoWatch();
        const double LivePollInterval = .1, LiveSettleDelay = .25;
        double nextLiveCheck, settleAfter;
        uint meshRevision;
        // For procedural writers which change data inside the same Mesh object in place.
        public void NotifyLiveMeshChanged() { unchecked { meshRevision++; } }
        public GameObject Generated => generated;
#if UNITY_EDITOR
        // Published marker positions only; no scene objects, Game camera renderers, or editor recooks.
        internal static readonly HashSet<SceneSopHost> MarkerHosts=new HashSet<SceneSopHost>();
        internal Vector3[] markerPositions;
        internal const int MarkerLimit=4000;
#endif

        public GameObject Binding(string id)
        {
            foreach (var link in bindings) if (link.node == id) return link.source;
            return null;
        }
        public void Bind(string id, GameObject go)
        {
            var l = bindings.Find(x => x.node == id);
            if (l == null)
                bindings.Add(new Link { node = id, source = go });
            else
                l.source = go;
        }

        void OnEnable()
        {
            pending = generateOnEnable;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += EditorLiveTick;
#endif
        }

#if UNITY_EDITOR
        void EditorLiveTick()
        {
            if (!Application.isPlaying && !UnityEditor.EditorApplication.isCompiling && !UnityEditor.EditorApplication.isUpdating)
                PollLiveSources(Time.realtimeSinceStartupAsDouble, LiveGeoSceneGesture.Active);
        }
#endif
        void LateUpdate()
        {
            if (!Application.isPlaying) return;
#if UNITY_EDITOR
            PollLiveSources(Time.realtimeSinceStartupAsDouble, LiveGeoSceneGesture.Active);
#else
            PollLiveSources(Time.realtimeSinceStartupAsDouble, false);
#endif
        }

        internal void PollLiveSources(double now, bool gestureActive)
        {
            if (!graph || (!outputWatch.Armed && !previewWatch.Armed)) return;
            if (now < nextLiveCheck) return;
            nextLiveCheck = now + LivePollInterval;
            // Sample both watches even if the first changes. One quiet period covers all inputs.
            if (outputWatch.Observe(this, meshRevision) | previewWatch.Observe(this, meshRevision))
                settleAfter = now + LiveSettleDelay;
            bool outputChanged = outputWatch.Pending;
            if ((!outputChanged && !previewWatch.Pending) || gestureActive || now < settleAfter) return;
            outputWatch.Consume();
            previewWatch.Consume();
            string id = preview;
            int? iteration = inspectedIteration;
            try
            {
                if (outputChanged) Generate();
                if (id != null)
                {
                    if (iteration.HasValue) InspectIteration(id, iteration.Value);
                    else if (outputChanged && last.results.ContainsKey(id)) SetPreview(last, id);
                    else Inspect(id);
                }
                error = null;
            }
            catch (Exception e) { error = e.Message; } // Keep the last valid output; retry on a new source change.
#if UNITY_EDITOR
            UnityEditor.SceneView.RepaintAll();
#endif
        }

        void Update()
        {
            if (pending && graph)
            {
                pending = false;
                try
                {
                    Generate();
                }
                catch (Exception e)
                {
                    Debug.LogError(e.Message, this);
                }
            }
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorLiveTick;
#endif
            Clear();
        }

        static void Drop(Object o)
        {
            if (!o)
                return;
            if (Application.isPlaying)
                Destroy(o);
            else
                DestroyImmediate(o);
        }

        void Release()
        {
#if UNITY_EDITOR
            MarkerHosts.Remove(this);markerPositions=null;
#endif
            if (generated)
                generated.SetActive(false);
            Drop(generated);
            generated = null;
            foreach (var m in owned)
                Drop(m);
            owned.Clear();
            Drop(vertexMaterial);
            vertexMaterial = null;
        }

        public void Clear()
        {
            pending = false;
            outputWatch.Clear();
            issues.Clear();
            previewWatch.Clear();
            Release();
            last = null;
            preview = null; IterationPreview = null; inspectedIteration = null;
            error = null;
        }

        int? inspectedIteration;
        public Value IterationPreview { get; private set; }
        public Value InspectIteration(string endId, int iteration)
        {
            var cook = new SopCook(graph, this);
            Value v;
            try {v=cook.PreviewIteration(endId,iteration);issues.Resolve(graph,endId);}
            catch(Exception e){issues.Fail(graph,endId,e,endId);throw;}
            SetPreview(cook, endId);
            IterationPreview = v;
            inspectedIteration = iteration;
            return v;
        }

        public Value Inspect(string id)
        {
            var cook = new SopCook(graph, this);
            Value v;
            try {v=cook.Run(id);issues.Resolve(graph,id);}
            catch(Exception e){issues.Fail(graph,id,e,id);throw;}
            SetPreview(cook,id);
            return v;
        }

        internal void EndInspection()
        {
            preview=null;IterationPreview=null;inspectedIteration=null;previewWatch.Clear();
        }
        internal int? PreviewIterationIndex => inspectedIteration;
        void SetPreview(SopCook cook, string id)
        {
            pending = false;
            last = cook;
            IterationPreview = null;
            inspectedIteration = null;
            preview = id;
            previewWatch.Track(this, cook, id, meshRevision);
        }

        public void Generate()
        {
            pending = false;
            var cook = new SopCook(graph, this);
            GameObject next = null;
            var meshes = new List<Mesh>();
            Material fallback = null;
            try
            {
                if (!graph.nodes.Any(n => n.id == graph.output && n.op == SopOp.SceneOutput))
                    throw new InvalidOperationException("No active SceneOutput. Connect the final geometry to SceneOutput and select 'Use as scene output'. For scatter points, use CopyToPoints with a prototype first.");
                var value = cook.Run();
                if(value.pieces.Count!=0){
                    var sh=Resources.Load<Shader>("PDGVertexColor");
                    if(!sh)throw new InvalidOperationException("Missing PDGVertexColor shader");
                    fallback=new Material(sh){hideFlags=HideFlags.HideAndDontSave};
                }
                next = new GameObject("PDG · " + graph.name)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                next.AddComponent<SceneSopOutputMarker>();
                next.SetActive(false);
                next.transform.SetParent(transform, false);
                foreach (var batch in value.Parts().GroupBy(p => !useVertexColors && p.mat ? p.mat : fallback))
                {
                    var vertices = new List<Vector3>();
                    var normals = new List<Vector3>();
                    var colors = new List<Color>();
                    var uv = new List<Vector2>();
                    var indices = new List<int>();
                    foreach (var p in batch)
                    {
                        int start = vertices.Count;
                        foreach (var v in p.v)
                        {
                            vertices.Add(v.p);
                            normals.Add(v.n);
                            colors.Add(v.cd);
                            uv.Add(v.uv);
                        }

                        foreach (int ix in p.tri)
                            indices.Add(start + ix);
                    }

                    if (indices.Count == 0)
                        continue;
                    var m = new Mesh
                    {
                        name = "SOP result",
                        hideFlags = HideFlags.HideAndDontSave,
                        indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
                    };
                    meshes.Add(m);
                    m.SetVertices(vertices);
                    m.SetColors(colors);
                    m.SetUVs(0, uv);
                    m.SetTriangles(indices, 0);
                    if (normals.Any(x => x.sqrMagnitude < .001f))
                    {
                        m.RecalculateNormals();
                        var derived = m.normals;
                        for (int i = 0; i < normals.Count; i++)
                            if (normals[i].sqrMagnitude < .001f)
                                normals[i] = derived[i];
                    }

                    m.SetNormals(normals);
                    var go = new GameObject(batch.Key.name)
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    go.transform.SetParent(next.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = m;
                    go.AddComponent<MeshRenderer>().sharedMaterial = batch.Key;
                }

                Release();
                generated = next;
                next = null;
                owned.AddRange(meshes);
                meshes.Clear();
                vertexMaterial = fallback;
                fallback = null;
                generated.SetActive(true);
#if UNITY_EDITOR
                if(value.points.Count!=0){markerPositions=new Vector3[Mathf.Min(value.points.Count,MarkerLimit)];
                    for(int i=0;i<markerPositions.Length;i++)markerPositions[i]=value.points[i].v.p;MarkerHosts.Add(this);}
                UnityEditor.SceneView.RepaintAll();
#endif
                issues.Resolve(graph,"generate");
                last = cook;
                outputWatch.Track(this, cook, graph.output, meshRevision);
                previewWatch.Clear();
                preview = null; IterationPreview = null; inspectedIteration = null;
                error = null;
            }
            catch (Exception e)
            {
                issues.Fail(graph,"generate",e);
                // A missing live source can be rebound, or receive a MeshFilter later.
                outputWatch.Track(this, cook, graph.output, meshRevision);
                error = e.Message;
                throw;
            }
            finally
            {
                Drop(next);
                foreach (var m in meshes)
                    Drop(m);
                Drop(fallback);
            }
        }

    }
}
