using System;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld.Sop
{
    [Serializable]
    public sealed class WeightedPrefab
    {
        public GameObject prefab;
        [Min(0)] public float weight = 1;
        internal bool Eligible => prefab && weight > 0 && !float.IsInfinity(weight);
    }

    [Serializable]
    public sealed class WeightedPrefabSet
    {
        public List<WeightedPrefab> entries = new List<WeightedPrefab>();

        internal GameObject Pick(System.Random random)
        {
            double total = 0;
            foreach (var entry in entries)
                if (entry != null && entry.Eligible) total += entry.weight;
            if (total <= 0) throw new ArgumentException("Add a prefab with a positive finite weight");
            double target = random.NextDouble() * total, cumulative = 0;
            foreach (var entry in entries)
            {
                if (entry == null || !entry.Eligible) continue;
                cumulative += entry.weight;
                if (target < cumulative) return entry.prefab;
            }
            throw new InvalidOperationException("Unable to select a weighted prefab");
        }
    }
}
