using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld
{
    // Play-mode only. Runs on a private graph, camera, host and cache; never edits the selected scene assets.
    [DefaultExecutionOrder(-1000)]
    public sealed class WorldBenchmark : MonoBehaviour
    {
        [Serializable]
        public sealed class Report
        {
            public string tool, unity, device, backend, cpu, platform, timestampUtc, cache, graphName, failure;
            public int seed, tiles, tileSize, resolution, radius, workers, inFlightMiB, uploadMiB, steps;
            public float submitBudgetMs;
            public bool passed;
            public List<PhaseMetrics> phases = new List<PhaseMetrics>();
        }

        const int Steps = 120;
        WorldHost host;
        WorldGraph copy;
        Camera cam;
        Vector2 a;
        Vector3 home;
        int phase = -1, tick;
        bool finishing;
        float started;
        readonly List<WorldTickSample> rows = new List<WorldTickSample>(1024);
        readonly string[] labels =
        {
            "rotate",
            "road-drag",
            "cross-tile"
        };
        Report report;
        string reportPath;
        public static WorldBenchmark Active { get; private set; }
        public static string LastReport { get; private set; }

        public static WorldBenchmark Begin(WorldHost template, string directory)
        {
            if (!Application.isPlaying || Active || !template || !template.graph || template.bakedOnly)
                throw new InvalidOperationException("Requires Play mode and one procedural graph host; stop any active run first.");
            if (template.graph.tiles < 2)
                throw new ArgumentException("Need at least two tiles to test streaming");
            // Disable the template only after all fallible preflight checks have passed.
            new WorldPlan(template.graph);
            Directory.CreateDirectory(directory);
            var root = new GameObject("PDG benchmark (temporary)")
            {
                hideFlags = HideFlags.DontSave
            };
            var run = root.AddComponent<WorldBenchmark>();
            try
            {
                run.Setup(template, directory);
                Active = run;
                return run;
            }
            catch
            {
                run.Cleanup();
                Destroy(root);
                throw;
            }
        }

        WorldHost original;
        Camera originalCam;
        bool originalCamEnabled;
        void Setup(WorldHost template, string directory)
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            reportPath = Path.Combine(directory, stamp + ".json");
            copy = Instantiate(template.graph);
            copy.hideFlags = HideFlags.HideAndDontSave;
            // Cold session cache, reused across the four phases. Never clear the user's cache.
            string cache = Path.Combine(directory, "cache-" + stamp);
            report = new Report
            {
                tool = PdgVersion.Tool,
                unity = Application.unityVersion,
                device = SystemInfo.graphicsDeviceName,
                backend = SystemInfo.graphicsDeviceType.ToString(),
                cpu = SystemInfo.processorType,
                platform = Application.platform.ToString(),
                timestampUtc = DateTime.UtcNow.ToString("o"),
                graphName = template.graph.name,
                seed = copy.seed,
                tiles = copy.tiles,
                tileSize = copy.tileSize,
                resolution = copy.resolution,
                cache = cache,
                steps = Steps,
                workers = template.workers,
                uploadMiB = template.uploadMiB,
                inFlightMiB = template.inFlightMiB,
                submitBudgetMs = template.submitMs,
                radius = Math.Min(template.radius, (copy.tiles - 2) / 2)
            };
            var cg = new GameObject("PDG benchmark camera");
            cg.transform.SetParent(transform, false);
            cam = cg.AddComponent<Camera>();
            originalCam = Camera.main;
            if (originalCam)
            {
                originalCamEnabled = originalCam.enabled;
                cam.CopyFrom(originalCam);
                originalCam.enabled = false;
            }

            float span = copy.tiles * copy.tileSize;
            home = new Vector3(span * .5f, copy.tileSize, span * .5f);
            a = copy.roadA;
            cam.transform.SetPositionAndRotation(home, Quaternion.Euler(40, 0, 0));
            var hg = new GameObject("PDG benchmark host");
            hg.transform.SetParent(transform, false);
            host = hg.AddComponent<WorldHost>();
            host.graph = copy;
            host.urpMaterial = template.urpMaterial;
            host.radius = report.radius;
            host.workers = template.workers;
            host.inFlightMiB = template.inFlightMiB;
            host.uploadMiB = template.uploadMiB;
            host.submitMs = template.submitMs;
            host.benchmarkCache = cache;
            host.focus = cam.transform;
            host.Sampled += Record;
            if (template.enabled)
            {
                original = template;
                template.enabled = false;
            }

            started = Time.realtimeSinceStartup;
        }

        void Update()
        {
            if (finishing || !host)
                return;
            if (host.Error != null || Time.realtimeSinceStartup - started > 180)
            {
                Finish(host.Error ?? "Phase timeout");
                return;
            }

            if (phase < 0)
                return;
            if (tick >= Steps)
                return; // keep sampling drain until all requests for the final position have settled
            if (phase == 0)
                cam.transform.rotation = Quaternion.Euler(40, 3 * tick, 0);
            else if (phase == 1 && tick % 4 == 0)
            {
                copy.roadA = a + new Vector2(copy.tileSize * .9f * Mathf.Sin(tick * .08f), copy.tileSize * .7f * Mathf.Sin(tick * .12f));
                host.RefreshGraph();
            }
            else if (phase == 2 && tick % 4 == 0)
            {
                int edge = copy.tiles - 1;
                int k = tick / 4;
                int x = edge - Math.Abs(k % (2 * edge) - edge);
                cam.transform.position = new Vector3((x + .5f) * copy.tileSize, home.y, home.z);
            }
        }

        void Record(WorldTickSample row)
        {
            if (finishing)
                return;
            rows.Add(row);
            tick++;
            if (!host.IsSettled || (phase >= 0 && tick < Steps))
                return;
            var m = PhaseMetrics.Summarize(phase < 0 ? "cold-residency" : labels[phase], rows);
            report.phases.Add(m);
            if (phase == 0 && (m.submitted != 0 || m.generated != 0 || m.disk != 0 || m.payloadBytes != 0))
            {
                Finish("Rotation changed resident pages");
                return;
            }

            if (phase == 1 && m.terrain != 0)
            {
                Finish("Road edit resubmitted terrain");
                return;
            }

            if (++phase == labels.Length)
            {
                Finish(null);
                return;
            }

            tick = 0;
            rows.Clear();
            started = Time.realtimeSinceStartup;
        }

        public void StopRun() => Finish("Cancelled");
        void Finish(string error)
        {
            if (finishing)
                return;
            finishing = true;
            report.failure = error;
            report.passed = error == null;
            try
            {
                File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                LastReport = reportPath;
                if (error == null)
                    Debug.Log("PDG benchmark complete: " + reportPath);
                else
                    Debug.LogWarning("PDG benchmark: " + error + "; " + reportPath);
            }
            finally
            {
                Cleanup();
                Destroy(gameObject);
            }
        }

        void Cleanup()
        {
            if (host)
            {
                host.Sampled -= Record;
                host.enabled = false;
            }

            if (cam)
                cam.enabled = false;
            if (originalCam)
                originalCam.enabled = originalCamEnabled;
            if (original)
                original.enabled = true;
            if (copy)
            {
                Destroy(copy);
                copy = null;
            }

            if (Active == this)
                Active = null;
        }

        void OnDisable()
        {
            if (!finishing && Active == this)
                Finish("Benchmark disabled or Play mode stopped");
        }

        void OnDestroy()
        {
            if (!finishing && Active == this)
                Cleanup();
        }
    }
}
