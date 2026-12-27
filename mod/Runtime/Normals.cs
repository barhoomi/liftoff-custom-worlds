using System.Collections.Generic;
using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// Directions of a surface that are always one metre long. A normal of length zero makes the shader divide by zero, and the point it
    /// draws isn't a number; the smaller copies of the floor's mirror picture and the game's bloom spread one such point into black squares.
    /// </summary>
    internal static class Normals
    {
        /// <summary>Vector3.normalized gives zero for anything shorter than 0.00001, such as the area of a triangle 3 mm wide.</summary>
        public static Vector3 Unit(Vector3 v)
        {
            double x = v.x, y = v.y, z = v.z, length = System.Math.Sqrt(x * x + y * y + z * z);
            return length > 0 && length < double.PositiveInfinity ? new Vector3((float)(x / length), (float)(y / length), (float)(z / length)) : Vector3.zero;
        }

        /// <summary>Gives points without a direction that of the triangles they belong to, or up when those have no area either.</summary>
        public static void Fill(IList<Vector3> positions, IList<int> indices, IList<Vector3> normals, int firstPoint = 0, int firstIndex = 0)
        {
            Dictionary<int, Vector3> missing = null;
            for (var i = firstPoint; i < normals.Count; i++)
            {
                var n = normals[i];
                if (n.sqrMagnitude > 1e-6f && n.sqrMagnitude < float.PositiveInfinity) continue;    // Also false for what isn't a number.
                (missing = missing ?? new Dictionary<int, Vector3>()).Add(i, Vector3.zero);
            }
            if (missing == null) return;
            for (var i = firstIndex; i + 2 < indices.Count; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if (!missing.ContainsKey(a) && !missing.ContainsKey(b) && !missing.ContainsKey(c)) continue;
                var across = Unit(Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]));
                foreach (var p in new[] { a, b, c }) if (missing.TryGetValue(p, out var sum)) missing[p] = sum + across;
            }
            foreach (var m in missing)
            {
                var n = Unit(m.Value);
                normals[m.Key] = n == Vector3.zero ? Vector3.up : n;
            }
        }
    }
}
