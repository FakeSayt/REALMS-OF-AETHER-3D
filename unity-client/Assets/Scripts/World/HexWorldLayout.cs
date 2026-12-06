using UnityEngine;

namespace RealmsOfAether.Client.World
{
    /// <summary>Pointy-top axial hex layout shared by the world-map renderer and markers.</summary>
    public static class HexWorldLayout
    {
        public const float DefaultTileSize = 2.2f;

        public static Vector3 AxialToWorld(int q, int r, float tileSize = DefaultTileSize)
        {
            var x = Mathf.Sqrt(3f) * (q + r * 0.5f) * tileSize;
            var z = 1.5f * r * tileSize;
            return new Vector3(x, 0f, z);
        }

        public static int Distance(int q1, int r1, int q2, int r2)
        {
            var dq = q2 - q1;
            var dr = r2 - r1;
            return Mathf.Max(Mathf.Abs(dq), Mathf.Abs(dr), Mathf.Abs(dq + dr));
        }
    }
}
