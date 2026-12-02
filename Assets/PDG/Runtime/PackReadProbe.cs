using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using UnityEngine;

namespace PdgWorld
{
    // Standalone CPU benchmark: absolute index lookup, read, checksum and decode; no scene or renderer.
    public static class PackReadProbe
    {
        [Serializable]
        public sealed class Result
        {
            public string tool, unity, deviceNote;
            public int format, tiles, pages;
            public long bytes;
            public double elapsedMs, MiBPerSecond, averageMs, p95Ms, p99Ms;
        }

        public static Result Run(string path, CancellationToken ct = default)
        {
            using (var pack = new PageStore.Pack(path))
            {
                int stride = pack.HasLod ? 3 : 2, count = pack.tiles * pack.tiles * stride;
                var order = new int[count];
                for (int i = 0; i < count; i++)
                    order[i] = i;
                var random = new System.Random(937);
                for (int i = count - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    int v = order[j];
                    order[j] = order[i];
                    order[i] = v;
                }

                var latency = new double[count];
                long bytes = 0;
                var clock = Stopwatch.StartNew();
                for (int k = 0; k < count; k++)
                {
                    ct.ThrowIfCancellationRequested();
                    int i = order[k], tile = i / stride, slot = i % stride;
                    var layer = slot == stride - 1 ? Layer.Forest : Layer.Terrain;
                    int x = tile % pack.tiles, z = tile / pack.tiles;
                    bool coarse = slot == 1 && stride == 3;
                    long t = Stopwatch.GetTimestamp();
                    pack.Read(x, z, layer, coarse);
                    latency[k] = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;
                    bytes += pack.PayloadLength(x, z, layer, coarse);
                }

                clock.Stop();
                Array.Sort(latency);
                return new Result
                {
                    tool = PdgVersion.Tool,
                    format = pack.format,
                    tiles = pack.tiles,
                    pages = count,
                    bytes = bytes,
                    elapsedMs = clock.Elapsed.TotalMilliseconds,
                    MiBPerSecond = bytes / 1048576.0 / clock.Elapsed.TotalSeconds,
                    averageMs = clock.Elapsed.TotalMilliseconds / count,
                    p95Ms = latency[(int)Math.Ceiling(count * .95) - 1],
                    p99Ms = latency[(int)Math.Ceiling(count * .99) - 1],
                    deviceNote = "OS file cache uncontrolled; one shuffled read of every payload, checksum + decode; not raw SSD bandwidth."
                };
            }
        }
    }
}
