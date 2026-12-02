using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace PdgWorld
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class WorldHost : MonoBehaviour
    {
        public WorldGraph graph;
        public Material urpMaterial;
        bool stylesDirty;
        public bool bakedOnly;
        public Transform focus;
        public bool terrainCollision;
        [Tooltip("Fine terrain, scatter and collision inside this tile radius. -1 keeps legacy all-fine behavior.")]
        [Range(-1, 8)]
        public int detailRadius = -1;
        [Min(1)]
        public int cacheMiB = 1024;
        [Tooltip("Stable save slot, unique per world. Empty disables overrides.")]
        public string saveWorldId;
        readonly Dictionary<int, Page> editablePages = new Dictionary<int, Page>();
        WorldOverrides edits;
        readonly Dictionary<int, int> editVersions = new Dictionary<int, int>();
        long nextTrim;
        // Main thread, local XZ in metres; use the original scattered point's XZ to remove it.
        public void SetInstanceOverride(int x, int z, Vector4 local, byte species, bool removed, bool persist = true)
        {
            if (edits == null)
                throw new InvalidOperationException("Set a saveWorldId and initialize the host first");
            int size = pack?.size ?? plan.size, tiles = pack?.tiles ?? plan.tiles;
            if (x < 0 || x >= tiles || z < 0 || z >= tiles || !(local.x >= 0 && local.x < size && local.z >= 0 && local.z < size) || float.IsNaN(local.y) || float.IsInfinity(local.y) || float.IsInfinity(local.w))
                throw new ArgumentOutOfRangeException();
            edits.Set(x, z, local, species, removed);
            if (persist)
                edits.Save();
            int id = PageRenderer.Id(x, z, Layer.Forest);
            editVersions.TryGetValue(id, out int v);
            editVersions[id] = v + 1;
            cx = int.MinValue;
        }

        public void FlushOverrides() => edits?.Save();
        public bool TryRemoveNearest(Vector3 world, float metres)
        {
            if (edits == null || metres < 0)
                return false;
            float best = metres * metres;
            Page found = null;
            Vector4 target = default;
            foreach (var p in editablePages.Values)
            {
                var local = new Vector2(world.x - p.x * p.size, world.z - p.z * p.size);
                if (local.x < -metres || local.y < -metres || local.x > p.size + metres || local.y > p.size + metres)
                    continue;
                foreach (var t in p.trees)
                {
                    float dx = local.x - t.x, dz = local.y - t.z, d = dx * dx + dz * dz;
                    if (d <= best)
                    {
                        found = p;
                        target = t;
                        best = d;
                    }
                }
            }

            if (found == null)
                return false;
            SetInstanceOverride(found.x, found.z, target, 0, true);
            return true;
        }

        public static string OverridePath(string slot) => Path.Combine(Application.persistentDataPath, "PDG/Saves", WorldPlan.Hash(slot) + ".json");
        [NonSerialized]
        public string packOverride;
        // A transient diagnostic can bake an unpublished graph and play its pack in the same process.
        // Shipped graphless packs always use the GUID-keyed Resources dependency instead.
        internal GameObject diagnosticPrefab;
        internal string diagnosticPrefabGuid;
        [Range(0, 8)]
        public int radius = 2;
        [Range(1, 8)]
        public int workers = 3;
        [Range(4, 128)]
        public int inFlightMiB = 32;
        [Range(1, 16)]
        public int uploadMiB = 2;
        [Range(.1f, 16)]
        public float submitMs = 2;
        public long Generated { get; private set; }
        public long Read { get; private set; }
        public long Submitted { get; private set; }
        public long PayloadBytes { get; private set; }
        public long Discarded { get; private set; }
        public int Revision { get; private set; }
        public int Resident => resident.Count;
        public int InFlight => work.Count;

        internal bool TerrainInView(Camera camera) => rendererImpl != null && rendererImpl.TerrainInView(camera);
        public string Error { get; private set; }
        public string CachePath => Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/PDG/v" + PdgVersion.Page)) : Path.Combine(Application.persistentDataPath, "PDG/v" + PdgVersion.Page);
        public string PackPath => packOverride ?? Path.Combine(Application.streamingAssetsPath, PageStore.DefaultPack);

        // Opt-in per-tick diagnostics. No recorder, arrays or profiler queries on the normal path.
        public event Action<WorldTickSample> Sampled;
        public bool IsSettled => !refresh && !pendingKeys && Error == null && work.Count == 0 && resident.Count == desired.Count && resident.Count > 0;

        long submitTicks, readTicks;
        long terrainSubmits;
        internal string benchmarkCache;
        struct Request
        {
            public int x, z, id;
            public Layer layer;
            public string key, baseKey;
            public bool coarse, collide;
        }

        sealed class Ticket
        {
            public Request req;
            public int reserved;
            public Task<(Prepared result, bool read)> task;
        }

        WorldPlan plan;
        PageStore.Pack pack;
        PageRenderer rendererImpl;
        CancellationTokenSource life;
        readonly Dictionary<int, string> resident = new Dictionary<int, string>();
        Dictionary<int, Request> previousWindow = new Dictionary<int, Request>();
        WorldPlan previousPlan;
        Dictionary<int, Request> desired = new Dictionary<int, Request>();
        readonly List<Request> order = new List<Request>();
        readonly List<Ticket> work = new List<Ticket>();
        int cx = int.MinValue, cz, oldRadius;
        bool refresh = true, oldBaked;
        string cache;
        WorldGraph oldGraph;
        string oldSaveId;
        GameObject activePrefab;
        bool activeMeshOnly;
        Color tint;
        void OnEnable()
        {
            life = new CancellationTokenSource();
            refresh = true;
            cx = int.MinValue;
            Error = null;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += EditorTick;
#endif
        }

#if UNITY_EDITOR
        void EditorTick()
        {
            if (!Application.isPlaying && this && isActiveAndEnabled)
                Tick();
        }

#endif
        void Update()
        {
            if (Application.isPlaying)
                Tick();
        }

        public void RefreshGraph()
        {
            refresh = true;
            Error = null;
        }

        public void RefreshStyle()
        {
            if (graph && !bakedOnly)
            {
                tint = graph.foliage;
                rendererImpl?.Tint(tint);
            }
        }

        void OnValidate()
        {
            stylesDirty = true;
            refresh = true;
            Error = null;
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorTick;
#endif
            var c = life;
            if (c == null)
                return;
            life = null;
            c.Cancel();
            var held = pack;
            pack = null;
            edits = null;
            editVersions.Clear();
            editablePages.Clear();
            var jobs = work.Select(w => (Task)w.task).ToArray();
            Task.WhenAll(jobs).ContinueWith(t =>
            {
                var ignored = t.Exception;
                held?.Dispose();
                c.Dispose();
            }, TaskScheduler.Default);
            work.Clear();
            resident.Clear();
            previousWindow.Clear();
            previousPlan = null;
            desired.Clear();
            order.Clear();
            plan = null;
            rendererImpl?.Dispose();
            rendererImpl = null;
        }

        void Tick()
        {
            var observer = Sampled;
            if (observer == null)
            {
                TickCore(false);
                return;
            }

            long start = Clock.GetTimestamp(), pages = Submitted, bytes = PayloadBytes, terrain = terrainSubmits;
            long disk = Read, gen = Generated, stale = Discarded;
            submitTicks = readTicks = 0;
            rendererImpl?.ResetTimings();
            TickCore(true);
            long end = Clock.GetTimestamp();
            long reserved = 0;
            foreach (var w in work)
                reserved += w.reserved;
            observer(new WorldTickSample { tickMs = (end - start) * 1000.0 / Clock.Frequency, submitMs = submitTicks * 1000.0 / Clock.Frequency, meshCreateMs = (rendererImpl?.meshCreate ?? 0) * 1000.0 / Clock.Frequency, meshUploadMs = (rendererImpl?.meshUpload ?? 0) * 1000.0 / Clock.Frequency, sceneCreateMs = (rendererImpl?.sceneCreate ?? 0) * 1000.0 / Clock.Frequency, packReadMs = readTicks * 1000.0 / Clock.Frequency, submitted = Submitted - pages, terrain = terrainSubmits - terrain, payloadBytes = PayloadBytes - bytes, disk = Read - disk, generated = Generated - gen, obsolete = Discarded - stale, reservedBytes = reserved, unityAllocatedBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() });
        }

        void TickCore(bool measure)
        {
            if (Error != null || life == null)
                return;
            try
            {
                if (refresh || oldSaveId != saveWorldId || oldBaked != bakedOnly || oldGraph != graph)
                {
                    var nextPlan = !bakedOnly && graph ? new WorldPlan(graph) : null;
                    bool changeBinding = !bakedOnly && (activePrefab != nextPlan?.prefab || activeMeshOnly != (nextPlan?.meshInstancesOnly ?? false));
                    bool switchSource = changeBinding || stylesDirty || oldSaveId != saveWorldId || pack != null || oldBaked != bakedOnly || oldGraph != graph;
                    if (switchSource && (rendererImpl != null || pack != null || work.Count != 0 || resident.Count != 0))
                    {
                        OnDisable();
                        OnEnable();
                    }

                    refresh = false;
                    stylesDirty = false;
                    oldGraph = graph;
                    oldSaveId = saveWorldId;
                    oldBaked = bakedOnly;
                    if (!bakedOnly && !graph)
                        return;
                    if (bakedOnly)
                    {
                        pack = new PageStore.Pack(PackPath);
                        tint = pack.tint;
                        activePrefab = pack.prefabGuid == null ? null : (diagnosticPrefab && pack.prefabGuid == diagnosticPrefabGuid
                            ? diagnosticPrefab : CopyPrefabBinding.Load(pack.prefabGuid));
                        activeMeshOnly = pack.meshInstancesOnly;
                    }
                    else
                    {
                        plan = nextPlan;
                        activePrefab = plan.prefab; activeMeshOnly = plan.meshInstancesOnly;
                        tint = graph.foliage;
                        cache = benchmarkCache ?? CachePath;
                    }

                    if (edits == null && !string.IsNullOrWhiteSpace(saveWorldId))
                        edits = new WorldOverrides(OverridePath(saveWorldId));
                    if (rendererImpl == null)
                        rendererImpl = new PageRenderer(urpMaterial, activePrefab, activeMeshOnly);
                    rendererImpl.Tint(tint);
                    cx = int.MinValue;
                    Revision++;
                }

                if (plan == null && pack == null)
                    return;
                int size = pack?.size ?? plan.size, tiles = pack?.tiles ?? plan.tiles;
                Vector3 pos = focus ? focus.position : Vector3.zero;
#if UNITY_EDITOR
                if (!Application.isPlaying && !focus && UnityEditor.SceneView.lastActiveSceneView)
                    pos = UnityEditor.SceneView.lastActiveSceneView.pivot;
                else 
#endif
                if (!focus)
                {
                    var camera = Camera.main;
                    if (camera)
                        pos = camera.transform.position;
                }

                int x = Mathf.Clamp(Mathf.FloorToInt(pos.x / size), 0, tiles - 1), z = Mathf.Clamp(Mathf.FloorToInt(pos.z / size), 0, tiles - 1), r = Mathf.Clamp(radius, 0, 8);
                if (plan != null && clockDue())
                {
                    PageCacheBudget.Request(cache, Math.Max(1, cacheMiB) * 1048576L);
                }

                if (x != cx || z != cz || r != oldRadius || detailRadius != oldDetail || terrainCollision != oldCollision)
                {
                    pendingKeys = true;
                    cx = x;
                    cz = z;
                    oldRadius = r;
                    oldDetail = detailRadius;
                    oldCollision = terrainCollision;
                    var oldWindow = desired;
                    desired = previousWindow;
                    previousWindow = oldWindow;
                    desired.Clear();
                    order.Clear();
                    for (int j = Math.Max(0, z - r); j <= Math.Min(tiles - 1, z + r); j++)
                        for (int i = Math.Max(0, x - r); i <= Math.Min(tiles - 1, x + r); i++)
                            for (int k = 0; k < 2; k++)
                            {
                                bool far = detailRadius >= 0 && Math.Max(Math.Abs(i - x), Math.Abs(j - z)) > detailRadius;
                                if (far && k == 1)
                                    continue;
                                var l = (Layer)k;
                                int id = PageRenderer.Id(i, j, l);
                                string baseKey = pack != null ? "pack" : previousWindow.TryGetValue(id, out var old) && plan.CanReuseKey(previousPlan, i, j, l) ? old.baseKey : plan.Key(i, j, l);
                                bool coarse = far && l == Layer.Terrain, collide = !far && terrainCollision && l == Layer.Terrain;
                                var q = new Request
                                {
                                    x = i,
                                    z = j,
                                    id = id,
                                    layer = l,
                                    baseKey = baseKey,
                                    coarse = coarse,
                                    collide = collide,
                                    key = baseKey + (coarse ? "/L" : "") + (collide ? "/C" : "") + (editVersions.TryGetValue(id, out int v) ? "/" + v : "")
                                };
                                desired.Add(q.id, q);
                                order.Add(q);
                            }

                    previousPlan = plan;
                    order.Sort((a, b) => ((a.x - x) * (a.x - x) + (a.z - z) * (a.z - z)).CompareTo((b.x - x) * (b.x - x) + (b.z - z) * (b.z - z)));
                    foreach (int id in resident.Keys.Where(id => !desired.ContainsKey(id)).ToArray())
                    {
                        rendererImpl.Remove(id);
                        resident.Remove(id);
                        editablePages.Remove(id);
                    }
                }

                long bytes = 0;
                long start = Clock.GetTimestamp();
                rendererImpl.PumpCopies(Mathf.Max(.1f,submitMs * .5f));
                for (int i = work.Count - 1; i >= 0; i--)
                {
                    var w = work[i];
                    if (!w.task.IsCompleted)
                        continue;
                    if (!desired.TryGetValue(w.req.id, out var wanted) || wanted.key != w.req.key)
                    {
                        var ignored = w.task.Exception;
                        work.RemoveAt(i);
                        Discarded++;
                        continue;
                    }

                    if (w.task.IsFaulted || w.task.IsCanceled)
                    {
                        work.RemoveAt(i);
                        w.task.GetAwaiter().GetResult();
                    }

                    var done = w.task.GetAwaiter().GetResult();
                    int cost = done.result.page.UploadEstimate;
                    if (bytes > 0 && bytes + cost > Math.Max(1, uploadMiB) * 1048576L)
                        continue;
                    long before = measure ? Clock.GetTimestamp() : 0;
                    rendererImpl.Submit(done.result, measure, w.req.collide);
                    readTicks += done.result.readTicks;
                    if (measure)
                        submitTicks += Clock.GetTimestamp() - before;
                    if (w.req.layer == Layer.Terrain)
                        terrainSubmits++;
                    bytes += cost;
                    PayloadBytes += cost;
                    Submitted++;
                    if (done.read)
                        Read++;
                    else
                        Generated++;
                    resident[w.req.id] = w.req.key;
                    if (edits != null && w.req.layer == Layer.Forest)
                        editablePages[w.req.id] = done.result.page;
                    work.RemoveAt(i);
#if UNITY_EDITOR
                    if (!Application.isPlaying)
                        UnityEditor.SceneView.RepaintAll();
#endif
                    if ((Clock.GetTimestamp() - start) * 1000.0 / Clock.Frequency >= submitMs)
                        break;
                }

                if (resident.Count == desired.Count && work.Count == 0 && !pendingKeys)
                    return;
                int reserved = 0;
                foreach (var t in work)
                    reserved += t.reserved;
                bool todo = false;
                foreach (var q in order)
                {
                    if (resident.TryGetValue(q.id, out var key) && key == q.key)
                        continue;
                    todo = true;
                    if (work.Count >= Mathf.Clamp(workers, 1, 8))
                        break;
                    bool exists = false;
                    foreach (var w in work)
                        if (w.req.id == q.id)
                        {
                            exists = true;
                            break;
                        }

                    if (exists)
                        continue;
                    var local = plan;
                    var file = pack;
                    var root = cache;
                    bool fullPrefab = rendererImpl.FullPrefab;
                    var prototypeBounds = rendererImpl.prototypeBounds;
                    var token = life.Token;
                    var overrides = q.layer == Layer.Forest ? edits?.Snapshot(q.x, q.z) : null;
                    // Conservative row, scratch, serialized and GPU-staging allowance per in-flight tile.
                    int reserve = local != null ? local.Reservation(q.layer) : WorldPlan.MaxReservation(q.layer) + 3 * file.PayloadLength(q.x, q.z, q.layer, q.coarse);
                    if (work.Count > 0 && reserved + reserve > Math.Max(4, inFlightMiB) * 1048576)
                        continue;
                    reserved += reserve;
                    work.Add(new Ticket { req = q, reserved = reserve, task = Task.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        bool read = true;
                        long startRead = measure && file != null ? Clock.GetTimestamp() : 0;
                        Page p = file != null ? file.Read(q.x, q.z, q.layer, q.coarse) : PageStore.Cached(local, q.x, q.z, q.layer, root, token, out read, q.coarse);
                        token.ThrowIfCancellationRequested();
                        long elapsed = startRead != 0 ? Clock.GetTimestamp() - startRead : 0;
                        if (q.coarse && file != null && !file.HasLod)
                            p = TerrainLod.Coarse(p);
                        if (overrides != null)
                            WorldOverrides.Apply(p, overrides);
                        var ready = Prepared.From(p, prototypeBounds, fullPrefab);
                        ready.readTicks = elapsed;
                        return (ready, read);
                    }, token) });
                }

                pendingKeys = todo;
            }
            catch (Exception e)
            {
                Error = e.GetBaseException().Message;
                Debug.LogError("PDG: " + Error, this);
            }
        }

        int oldDetail;
        bool oldCollision;
        bool clockDue()
        {
            long now = Clock.GetTimestamp();
            if (now < nextTrim)
                return false;
            nextTrim = now + Clock.Frequency * 60;
            return true;
        }

        bool pendingKeys = true;
    }
}
