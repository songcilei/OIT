using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld
{
    // Per-world deltas, keyed by tile and millimetre-quantized local XZ (not transient instance index).
    public sealed class WorldOverrides
    {
        [Serializable]
        public struct Entry
        {
            public int x, z, mmX, mmZ;
            public float y, scale;
            public byte species;
            public bool removed;
        }

        [Serializable]
        class Data
        {
            public int version = 1;
            public List<Entry> entries = new List<Entry>();
        }

        readonly Dictionary<Vector2Int, Dictionary<Vector2Int, Entry>> tiles = new Dictionary<Vector2Int, Dictionary<Vector2Int, Entry>>();
        readonly string path;
        public WorldOverrides(string file)
        {
            path = file;
            if (!File.Exists(file))
                return;
            var data = JsonUtility.FromJson<Data>(File.ReadAllText(file));
            if (data == null || data.version != 1 || data.entries == null)
                throw new InvalidDataException("Unknown override format");
            foreach (var e in data.entries)
                Put(e);
        }

        void Put(Entry e)
        {
            var k = new Vector2Int(e.x, e.z);
            if (!tiles.TryGetValue(k, out var t))
                tiles[k] = t = new Dictionary<Vector2Int, Entry>();
            t[new Vector2Int(e.mmX, e.mmZ)] = e;
        }

        public void Set(int x, int z, Vector4 p, byte species, bool removed)
        {
            if (x < 0 || z < 0 || species > 2 || !removed && !(p.w > 0))
                throw new ArgumentOutOfRangeException();
            Put(new Entry { x = x, z = z, mmX = Mathf.RoundToInt(p.x * 1000), mmZ = Mathf.RoundToInt(p.z * 1000), y = p.y, scale = p.w, species = species, removed = removed });
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonUtility.ToJson(new Data { entries = tiles.Values.SelectMany(t => t.Values).ToList() }));
                PageStore.Publish(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
        }

        public Entry[] Snapshot(int x, int z) => tiles.TryGetValue(new Vector2Int(x, z), out var t) ? t.Values.ToArray() : null;
        public static void Apply(Page p, Entry[] e)
        {
            if (e == null || e.Length == 0)
                return;
            var edits = new HashSet<Vector2Int>(e.Select(a => new Vector2Int(a.mmX, a.mmZ)));
            var rows = new List<Vector4>();
            var kinds = new List<byte>();
            for (int j = 0; j < p.trees.Length; j++)
            {
                var a = p.trees[j];
                if (edits.Contains(new Vector2Int(Mathf.RoundToInt(a.x * 1000), Mathf.RoundToInt(a.z * 1000))))
                    continue;
                rows.Add(a);
                kinds.Add(p.species?[j] ?? 0);
            }

            foreach (var a in e)
                if (!a.removed)
                {
                    rows.Add(new Vector4(a.mmX * .001f, a.y, a.mmZ * .001f, a.scale));
                    kinds.Add(a.species);
                }

            p.trees = rows.ToArray();
            p.species = kinds.ToArray();
        }
    }
}
