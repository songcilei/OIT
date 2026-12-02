using System.Collections.Generic;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace PdgWorld
{
    // Full hierarchy is opt-in via the graph. Only resident pages own scene objects;
    // streaming out removes pending rows in O(1), even midway through populating the tile.
    internal sealed class CopyInstancePages
    {
        sealed class Tile
        {
            public Page page;
            public int next;
            public GameObject root;
            public LinkedListNode<Tile> task;
        }
        readonly Dictionary<int,Tile> tiles = new Dictionary<int,Tile>();
        readonly LinkedList<Tile> pending = new LinkedList<Tile>();
        readonly GameObject source;
        internal CopyInstancePages(GameObject source) { this.source = source; }
        internal void Submit(int id, Page page)
        {
            Remove(id);
            if (page.trees.Length == 0) return;
            var t = new Tile { page = page }; tiles.Add(id,t); t.task = pending.AddLast(t);
        }
        internal void Pump(float milliseconds, int limit = 32)
        {
            long start = Clock.GetTimestamp();
            while (pending.First != null && limit-- > 0)
            {
                var t = pending.First.Value; var p = t.page;
                if (!t.root)
                {
                    t.root = new GameObject($"PDG copies {p.x},{p.z}") { hideFlags = HideFlags.HideAndDontSave };
                    t.root.transform.position = new Vector3(p.x*p.size,0,p.z*p.size);
                }
                var row = p.trees[t.next];
                var xyz = new Vector3(row.x,row.y,row.z) + t.root.transform.position;
                var go = Object.Instantiate(source, xyz, source.transform.localRotation, t.root.transform);
                go.transform.localScale = source.transform.localScale * row.w;
                if (++t.next == p.trees.Length) { pending.RemoveFirst(); t.task = null; t.page = null; }
                if ((Clock.GetTimestamp()-start)*1000.0/Clock.Frequency >= milliseconds) break;
            }
        }
        internal void Remove(int id)
        {
            if (!tiles.TryGetValue(id,out var t)) return;
            tiles.Remove(id);
            if (t.task != null) pending.Remove(t.task);
            if (t.root)
            {
                t.root.SetActive(false);
                if (Application.isPlaying) Object.Destroy(t.root); else Object.DestroyImmediate(t.root);
            }
        }
        internal void Clear() { foreach (var id in new List<int>(tiles.Keys)) Remove(id); }
    }
}
