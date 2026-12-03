using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    /// <summary>Finds candidate surface crossings between two rendered parts at the sampled pose.</summary>
    internal static class WorkbenchPreviewClipping
    {
        const int MaxBodyTriangles = 100000;
        const int MaxOutfitTriangles = 22000;
        const int LeafSize = 12;
        const int MaxHits = 24;
        const float Epsilon = 0.000001f;

        readonly struct Triangle
        {
            internal readonly Vector3 a, b, c;
            internal readonly Bounds bounds;

            internal Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                this.a = a;
                this.b = b;
                this.c = c;
                bounds = new Bounds(a, Vector3.zero);
                bounds.Encapsulate(b);
                bounds.Encapsulate(c);
            }
        }

        sealed class Node
        {
            internal Bounds bounds;
            internal int start, count;
            internal Node left, right;
        }

        sealed class AxisOrder : IComparer<Triangle>
        {
            readonly int _axis;

            internal AxisOrder(int axis) { _axis = axis; }

            public int Compare(Triangle first, Triangle second) =>
                first.bounds.center[_axis].CompareTo(second.bounds.center[_axis]);
        }

        internal static bool CanRead(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skin) return skin.sharedMesh;
            return renderer && renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh && filter.sharedMesh.isReadable;
        }

        internal static IReadOnlyList<Vector3> Find(Renderer body, Renderer outfit)
        {
            if (body == outfit || !CanRead(body) || !CanRead(outfit) ||
                !body.enabled || !outfit.enabled || body.forceRenderingOff || outfit.forceRenderingOff ||
                !body.gameObject.activeInHierarchy || !outfit.gameObject.activeInHierarchy)
                return Array.Empty<Vector3>();

            var bodyTriangles = Read(body, MaxBodyTriangles);
            var outfitTriangles = Read(outfit, MaxOutfitTriangles);
            if (bodyTriangles.Length == 0 || outfitTriangles.Length == 0) return Array.Empty<Vector3>();
            var bodyTree = Build(bodyTriangles, 0, bodyTriangles.Length);
            var outfitTree = Build(outfitTriangles, 0, outfitTriangles.Length);
            if (!bodyTree.bounds.Intersects(outfitTree.bounds)) return Array.Empty<Vector3>();
            var hits = new List<Vector3>();
            var seen = new HashSet<Vector3Int>();
            float resolution = 55f / Mathf.Max(bodyTree.bounds.size.magnitude, 0.01f);
            FindCrossings(outfitTriangles, bodyTriangles, bodyTree);
            FindCrossings(bodyTriangles, outfitTriangles, outfitTree);
            return hits;

            void FindCrossings(Triangle[] from, Triangle[] into, Node target)
            {
                foreach (var triangle in from)
                {
                    if (hits.Count >= MaxHits) return;
                    if (!target.bounds.Intersects(triangle.bounds)) continue;
                    FindEdge(triangle.a, triangle.b, into, target);
                    FindEdge(triangle.b, triangle.c, into, target);
                    FindEdge(triangle.c, triangle.a, into, target);
                }
            }

            void FindEdge(Vector3 start, Vector3 end, Triangle[] into, Node target)
            {
                if (hits.Count >= MaxHits) return;
                Vector3 edge = end - start;
                float length = edge.magnitude;
                if (length <= Epsilon) return;
                var ray = new Ray(start, edge / length);
                if (Intersect(target, into, ray, length, out var point) &&
                    seen.Add(Vector3Int.RoundToInt((point - bodyTree.bounds.min) * resolution)))
                    hits.Add(point);
            }
        }

        static Triangle[] Read(Renderer renderer, int limit)
        {
            Mesh posed = null;
            try
            {
                Mesh mesh;
                if (renderer is SkinnedMeshRenderer skin)
                {
                    posed = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    skin.BakeMesh(posed, false);
                    mesh = posed;
                }
                else mesh = renderer.GetComponent<MeshFilter>().sharedMesh;

                var points = mesh.vertices;
                var matrix = renderer.localToWorldMatrix;
                for (int i = 0; i < points.Length; i++) points[i] = matrix.MultiplyPoint3x4(points[i]);

                long triangleCount = 0;
                for (int index = 0; index < mesh.subMeshCount; index++)
                    if (mesh.GetTopology(index) == MeshTopology.Triangles) triangleCount += mesh.GetIndexCount(index) / 3;
                long stride = Math.Max(1, (triangleCount + limit - 1) / limit);
                long next = 0;
                long first = 0;
                var triangles = new List<Triangle>((int)Math.Min(triangleCount, limit));
                for (int index = 0; index < mesh.subMeshCount; index++)
                {
                    if (mesh.GetTopology(index) != MeshTopology.Triangles) continue;
                    int[] indices = mesh.GetIndices(index);
                    long end = first + indices.Length / 3;
                    for (; next < end; next += stride)
                    {
                        int offset = (int)(next - first) * 3;
                        triangles.Add(new Triangle(points[indices[offset]], points[indices[offset + 1]], points[indices[offset + 2]]));
                    }
                    first = end;
                }
                return triangles.ToArray();
            }
            finally
            {
                if (posed) Object.DestroyImmediate(posed);
            }
        }

        static Node Build(Triangle[] triangles, int start, int count)
        {
            var bounds = triangles[start].bounds;
            for (int i = start + 1; i < start + count; i++) bounds.Encapsulate(triangles[i].bounds);
            var result = new Node { start = start, count = count, bounds = bounds };
            if (count <= LeafSize) return result;

            var size = bounds.size;
            int axis = size.x > size.y ? (size.x > size.z ? 0 : 2) : (size.y > size.z ? 1 : 2);
            Array.Sort(triangles, start, count, new AxisOrder(axis));
            int half = count / 2;
            result.left = Build(triangles, start, half);
            result.right = Build(triangles, start + half, count - half);
            return result;
        }

        static bool Intersect(Node node, Triangle[] triangles, Ray ray, float length, out Vector3 point)
        {
            point = default;
            if (!node.bounds.Contains(ray.origin) && (!node.bounds.IntersectRay(ray, out float first) || first > length))
                return false;
            if (node.left != null)
                return Intersect(node.left, triangles, ray, length, out point) ||
                    Intersect(node.right, triangles, ray, length, out point);

            for (int index = node.start; index < node.start + node.count; index++)
            {
                if (!Intersect(triangles[index], ray, length, out float distance)) continue;
                point = ray.GetPoint(distance);
                return true;
            }
            return false;
        }

        static bool Intersect(Triangle triangle, Ray ray, float length, out float distance)
        {
            distance = 0;
            Vector3 first = triangle.b - triangle.a, second = triangle.c - triangle.a;
            Vector3 cross = Vector3.Cross(ray.direction, second);
            float determinant = Vector3.Dot(first, cross);
            if (Mathf.Abs(determinant) < Epsilon * first.magnitude * second.magnitude || determinant == 0)
                return false;
            float inverse = 1f / determinant;
            Vector3 delta = ray.origin - triangle.a;
            float u = Vector3.Dot(delta, cross) * inverse;
            if (u < 0 || u > 1) return false;
            Vector3 side = Vector3.Cross(delta, first);
            float v = Vector3.Dot(ray.direction, side) * inverse;
            if (v < 0 || u + v > 1) return false;
            distance = Vector3.Dot(second, side) * inverse;
            return distance >= Epsilon && distance <= length - Epsilon;
        }
    }
}
