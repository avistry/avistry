using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class MeshUV
    {
        /// <summary>Name of the skin bone that carries the most weight for each piece, or null where there is none.</summary>
        internal string[] IslandMainBones()
        {
            var names = new string[islandCount];
            var totals = new Dictionary<Transform, float>[islandCount];
            foreach (var p in parts)
            {
                if (!(p.renderer is SkinnedMeshRenderer smr) || p.mesh == null) continue;
                var w = WeightsOf(p.mesh);
                if (w == null) continue;
                var skin = smr.bones;
                for (int t = p.triStart; t < p.triStart + p.triCount && t < triIsland.Length; t++)
                {
                    int island = triIsland[t];
                    if (island < 0 || island >= islandCount) continue;
                    for (int c = 0; c < 3; c++)
                    {
                        int v = tris[t * 3 + c] - p.vertexOffset;
                        if (v < 0 || v >= w.count.Length) continue;
                        for (int k = 0; k < w.count[v]; k++)
                        {
                            var bw = w.all[w.first[v] + k];
                            if (bw.boneIndex < 0 || bw.boneIndex >= skin.Length || skin[bw.boneIndex] == null) continue;
                            var map = totals[island] ??= new Dictionary<Transform, float>();
                            map.TryGetValue(skin[bw.boneIndex], out float sum);
                            map[skin[bw.boneIndex]] = sum + bw.weight;
                        }
                    }
                }
            }
            for (int i = 0; i < islandCount; i++)
            {
                if (totals[i] == null) continue;
                Transform best = null;
                float most = 0f;
                foreach (var kv in totals[i]) if (kv.Value > most) { most = kv.Value; best = kv.Key; }
                if (best != null) names[i] = best.name;
            }
            return names;
        }

        /// <summary>Mean height of each piece's vertices in the current pose, scaled 0 (lowest) to 1 (highest); null when no pose heights exist.</summary>
        internal float[] IslandHeights()
        {
            if (worldHeight == null) return null;
            var sum = new double[islandCount];
            var count = new int[islandCount];
            float lo = float.MaxValue, hi = float.MinValue;
            for (int t = 0; t < triIsland.Length; t++)
            {
                int island = triIsland[t];
                if (island < 0 || island >= islandCount) continue;
                for (int c = 0; c < 3; c++)
                {
                    int v = tris[t * 3 + c];
                    if (v < 0 || v >= worldHeight.Length) continue;
                    float h = worldHeight[v];
                    sum[island] += h; count[island]++;
                    if (h < lo) lo = h;
                    if (h > hi) hi = h;
                }
            }
            if (hi <= lo) return null;
            var result = new float[islandCount];
            for (int i = 0; i < islandCount; i++)
                result[i] = count[i] == 0 ? 0.5f : Mathf.Clamp01((float)(sum[i] / count[i] - lo) / (hi - lo));
            return result;
        }
    }
}
