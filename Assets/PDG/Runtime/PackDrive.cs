using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace PdgWorld
{
    // Starts only on explicit request. Bake goes to its own run directory, never to the published pack.
    [DefaultExecutionOrder(-900)]
    public sealed class PackDrive : MonoBehaviour
    {
        [Serializable]
        public sealed class Minute
        {
            public double seconds, tickP95, tickMax, frameMax, meshCreateMs, uploadMs, objectMs, packReadMs;
            public long reads, generated, peakUnity, peakManaged, lastUnity;
            public int maxResident;
            public double frameP95, frameP99;
            public long reservedPeak;
        }

        [Serializable]
        public sealed class Result
        {
            public string tool, unity, device, error, utc;
            public int tiles, size, seconds, detailRadius, tilesVisited;
            public int radius, workers;
            public PhaseMetrics coldWindow;
            public double coldSettledMs;
            public bool existingPack;
            public double bakeSeconds;
            public double firstTerrainCameraMs = -1;
            public long packBytes;
            public bool passed;
            public List<Minute> samples = new List<Minute>();
        }

        public static PackDrive Active { get; private set; }
        public static string LastReport { get; private set; }
        public double StreamingElapsedMs => clock.Elapsed.TotalMilliseconds;

        WorldHost h, source;
        Camera cameraRef;
        readonly List<double> frames = new List<double>();
        readonly HashSet<int> visited = new HashSet<int>();
        Stopwatch bakeClock = new Stopwatch();
        Vector3 oldPos;
        Quaternion oldRot;
        bool oldEnabled, firstSeen, running, done;
        Result result;
        string folder;
        Task bake;
        CancellationTokenSource cancel;
        Stopwatch clock = new Stopwatch();
        double lastFrame, lastBlock, motionStart = -1;
        int peakResident;
        long peakManaged;
        double maxFrame;
        readonly List<WorldTickSample> samples = new List<WorldTickSample>(8192);
        public static void Begin(WorldHost source, string directory, int seconds = 1800, int tiles = 32) => StartDrive(source, directory, seconds, tiles, null);
        public static void BeginPack(WorldHost source, string existingPack, string directory, int seconds = 1800) => StartDrive(source, directory, seconds, 2, Path.GetFullPath(existingPack));
        static void StartDrive(WorldHost source, string directory, int seconds, int tiles, string existing)
        {
            if (!Application.isPlaying || Active || !source || existing == null && !source.graph || !Camera.main)
                throw new InvalidOperationException("Requires Play mode, a host, a MainCamera and either a source graph or an existing pack");
            if (seconds < 1 || tiles < 2 || tiles > 128)
                throw new ArgumentOutOfRangeException();
            var run = new GameObject("PDG pack drive").AddComponent<PackDrive>();
            Active = run;
            LastReport = null;
            try
            {
                run.Init(source, directory, seconds, tiles, existing);
            }
            catch
            {
                run.Clean();
                Destroy(run.gameObject);
                throw;
            }
        }

        void Init(WorldHost s, string directory, int seconds, int tiles, string existing)
        {
            source = s;
            oldEnabled = s.enabled;
            cameraRef = Camera.main;
            oldPos = cameraRef.transform.position;
            oldRot = cameraRef.transform.rotation;
            folder = Path.Combine(directory, "drive-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            result = new Result
            {
                utc = DateTime.UtcNow.ToString("o"),
                device = SystemInfo.graphicsDeviceName,
                unity = Application.unityVersion,
                tool = PdgVersion.Tool,
                seconds = seconds,
                existingPack = existing != null
            };
            GameObject prefab = null; string prefabGuid = null;
            string pack = existing ?? Path.Combine(folder, "drive.pdgw");
            if (existing != null)
            {
                using (var index = new PageStore.Pack(pack))
                {
                    result.tiles = index.tiles;
                    result.size = index.size;
                }

                bake = Task.CompletedTask;
            }
            else
            {
                var g = Instantiate(s.graph);
                WorldPlan plan;
                Color tint = g.foliage;
                try
                {
                    g.tiles = tiles;
                    plan = new WorldPlan(g);
                    prefab = plan.prefab; prefabGuid = plan.prefabGuid;
                }
                finally
                {
                    Destroy(g);
                }

                result.tiles = tiles;
                result.size = plan.size;
                string cache = Path.Combine(folder, "cache");
                bakeClock.Start();
                cancel = new CancellationTokenSource();
                var token = cancel.Token;
                bake = Task.Run(() => PageStore.Bake(plan, tint, pack, cache, token), token);
            }

            source.enabled = false;
            var go = new GameObject("Pack only");
            go.SetActive(false);
            go.transform.SetParent(transform);
            h = go.AddComponent<WorldHost>();
            h.diagnosticPrefab = prefab; h.diagnosticPrefabGuid = prefabGuid;
            h.bakedOnly = true;
            h.packOverride = pack;
            h.focus = cameraRef.transform;
            h.urpMaterial = s.urpMaterial;
            h.radius = s.radius;
            result.radius = h.radius;
            result.workers = s.workers;
            h.inFlightMiB = s.inFlightMiB;
            h.detailRadius = s.detailRadius;
            result.detailRadius = h.detailRadius;
            h.terrainCollision = true;
            h.workers = s.workers;
            h.submitMs = s.submitMs;
            h.uploadMiB = s.uploadMiB;
            h.Sampled += Sample;
            RenderPipelineManager.endCameraRendering += Rendered;
        }

        void Rendered(ScriptableRenderContext _, Camera c)
        {
            if (!running || firstSeen || c != cameraRef || !h || h.Resident == 0)
                return;
            if (h.TerrainInView(c))
            {
                result.firstTerrainCameraMs = clock.Elapsed.TotalMilliseconds;
                firstSeen = true;
            }
        }

        void Update()
        {
            if (done || bake == null)
                return;
            try
            {
                if (!running)
                {
                    if (!bake.IsCompleted)
                        return;
                    bake.GetAwaiter().GetResult();
                    result.bakeSeconds = bakeClock.Elapsed.TotalSeconds;
                    result.packBytes = new FileInfo(h.PackPath).Length;
                    running = true;
                    clock.Start();
                    h.gameObject.SetActive(true);
                }

                double now = clock.Elapsed.TotalSeconds;
                if (lastFrame > 0)
                    frames.Add((now - lastFrame) * 1000);
                maxFrame = Math.Max(maxFrame, (now - lastFrame) * 1000);
                lastFrame = now;
                int side = result.tiles;
                if (motionStart < 0 && h.IsSettled && samples.Count > 0)
                {
                    motionStart = now;
                    result.coldSettledMs = now * 1000;
                    result.coldWindow = PhaseMetrics.Summarize("pack startup", samples);
                }

                float walk = side <= 1 ? 0 : Mathf.PingPong((float)(motionStart < 0 ? 0 : now - motionStart) * 6, side * side - 1);
                int row = Math.Min(side - 1, (int)walk / side);
                float col = walk - row * side, z = row + Mathf.Max(0, col - (side - 1));
                float x = Mathf.Min(side - 1, col);
                if ((row & 1) != 0)
                    x = side - 1 - x;
                visited.Add(Mathf.RoundToInt(z) * side + Mathf.RoundToInt(x));
                cameraRef.transform.SetPositionAndRotation(new Vector3((x + .5f) * result.size, result.size, (z + .5f) * result.size), Quaternion.Euler(66, row == side - 1 ? 180 : 0, 0));
                if (h.Error != null)
                    End(h.Error);
                else if (motionStart < 0 && now > 60)
                    End("Cold window did not settle");
                else if (motionStart >= 0 && now - motionStart >= result.seconds)
                    End(!firstSeen ? "No terrain observed in camera" : null);
            }
            catch (Exception e)
            {
                End(e.GetBaseException().Message);
            }
        }

        void Sample(WorldTickSample row)
        {
            samples.Add(row);
            peakResident = Math.Max(peakResident, h.Resident);
            peakManaged = Math.Max(peakManaged, GC.GetTotalMemory(false));
            if (clock.Elapsed.TotalSeconds - lastBlock >= 60)
                Flush();
        }

        void Flush()
        {
            if (samples.Count == 0)
                return;
            var m = PhaseMetrics.Summarize("drive", samples);
            frames.Sort();
            double F(double q) => frames.Count == 0 ? 0 : frames[Math.Max(0, (int)Math.Ceiling(q * frames.Count) - 1)];
            result.tilesVisited = visited.Count;
            result.samples.Add(new Minute { frameP95 = F(.95), frameP99 = F(.99), reservedPeak = m.peakReservedBytes, seconds = clock.Elapsed.TotalSeconds, tickP95 = m.tickP95Ms, tickMax = m.tickMaxMs, frameMax = maxFrame, meshCreateMs = m.meshCreateTotalMs, uploadMs = m.meshUploadTotalMs, objectMs = m.sceneCreateTotalMs, packReadMs = m.packReadTotalMs, reads = m.disk, generated = m.generated, peakUnity = m.peakUnityAllocatedBytes, lastUnity = samples[samples.Count - 1].unityAllocatedBytes, peakManaged = peakManaged, maxResident = peakResident });
            frames.Clear();
            samples.Clear();
            lastBlock = clock.Elapsed.TotalSeconds;
            maxFrame = 0;
            peakResident = 0;
            peakManaged = 0;
            File.WriteAllText(Path.Combine(folder, "checkpoint.json"), JsonUtility.ToJson(result, true));
        }

        public void End(string error)
        {
            if (done)
                return;
            done = true;
            try
            {
                Flush();
                result.error = error;
                result.passed = error == null;
                LastReport = Path.Combine(folder, "result.json");
                File.WriteAllText(LastReport, JsonUtility.ToJson(result, true));
                UnityEngine.Debug.Log("PDG drive: " + LastReport);
            }
            finally
            {
                Clean();
                Destroy(gameObject);
            }
        }

        void Clean()
        {
            RenderPipelineManager.endCameraRendering -= Rendered;
            if (cancel != null)
            {
                cancel.Cancel();
                var c = cancel;
                if (bake != null)
                    bake.ContinueWith(t =>
                    {
                        var ignored = t.Exception;
                        c.Dispose();
                    });
                else
                    c.Dispose();
                cancel = null;
            }

            if (h)
            {
                h.Sampled -= Sample;
                h.enabled = false;
            }

            if (cameraRef)
                cameraRef.transform.SetPositionAndRotation(oldPos, oldRot);
            if (source)
                source.enabled = oldEnabled;
            if (Active == this)
                Active = null;
        }

        void OnDisable()
        {
            if (Active == this && !done && result != null)
                End("Stopped");
        }
    }
}

