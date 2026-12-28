using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    /// <summary>Cuts converted models with the observer's hyperplane.</summary>
    public static class ModelSlicer
    {
        struct Segment { public Vector2 low, high; public int winding; public float X(float y) =>
            Mathf.LerpUnclamped(low.x, high.x, (y - low.y) / (high.y - low.y)); }

        static float[] depths = new float[1024];
        static readonly List<Segment> segments = new List<Segment>();
        static readonly List<float> levels = new List<float>();
        static readonly List<(float x, Segment s)> crossings = new List<(float, Segment)>();

        // The cut in progress: rows of the matrix taking model points to scene positions.
        static Vector4 rowX, rowY, rowZ;
        static Vector3 origin;

        public static void AddSlice(System.Func<Texture, MeshBuffer> layers, View4D view, Body4D body)
        {
            var shape = (ModelShape4D)body.shape;
            float offset = view.Depth(body.position);
            if (Mathf.Abs(offset) >= body.OuterRadius) return;

            Matrix4x4 toLocal = body.rotation.transpose;
            Vector4 hidden = toLocal * view.ana;
            rowX = toLocal * view.right;
            rowY = toLocal * new Vector4(0, 1, 0, 0);
            rowZ = toLocal * view.forward;
            hidden *= body.scale;
            rowX *= body.scale;
            rowY *= body.scale;
            rowZ *= body.scale;
            origin = view.Project(body.position);

            var points = shape.slicePoints;
            if (depths.Length < points.Length) depths = new float[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                Vector4 p = points[i];
                depths[i] = hidden.x * p.x + hidden.y * p.y + hidden.z * p.z + hidden.w * p.w + offset;
            }

            for (int s = 0; s < shape.surfaces.Count; s++)
            {
                var surface = shape.surfaces[s];
                var buffer = layers(surface.texture);
                Color color = SliceMesher.Lit(body, surface.color);
                for (int t = shape.surfaceStart[s]; t < shape.surfaceStart[s + 1]; t++)
                    CutTetra(buffer, shape, t, color);
            }
            if (shape.capTriangles != null)
            {
                Color color = SliceMesher.Lit(body, shape.surfaces[0].color);
                FillCap(layers(null), shape, 0, new Vector4(0, 0, 0, -1), color);
                FillCap(layers(null), shape, shape.capOffset, new Vector4(0, 0, 0, 1), color);
            }
        }

        static Vector3 Rotate(Vector4 v) => new Vector3(Vector4.Dot(rowX, v), Vector4.Dot(rowY, v), Vector4.Dot(rowZ, v));

        static void CutTetra(MeshBuffer buffer, ModelShape4D shape, int index, Color color)
        {
            ref readonly var t = ref shape.tetrahedra[index];
            int a = t.a, b = t.b, c = t.c, d = t.d;
            int mask = (depths[a] >= 0 ? 1 : 0) | (depths[b] >= 0 ? 2 : 0) | (depths[c] >= 0 ? 4 : 0) | (depths[d] >= 0 ? 8 : 0);
            if (mask == 0 || mask == 15) return;
            Vector4 facing = shape.Facing(index);
            if (mask > 7) mask = 15 - mask; // now d is always on the "other" side
            switch (mask)
            {
                case 1: Fan(buffer, shape, facing, color, a, b, a, c, a, d); break;
                case 2: Fan(buffer, shape, facing, color, b, a, b, c, b, d); break;
                case 4: Fan(buffer, shape, facing, color, c, a, c, b, c, d); break;
                case 7: Fan(buffer, shape, facing, color, d, a, d, b, d, c); break;
                case 3: Fan(buffer, shape, facing, color, a, c, a, d, b, d, b, c); break;
                case 5: Fan(buffer, shape, facing, color, a, b, a, d, c, d, c, b); break;
                case 6: Fan(buffer, shape, facing, color, b, a, b, d, c, d, c, a); break;
            }
        }

        static void Fan(MeshBuffer buffer, ModelShape4D shape, Vector4 facing, Color color,
            int a0, int a1, int b0, int b1, int c0, int c1, int d0 = -1, int d1 = -1)
        {
            int a = Cut(buffer, shape, color, a0, a1), b = Cut(buffer, shape, color, b0, b1), c = Cut(buffer, shape, color, c0, c1);
            Vector3 n = Rotate(facing);
            buffer.Triangle(a, b, c, n);
            if (d0 >= 0) buffer.Triangle(a, c, Cut(buffer, shape, color, d0, d1), n);
        }

        static int Cut(MeshBuffer buffer, ModelShape4D shape, Color color, int i, int j)
        {
            float k = depths[i] / (depths[i] - depths[j]);
            Vector4 p = Vector4.LerpUnclamped(shape.slicePoints[i], shape.slicePoints[j], k);
            Vector4 n = Vector4.LerpUnclamped(shape.pointNormals[i], shape.pointNormals[j], k);
            return buffer.Add(origin + Rotate(p), Rotate(n).normalized, color,
                Vector2.LerpUnclamped(shape.pointUvs[i], shape.pointUvs[j], k));
        }

        // The end of an extrusion is a solid copy of the 3D model, so slicing it gives a flat, possibly
        // concave region. Collect its outline, then fill it with horizontal trapezoids.
        static void FillCap(MeshBuffer buffer, ModelShape4D shape, int offset, Vector4 capNormal, Color color)
        {
            Vector3 n = Rotate(capNormal);
            if (n.sqrMagnitude < 1e-8f) return; // the slice is parallel to the cap
            n.Normalize();
            Vector3 u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 v = Vector3.Cross(n, u);

            segments.Clear();
            levels.Clear();
            float plane = 0;
            for (int t = 0; t < shape.capTriangles.Length; t += 3)
            {
                int a = shape.capTriangles[t] + offset, b = shape.capTriangles[t + 1] + offset, c = shape.capTriangles[t + 2] + offset;
                bool sa = depths[a] >= 0, sb = depths[b] >= 0, sc = depths[c] >= 0;
                if (sa == sb && sb == sc) continue;
                if (sa == sb) (a, c) = (c, a); else if (sa == sc) (a, b) = (b, a); // a is alone on its side
                Vector3 p = CutPosition(shape, a, b), q = CutPosition(shape, a, c);
                plane = Vector3.Dot(p, n);
                Vector2 p2 = new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v));
                Vector2 q2 = new Vector2(Vector3.Dot(q, u), Vector3.Dot(q, v));
                if (p2.y == q2.y) continue;
                Vector3 outward = Rotate(shape.CapTriangleNormal(t));
                Vector2 low = p2.y < q2.y ? p2 : q2, high = p2.y < q2.y ? q2 : p2;
                segments.Add(new Segment { low = low, high = high, winding = Vector3.Dot(outward, u) * (high.y - low.y)
                    - Vector3.Dot(outward, v) * (high.x - low.x) < 0 ? 1 : -1 });
                levels.Add(low.y);
                levels.Add(high.y);
            }
            levels.Sort();

            Vector3 Lift(float x, float y) => u * x + v * y + n * plane;
            for (int i = 0; i + 1 < levels.Count; i++)
            {
                float y0 = levels[i], y1 = levels[i + 1];
                if (y1 - y0 < 1e-5f) continue;
                float mid = (y0 + y1) * 0.5f;
                crossings.Clear();
                foreach (var s in segments) if (s.low.y < mid && s.high.y > mid) crossings.Add((s.X(mid), s));
                crossings.Sort((l, r) => l.x.CompareTo(r.x));
                int winding = 0, start = 0;
                for (int k = 0; k < crossings.Count; k++)
                {
                    if (winding == 0) start = k;
                    winding += crossings[k].s.winding;
                    if (winding != 0) continue;
                    Segment left = crossings[start].s, right = crossings[k].s;
                    int a = buffer.Add(Lift(left.X(y0), y0), n, color, Vector4.zero);
                    int b = buffer.Add(Lift(right.X(y0), y0), n, color, Vector4.zero);
                    int c = buffer.Add(Lift(right.X(y1), y1), n, color, Vector4.zero);
                    int d = buffer.Add(Lift(left.X(y1), y1), n, color, Vector4.zero);
                    buffer.Triangle(a, b, c, n);
                    buffer.Triangle(a, c, d, n);
                }
            }
        }

        static Vector3 CutPosition(ModelShape4D shape, int i, int j) => origin + Rotate(Vector4.LerpUnclamped(
            shape.slicePoints[i], shape.slicePoints[j], depths[i] / (depths[i] - depths[j])));
    }
}
