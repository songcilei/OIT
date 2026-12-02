using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using PdgWorld.Sop;
using Object = UnityEngine.Object;

namespace PdgWorld.Editor
{
    // Standalone verification entry point. Open the actual shipped assets, never save test changes.
    public static class TestGenerateVerification
    {
        [Serializable]
        sealed class NodeStat
        {
            public string label, op;
            public string[] sources;
            public int points, curves, curveSamples, pieces, triangles;
        }

        [Serializable]
        sealed class Report
        {
            public string unity, device, scene, meshSHA256;
            public List<NodeStat> nodes = new List<NodeStat>();
            public double firstGenerateMs, secondGenerateMs;
            public int meshCount, vertices, triangles, changedPixels, width = 800, height = 600;
            public float minZ;
            public bool repeatIdentical, oldResourcesReleased, clearReleased, unrelatedObjectsIntact;
            public List<string> errors = new List<string>();
        }

        static void Require(bool condition, string reason)
        {
            if (!condition)
                throw new InvalidOperationException(reason);
        }

        static Color32[] Capture(Camera cam, int width, int height, string path)
        {
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var active = RenderTexture.active;
            var previous = cam.targetTexture;
            var t = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                cam.targetTexture = rt;
                var req = new RenderPipeline.StandardRequest
                {
                    destination = rt
                };
                if (GraphicsSettings.currentRenderPipeline && RenderPipeline.SupportsRenderRequest(cam, req))
                    RenderPipeline.SubmitRenderRequest(cam, req);
                else
                    cam.Render();
                RenderTexture.active = rt;
                t.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                t.Apply();
                if (path != null)
                    File.WriteAllBytes(path, t.EncodeToPNG());
                return t.GetPixels32();
            }
            finally
            {
                cam.targetTexture = previous;
                RenderTexture.active = active;
                Object.DestroyImmediate(t);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        static string Fingerprint(Mesh[] meshes)
        {
            using (var sha = SHA256.Create())
            using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write))
            using (var w = new BinaryWriter(stream))
            {
                w.Write(meshes.Length);
                foreach (var m in meshes)
                {
                    w.Write(m.vertexCount);
                    foreach (var v in m.vertices)
                    {
                        w.Write(v.x);
                        w.Write(v.y);
                        w.Write(v.z);
                    }

                    foreach (var v in m.normals)
                    {
                        w.Write(v.x);
                        w.Write(v.y);
                        w.Write(v.z);
                    }

                    foreach (var col in m.colors)
                    {
                        w.Write(col.r);
                        w.Write(col.g);
                        w.Write(col.b);
                        w.Write(col.a);
                    }

                    foreach (var v in m.uv)
                    {
                        w.Write(v.x);
                        w.Write(v.y);
                    }

                    var tris = m.triangles;
                    w.Write(tris.Length);
                    foreach (var i in tris)
                        w.Write(i);
                }

                w.Flush();
                stream.FlushFinalBlock();
                return BitConverter.ToString(sha.Hash).Replace("-", "");
            }
        }

        public static void Batch()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Use -batchmode in a separate project instance");
            string dir = Environment.GetEnvironmentVariable("PDG_SOP_REPORT") ?? Path.GetFullPath("SopEvidence");
            Directory.CreateDirectory(dir);
            var r = new Report
            {
                unity = Application.unityVersion,
                device = SystemInfo.graphicsDeviceName,
                scene = TestGenerateExample.ScenePath
            };
            void Collect(string msg, string stack, LogType type)
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                    r.errors.Add(msg);
            }

            Application.logMessageReceived += Collect;
            try
            {
                var scene = EditorSceneManager.OpenScene(r.scene);
                var host = scene.GetRootGameObjects().Select(x => x.GetComponent<SceneSopHost>()).Single(x => x);
                Require(host.graph == AssetDatabase.LoadAssetAtPath<SceneSopGraph>(TestGenerateExample.GraphPath), "Scene does not reference the shipped graph");
                SceneSopWindow.Open(host.graph);
                var sentinel = new GameObject("Unrelated QA object");
                var cam = Camera.main;
                var timer = Stopwatch.StartNew();
                host.Generate();
                timer.Stop();
                r.firstGenerateMs = timer.Elapsed.TotalMilliseconds;
                var names = host.graph.nodes.ToDictionary(n => n.id, n => n.label);
                foreach (var n in host.graph.nodes)
                {
                    var v = host.last.results[n.id];
                    r.nodes.Add(new NodeStat { label = n.label, op = n.op.ToString(), sources = n.inputs.Where(s => !string.IsNullOrEmpty(s)).Select(s => names[s]).ToArray(), points = v.points.Count, curves = v.curves.Count, curveSamples = v.curves.Sum(x => x.Length), pieces = v.pieces.Count, triangles = v.pieces.Sum(p => p.parts.Sum(m => m.tri.Length / 3)) });
                }

                var root = host.Generated;
                Mesh[] Meshes() => host.Generated.GetComponentsInChildren<MeshFilter>().Select(f => f.sharedMesh).ToArray();
                var first = Meshes();
                r.meshCount = first.Length;
                r.vertices = first.Sum(m => m.vertexCount);
                r.triangles = first.Sum(m => m.triangles.Length / 3);
                r.minZ = first.Min(m => m.vertices.Min(v => v.z));
                r.meshSHA256 = Fingerprint(first);
                Require(r.minZ >= -5.0001f && r.triangles > 0, "Clip/mesh invariant");
                var visible = Capture(cam, r.width, r.height, Path.Combine(dir, "TestGenerate.png"));
                root.SetActive(false);
                var hidden = Capture(cam, r.width, r.height, null);
                root.SetActive(true);
                for (int i = 0; i < visible.Length; i++)
                    if (Math.Abs(visible[i].r - hidden[i].r) + Math.Abs(visible[i].g - hidden[i].g) + Math.Abs(visible[i].b - hidden[i].b) > 24)
                        r.changedPixels++;
                Require(r.changedPixels > 5000, "Generated geometry not visible to camera");
                timer.Restart();
                host.Generate();
                timer.Stop();
                r.secondGenerateMs = timer.Elapsed.TotalMilliseconds;
                var second = Meshes();
                r.repeatIdentical = r.meshSHA256 == Fingerprint(second);
                r.oldResourcesReleased = !root && first.All(m => !m) && host.transform.childCount == 1;
                Require(r.repeatIdentical && r.oldResourcesReleased, "Update differs or left stale output");
                root = host.Generated;
                host.Clear();
                r.clearReleased = !root && !host.Generated && second.All(m => !m) && host.transform.childCount == 0;
                r.unrelatedObjectsIntact = sentinel && cam && host && host.graph;
                Require(r.clearReleased && r.unrelatedObjectsIntact, "Clear damaged or leaked objects");
                Require(r.errors.Count == 0, "Unity errors during smoke check");
            }
            finally
            {
                Application.logMessageReceived -= Collect;
                File.WriteAllText(Path.Combine(dir, "TestGenerate.json"), JsonUtility.ToJson(r, true));
            }
        }
    }
}
