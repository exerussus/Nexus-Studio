using NexusStudio.AppCore.Native;

namespace NexusStudio.Prototype;

/// <summary>A unit cube with per-face normals, counter-clockwise outward faces.</summary>
internal static class Cube
{
    public static unsafe uint Create(float half)
    {
        // каждая грань: нормаль и две оси, по которым откладываются углы
        float* v = stackalloc float[24 * 6];
        ushort* idx = stackalloc ushort[36];
        Fill(v, idx, half);
        return Nx.MeshCreate(v, 24, idx, 36);
    }

    private static unsafe void Fill(float* v, ushort* idx, float h)
    {
        // normal, u axis, v axis (u x v = normal)
        float[] faces =
        {
            1, 0, 0,   0, 0, -1,  0, 1, 0,
            -1, 0, 0,  0, 0, 1,   0, 1, 0,
            0, 1, 0,   1, 0, 0,   0, 0, -1,
            0, -1, 0,  1, 0, 0,   0, 0, 1,
            0, 0, 1,   1, 0, 0,   0, 1, 0,
            0, 0, -1,  -1, 0, 0,  0, 1, 0,
        };
        int vi = 0, ii = 0;
        for (int f = 0; f < 6; f++)
        {
            int b = f * 9;
            float nx = faces[b], ny = faces[b + 1], nz = faces[b + 2];
            float ux = faces[b + 3], uy = faces[b + 4], uz = faces[b + 5];
            float wx = faces[b + 6], wy = faces[b + 7], wz = faces[b + 8];
            ushort start = (ushort)(f * 4);
            for (int c = 0; c < 4; c++)
            {
                float su = (c == 1 || c == 2) ? 1 : -1;
                float sv = (c >= 2) ? 1 : -1;
                v[vi++] = (nx + ux * su + wx * sv) * h;
                v[vi++] = (ny + uy * su + wy * sv) * h;
                v[vi++] = (nz + uz * su + wz * sv) * h;
                v[vi++] = nx;
                v[vi++] = ny;
                v[vi++] = nz;
            }

            idx[ii++] = start;
            idx[ii++] = (ushort)(start + 1);
            idx[ii++] = (ushort)(start + 2);
            idx[ii++] = start;
            idx[ii++] = (ushort)(start + 2);
            idx[ii++] = (ushort)(start + 3);
        }
    }
}
