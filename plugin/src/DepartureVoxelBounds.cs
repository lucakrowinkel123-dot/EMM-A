using System;
using System.Collections.Generic;
using VRageMath;

namespace EMMA3.Client
{
    internal static class DepartureVoxelBounds
    {
        // At coarse resolution a mined rock and a thin solid remnant can both look empty.
        // Read native content one tile at a time and retain a conservative box per occupied tile.
        internal static List<BoundingBoxD> Read(Vector3I min, Vector3I end, Vector3D half,
            MatrixD world, byte isoLevel, Func<Vector3I, Vector3I, byte[]> read, Func<bool> cancelled)
        {
            if (end.X <= min.X || end.Y <= min.Y || end.Z <= min.Z)
                throw new InvalidOperationException("Empty native departure scan range.");

            const int tile = 32;
            var boxes = new List<BoundingBoxD>();
            for (int z = min.Z; z < end.Z; z += tile)
            for (int y = min.Y; y < end.Y; y += tile)
            for (int x = min.X; x < end.X; x += tile)
            {
                if (cancelled()) throw new OperationCanceledException();
                var origin = new Vector3I(x, y, z);
                var limit = Vector3I.Min(origin + new Vector3I(tile), end);
                var size = limit - origin;
                byte[] density = read(origin, limit - Vector3I.One);
                if (density == null || density.Length < size.Size)
                    throw new InvalidOperationException("Incomplete native departure content read.");

                var occupied = BoundingBoxD.CreateInvalid();
                for (int i = 0; i < size.Size; i++)
                {
                    if (density[i] < isoLevel) continue;
                    var cell = new Vector3D(x + i % size.X, y + i / size.X % size.Y, z + i / (size.X * size.Y));
                    occupied.Include(cell + new Vector3D(0.5) - half);
                }
                if (occupied.Min.X > occupied.Max.X) continue;
                // Surface interpolation can extend into the adjacent sample cell.
                occupied.Inflate(1.5);
                var bounds = BoundingBoxD.CreateInvalid();
                for (int corner = 0; corner < 8; corner++)
                    bounds.Include(Vector3D.Transform(occupied.GetCorner(corner), world));
                boxes.Add(bounds);
            }
            if (cancelled()) throw new OperationCanceledException();
            return boxes;
        }
    }
}

