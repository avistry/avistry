using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class MeshUV
    {
        sealed class VertexWeights
        {
            public int[] first;
            public byte[] count;
            public BoneWeight1[] all;
        }

        // Weights are read once per mesh: GetAllBoneWeights copies out of native memory on every call.
        readonly Dictionary<Mesh, VertexWeights> _vertexWeights = new Dictionary<Mesh, VertexWeights>();

        VertexWeights WeightsOf(Mesh mesh)
        {
            if (_vertexWeights.TryGetValue(mesh, out var cached)) return cached;
            VertexWeights w = null;
            var perVertex = mesh.GetBonesPerVertex();
            if (perVertex.Length > 0)
            {
                var flat = mesh.GetAllBoneWeights();
                w = new VertexWeights { count = perVertex.ToArray(), all = flat.ToArray(), first = new int[perVertex.Length] };
                int at = 0;
                for (int v = 0; v < w.count.Length; v++) { w.first[v] = at; at += w.count[v]; }
            }
            _vertexWeights[mesh] = w;
            return w;
        }

        /// <summary>Every bone the skinned parts of this layout use.</summary>
        internal List<Transform> SkinBones()
        {
            var list = new List<Transform>();
            var seen = new HashSet<Transform>();
            foreach (var p in parts)
                if (p.renderer is SkinnedMeshRenderer smr)
                    foreach (var b in smr.bones)
                        if (b != null && seen.Add(b)) list.Add(b);
            return list;
        }

        internal bool HasSkin
        {
            get
            {
                foreach (var p in parts) if (p.renderer is SkinnedMeshRenderer) return true;
                return false;
            }
        }

        /// <summary>Share of each triangle's vertex weight (0..1) that sits on the given bones.</summary>
        internal float[] TriangleBoneWeight(HashSet<Transform> bones)
        {
            var result = new float[TriangleCount];
            foreach (var p in parts)
            {
                if (!(p.renderer is SkinnedMeshRenderer smr) || p.mesh == null) continue;
                var w = WeightsOf(p.mesh);
                if (w == null) continue;
                var skin = smr.bones;
                var vertexWeight = new float[p.vertexCount];
                for (int v = 0; v < vertexWeight.Length && v < w.count.Length; v++)
                {
                    float sum = 0f;
                    for (int k = 0; k < w.count[v]; k++)
                    {
                        var bw = w.all[w.first[v] + k];
                        if (bw.boneIndex >= 0 && bw.boneIndex < skin.Length && skin[bw.boneIndex] != null && bones.Contains(skin[bw.boneIndex]))
                            sum += bw.weight;
                    }
                    vertexWeight[v] = sum;
                }
                for (int t = p.triStart; t < p.triStart + p.triCount; t++)
                {
                    float s = 0f;
                    for (int c = 0; c < 3; c++)
                    {
                        int v = tris[t * 3 + c] - p.vertexOffset;
                        if (v >= 0 && v < vertexWeight.Length) s += vertexWeight[v];
                    }
                    result[t] = s / 3f;
                }
            }
            return result;
        }

        /// <summary>Pieces where more than half of the triangles are at least <paramref name="threshold"/> on the bones.</summary>
        internal List<int> IslandsOnBones(HashSet<Transform> bones, float threshold)
        {
            var picked = new List<int>();
            if (bones == null || bones.Count == 0) return picked;
            var weight = TriangleBoneWeight(bones);
            var total = new int[islandCount];
            var on = new int[islandCount];
            for (int t = 0; t < weight.Length; t++)
            {
                int island = triIsland[t];
                if (island < 0 || island >= islandCount) continue;
                total[island]++;
                if (weight[t] >= threshold && weight[t] > 0f) on[island]++;
            }
            for (int i = 0; i < islandCount; i++)
                if (total[i] > 0 && on[i] * 2 > total[i]) picked.Add(i);
            return picked;
        }
    }
}
