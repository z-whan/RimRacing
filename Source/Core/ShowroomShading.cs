using System;
using System.Collections.Generic;

namespace RimRacing.Core;

// V3.1: Car Studio preview shading. Pure math so it runs without the game.
// Lighting is baked once per vertex when the showroom loads; nothing here runs per frame.
public static class ShowroomShading
{
    // Default crease angle: the RRS1 car splits cleanly between curved panels (< 40°) and
    // structural edges such as wing plates, end plates and floor steps (> 60°).
    public const float CreaseDegrees = 46f;
    // The helmet is a very coarse dome whose facets reach about 50°.
    public const float HelmetCreaseDegrees = 62f;

    public static float Crease(string module) => module == "Helmet" ? HelmetCreaseDegrees : CreaseDegrees;

    // Light directions in car space: +Z nose, +Y up, +X car's left.
    static readonly (float X, float Y, float Z) Key = Normalize(-.45f, .83f, .34f);
    static readonly (float X, float Y, float Z) Fill = Normalize(.78f, .30f, -.30f);
    static readonly (float X, float Y, float Z) Kicker = Normalize(-.25f, .35f, -.90f);

    // ART.3A lighting, kept for before/after evidence only.
    public static float Legacy(float nx, float ny, float nz)
    {
        var light = Normalize(-.45f, .83f, .34f);
        var fill = Normalize(.65f, .44f, -.5f);
        return .53f + .42f * Math.Max(0, Dot(nx, ny, nz, light)) + .12f * Math.Max(0, Dot(nx, ny, nz, fill));
    }

    // V3.1 lighting multiplier (linear factor applied to the vertex colour, shader multiplies the texture).
    // Hemispheric ambient lifts the sides and shadowed areas, wrapped key and side fill keep the form,
    // a soft top sheen and a horizon rim outline curved panels, and a shoulder keeps the peak below 1 so
    // white and yellow paint no longer clip.
    public static (float R, float G, float B) Shade(float nx, float ny, float nz)
    {
        float up = ny * .5f + .5f;
        float ambient = .40f + .12f * up;
        float key = Wrap(Dot(nx, ny, nz, Key), .30f);
        float fill = Wrap(Dot(nx, ny, nz, Fill), .45f);
        float kicker = Wrap(Dot(nx, ny, nz, Kicker), .10f);
        float horizon = 1 - Math.Abs(ny);
        float rim = .07f * horizon * horizon * horizon;
        float sheen = ny > 0 ? .07f * MathF.Pow(ny, 6) : 0;
        float neutral = ambient + .44f * key + .16f * fill + sheen;
        // Rim and kicker carry a faint cool cast that matches the studio accent without tinting paint.
        float cool = rim + .10f * kicker;
        return (Shoulder(neutral + cool * .90f), Shoulder(neutral + cool * .98f), Shoulder(neutral + cool * 1.04f));
    }

    public static float Luma((float R, float G, float B) c) => .2126f * c.R + .7152f * c.G + .0722f * c.B;

    // Soft shoulder: identity below .80, approaches .95 asymptotically (ART.3A peaked at .955).
    public static float Shoulder(float value)
    {
        const float knee = .80f, ceiling = .95f;
        if (value <= knee) return value;
        float span = ceiling - knee;
        return ceiling - span * MathF.Exp(-(value - knee) / span);
    }

    // Preview-only toe lift for very dark paint (linear in, linear out). Leaves mid and light tones unchanged.
    public static float DarkLift(float linear) => linear + .018f * MathF.Exp(-linear / .03f);

    static float Wrap(float d, float wrap) => Math.Max(0, (d + wrap) / (1 + wrap));
    static float Dot(float x, float y, float z, (float X, float Y, float Z) v) => x * v.X + y * v.Y + z * v.Z;
    static (float X, float Y, float Z) Normalize(float x, float y, float z)
    {
        float l = MathF.Sqrt(x * x + y * y + z * z);
        return (x / l, y / l, z / l);
    }

    // Smooth normals for one assembly part made of independent triangles (three corners each).
    // positions and normals hold xyz per corner. Corners are grouped by position inside the part only.
    // A neighbour contributes when its face lies within the crease angle of this corner's face, weighted
    // by its corner angle, so structural edges stay hard and triangle density does not bias the result.
    // Authored normals orient each face and remain the fallback for degenerate triangles.
    public static float[] Smooth(float[] positions, float[] normals, float creaseDegrees, float weld = 1e-4f)
    {
        if (positions.Length != normals.Length || positions.Length % 9 != 0)
            throw new ArgumentException("Expected three xyz corners per triangle");
        int corners = positions.Length / 3, triangles = corners / 3;
        var face = new float[triangles * 3];
        var valid = new bool[triangles];
        var weight = new float[corners];
        for (int t = 0; t < triangles; t++)
        {
            int a = t * 9;
            float ux = positions[a + 3] - positions[a], uy = positions[a + 4] - positions[a + 1], uz = positions[a + 5] - positions[a + 2];
            float vx = positions[a + 6] - positions[a], vy = positions[a + 7] - positions[a + 1], vz = positions[a + 8] - positions[a + 2];
            float cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
            float length = MathF.Sqrt(cx * cx + cy * cy + cz * cz);
            if (length < 1e-12f) continue;
            cx /= length; cy /= length; cz /= length;
            float sx = normals[a] + normals[a + 3] + normals[a + 6];
            float sy = normals[a + 1] + normals[a + 4] + normals[a + 7];
            float sz = normals[a + 2] + normals[a + 5] + normals[a + 8];
            if (cx * sx + cy * sy + cz * sz < 0) { cx = -cx; cy = -cy; cz = -cz; }
            face[t * 3] = cx; face[t * 3 + 1] = cy; face[t * 3 + 2] = cz;
            valid[t] = true;
            for (int k = 0; k < 3; k++)
                weight[t * 3 + k] = CornerAngle(positions, t * 3 + k, t * 3 + (k + 1) % 3, t * 3 + (k + 2) % 3);
        }

        var groups = new Dictionary<(long, long, long), List<int>>();
        for (int c = 0; c < corners; c++)
        {
            var key = ((long)MathF.Round(positions[c * 3] / weld), (long)MathF.Round(positions[c * 3 + 1] / weld), (long)MathF.Round(positions[c * 3 + 2] / weld));
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<int>(6);
            list.Add(c);
        }

        float threshold = MathF.Cos(creaseDegrees * MathF.PI / 180f);
        var result = (float[])normals.Clone();
        foreach (var list in groups.Values)
        foreach (int c in list)
        {
            int t = c / 3;
            if (!valid[t]) continue;
            float fx = face[t * 3], fy = face[t * 3 + 1], fz = face[t * 3 + 2];
            float x = 0, y = 0, z = 0;
            foreach (int o in list)
            {
                int u = o / 3;
                if (!valid[u]) continue;
                float ox = face[u * 3], oy = face[u * 3 + 1], oz = face[u * 3 + 2];
                if (fx * ox + fy * oy + fz * oz < threshold) continue;
                x += ox * weight[o]; y += oy * weight[o]; z += oz * weight[o];
            }
            float l = MathF.Sqrt(x * x + y * y + z * z);
            if (l < 1e-9f) continue;
            result[c * 3] = x / l; result[c * 3 + 1] = y / l; result[c * 3 + 2] = z / l;
        }
        return result;
    }

    static float CornerAngle(float[] p, int at, int b, int c)
    {
        float ux = p[b * 3] - p[at * 3], uy = p[b * 3 + 1] - p[at * 3 + 1], uz = p[b * 3 + 2] - p[at * 3 + 2];
        float vx = p[c * 3] - p[at * 3], vy = p[c * 3 + 1] - p[at * 3 + 1], vz = p[c * 3 + 2] - p[at * 3 + 2];
        float lu = MathF.Sqrt(ux * ux + uy * uy + uz * uz), lv = MathF.Sqrt(vx * vx + vy * vy + vz * vz);
        if (lu < 1e-12f || lv < 1e-12f) return 0;
        return MathF.Acos(Math.Clamp((ux * vx + uy * vy + uz * vz) / (lu * lv), -1f, 1f));
    }
}
