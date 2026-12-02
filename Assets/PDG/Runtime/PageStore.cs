using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace PdgWorld
{
    public static class PageStore
    {
        public const string DefaultPack = "PDG/world.pdgw";
        internal const int MaxPage = 16 * 1048576;
        const int PageMagic = 0x50444750, PackMagic = 0x50444757;
        static uint Sum(byte[] data)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (byte b in data)
                    h = (h ^ b) * 16777619;
                return h;
            }
        }

        static byte[] Encode(Page p)
        {
            using (var m = new MemoryStream())
            using (var w = new BinaryWriter(m))
            {
                w.Write(PageMagic);
                w.Write(PdgVersion.Page);
                w.Write(p.key);
                w.Write((byte)p.layer);
                w.Write(p.x);
                w.Write(p.z);
                w.Write(p.size);
                w.Write(p.n);
                if (p.layer == Layer.Terrain)
                {
                    foreach (var h in p.height)
                        w.Write(h);
                    w.Write(p.uv.Length);
                    foreach (var v in p.uv)
                    {
                        w.Write(v.x);
                        w.Write(v.y);
                    }
                }
                else
                {
                    w.Write(p.trees.Length);
                    foreach (var v in p.trees)
                    {
                        w.Write(v.x);
                        w.Write(v.y);
                        w.Write(v.z);
                        w.Write(v.w);
                    }
                }

                if (p.layer == Layer.Terrain)
                {
                    w.Write(p.surface != null);
                    p.surface?.Write(w);
                    w.Write(p.rim?.Length ?? 0);
                    if (p.rim != null)
                        foreach (float v in p.rim)
                            w.Write(v);
                }
                else
                {
                    w.Write(p.species?.Length ?? 0);
                    if (p.species != null)
                        w.Write(p.species);
                }

                if (m.Length > MaxPage)
                    throw new InvalidDataException("Page exceeds size budget");
                return m.ToArray();
            }
        }

        static Page Decode(byte[] bytes, int x, int z, Layer layer, string key)
        {
            using (var m = new MemoryStream(bytes))
            using (var r = new BinaryReader(m))
            {
                int magic = r.ReadInt32(), version = r.ReadInt32();
                if (magic != PageMagic || version < 1 || version > PdgVersion.Page)
                    throw new InvalidDataException("Unsupported PDG page");
                var p = new Page
                {
                    key = r.ReadString(),
                    layer = (Layer)r.ReadByte(),
                    x = r.ReadInt32(),
                    z = r.ReadInt32(),
                    size = r.ReadInt32(),
                    n = r.ReadInt32()
                };
                if (p.x != x || p.z != z || p.layer != layer || p.n < 2 || p.n > 64 || p.size < 4 || p.size > 512 || p.key.Length != 64 || key != null && p.key != key)
                    throw new InvalidDataException("Page identity mismatch");
                if (layer == Layer.Terrain)
                {
                    p.height = new float[(p.n + 3) * (p.n + 3)];
                    for (int i = 0; i < p.height.Length; i++)
                        p.height[i] = r.ReadSingle();
                    int count = r.ReadInt32();
                    if (count != 0 && count != 6 * p.n * p.n)
                        throw new InvalidDataException("UV count");
                    p.uv = new Vector2[count];
                    for (int i = 0; i < count; i++)
                        p.uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                }
                else
                {
                    int count = r.ReadInt32();
                    if (count < 0 || count > 128 * 128)
                        throw new InvalidDataException("Instance count");
                    p.trees = new Vector4[count];
                    for (int i = 0; i < count; i++)
                        p.trees[i] = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                }

                if (version >= 2)
                {
                    if (layer == Layer.Terrain)
                    {
                        if (r.ReadBoolean())
                            p.surface = Surface.Read(r);
                        int rim = r.ReadInt32();
                        if (rim < 0 || rim > 260 || rim % 4 != 0 || rim != 0 && rim < 12)
                            throw new InvalidDataException("LOD boundary size");
                        if (rim > 0)
                        {
                            p.rim = new float[rim];
                            for (int i = 0; i < rim; i++)
                                p.rim[i] = r.ReadSingle();
                        }
                    }
                    else
                    {
                        int k = r.ReadInt32();
                        if (k != 0)
                        {
                            if (k != p.trees.Length)
                                throw new InvalidDataException("Species length");
                            p.species = r.ReadBytes(k);
                            if (p.species.Length != k || Array.Exists(p.species, v => v > 2))
                                throw new InvalidDataException("Species ID");
                        }
                    }
                }

                if (m.Position != m.Length)
                    throw new InvalidDataException("Page length");
                return p;
            }
        }

        internal static void Publish(string tmp, string path)
        {
            if (File.Exists(path))
                File.Replace(tmp, path, null);
            else
            {
                try
                {
                    File.Move(tmp, path);
                }
                catch (IOException)when (File.Exists(path))
                {
                    File.Replace(tmp, path, null);
                }
            }
        }

        public static Page Cached(WorldPlan plan, int x, int z, Layer layer, string cache, CancellationToken ct, out bool hit, bool coarse = false)
        {
            ct.ThrowIfCancellationRequested();
            hit = false;
            string key = plan.Key(x, z, layer);
            if (coarse)
                key = WorldPlan.Hash(key + "/LOD1");
            string path = Path.Combine(cache, key.Substring(0, 2), key + ".page");
            if (File.Exists(path))
            {
                try
                {
                    using (var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    using (var r = new BinaryReader(f))
                    {
                        uint sum = r.ReadUInt32();
                        if (f.Length >= 4 && f.Length <= MaxPage + 4)
                        {
                            var bytes = r.ReadBytes((int)f.Length - 4);
                            if (Sum(bytes) == sum)
                            {
                                var p = Decode(bytes, x, z, layer, key);
                                hit = true;
                                return p;
                            }
                        }
                    }
                }
                catch (IOException)
                {
                }
                catch (InvalidDataException)
                {
                }
            }

            var page = plan.Generate(x, z, layer, ct, coarse);
            page.key = key;
            var payload = Encode(page);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var w = new BinaryWriter(File.Create(tmp)))
                {
                    w.Write(Sum(payload));
                    w.Write(payload);
                }

                ct.ThrowIfCancellationRequested();
                Publish(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }

            return page;
        }

        // Offsets index is fixed-size. Final rename happens only after every page succeeds.
        public static void Bake(WorldPlan plan, Color tint, string path, string cache, CancellationToken ct, Action<int, int> progress = null, long cacheBudgetBytes = 1073741824L)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + Guid.NewGuid().ToString("N") + ".tmp";
            if (cacheBudgetBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(cacheBudgetBytes));
            long sinceTrim = 0;
            int count = 3 * plan.tiles * plan.tiles;
            try
            {
                using (var f = File.Create(tmp))
                using (var w = new BinaryWriter(f))
                {
                    w.Write(PackMagic);
                    w.Write(plan.hasCopies ? PdgVersion.PrefabPack : PdgVersion.Page);
                    w.Write(PdgVersion.Tool);
                    w.Write(plan.tiles);
                    w.Write(plan.size);
                    w.Write(tint.r);
                    w.Write(tint.g);
                    w.Write(tint.b);
                    w.Write(tint.a);
                    if (plan.hasCopies)
                    {
                        if (!Guid.TryParseExact(plan.prefabGuid,"N",out _)) throw new InvalidDataException("CopyToPoints: select the prefab in the node before baking");
                        w.Write(plan.prefabGuid); w.Write(plan.meshInstancesOnly);
                    }
                    long index = f.Position;
                    f.Position += 16L * count;
                    Page lastFine = null;
                    for (int i = 0; i < count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var page = i % 3 == 1 ? TerrainLod.Coarse(lastFine) : Cached(plan, (i / 3) % plan.tiles, (i / 3) / plan.tiles, i % 3 == 2 ? Layer.Forest : Layer.Terrain, cache, ct, out _);
                        if (i % 3 == 0)
                            lastFine = page;
                        else
                            lastFine = null;
                        var b = Encode(page);
                        long pos = f.Position;
                        w.Write(b);
                        long end = f.Position;
                        f.Position = index + 16L * i;
                        w.Write(pos);
                        w.Write(b.Length);
                        w.Write(Sum(b));
                        f.Position = end;
                        progress?.Invoke(i + 1, count);
                        sinceTrim += b.Length;
                        if (sinceTrim >= Math.Min(67108864L, Math.Max(1048576L, cacheBudgetBytes / 4)))
                        {
                            PageCacheBudget.Trim(cache, cacheBudgetBytes);
                            sinceTrim = 0;
                        }
                    }

                    f.Flush(true);
                }

                PageCacheBudget.Trim(cache, cacheBudgetBytes);
                ct.ThrowIfCancellationRequested();
                Publish(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
        }

        public sealed class Pack : IDisposable
        {
            readonly FileStream file;
            readonly long[] offsets;
            readonly int[] lengths;
            readonly uint[] sums;
            public readonly int tiles, size, format;
            public bool HasLod => format >= 2;

            public readonly string tool, prefabGuid;
            public readonly bool meshInstancesOnly;
            public readonly Color tint;
            public Pack(string path)
            {
                file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                try
                {
                    using (var r = new BinaryReader(file, Encoding.UTF8, true))
                    {
                        int magic = r.ReadInt32();
                        format = r.ReadInt32();
                        if (magic != PackMagic || format < 1 || format > PdgVersion.PrefabPack)
                            throw new InvalidDataException("Unsupported world format; rebake with PDG " + PdgVersion.Tool);
                        tool = r.ReadString();
                        tiles = r.ReadInt32();
                        size = r.ReadInt32();
                        tint = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        if (format == PdgVersion.PrefabPack)
                        {
                            prefabGuid = r.ReadString(); meshInstancesOnly = r.ReadBoolean();
                            if (!Guid.TryParseExact(prefabGuid,"N",out _)) throw new InvalidDataException("Invalid prefab binding ID");
                        }
                        if (tiles < 1 || tiles > 128 || size < 4 || size > 512)
                            throw new InvalidDataException("World dimensions");
                        int n = (HasLod ? 3 : 2) * tiles * tiles;
                        offsets = new long[n];
                        lengths = new int[n];
                        sums = new uint[n];
                        long min = file.Position + 16L * n;
                        for (int i = 0; i < n; i++)
                        {
                            offsets[i] = r.ReadInt64();
                            lengths[i] = r.ReadInt32();
                            sums[i] = r.ReadUInt32();
                            if (offsets[i] < min || lengths[i] <= 0 || lengths[i] > MaxPage || offsets[i] > file.Length - lengths[i])
                                throw new InvalidDataException("Invalid page index");
                        }
                    }
                }
                catch
                {
                    file.Dispose();
                    throw;
                }
            }

            internal int PayloadLength(int x, int z, Layer l, bool coarse) => lengths[HasLod ? 3 * (z * tiles + x) + (l == Layer.Forest ? 2 : coarse ? 1 : 0) : 2 * (z * tiles + x) + (int)l];
            public Page Read(int x, int z, Layer l, bool coarse = false)
            {
                if (x < 0 || z < 0 || x >= tiles || z >= tiles || (uint)l > 1)
                    throw new ArgumentOutOfRangeException();
                int i = HasLod ? 3 * (z * tiles + x) + (l == Layer.Forest ? 2 : coarse ? 1 : 0) : 2 * (z * tiles + x) + (int)l;
                byte[] data = new byte[lengths[i]];
                lock (file)
                {
                    file.Position = offsets[i];
                    int got = 0;
                    while (got < data.Length)
                    {
                        int k = file.Read(data, got, data.Length - got);
                        if (k == 0)
                            throw new EndOfStreamException();
                        got += k;
                    }
                }

                if (Sum(data) != sums[i])
                    throw new InvalidDataException("World page checksum mismatch");
                var page = Decode(data, x, z, l, null);
                if (page.size != size)
                    throw new InvalidDataException("World page size mismatch");
                return page;
            }

            public void Dispose()
            {
                lock (file)
                    file.Dispose();
            }
        }
    }
}
