using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    public enum ShapeKind { Tesseract, Pentachoron, Hexadecachoron, Icositetrachoron, Hypersphere }

    /// <summary>
    /// A convex 4D solid centred on the origin. Its boundary is made of 3D cells, which are split
    /// into tetrahedra so that slicing it with a hyperplane gives ordinary triangles.
    /// </summary>
    public class Shape4D
    {
        public struct Tetra { public int a, b, c, d, facet; }

        public string name;
        public Vector4[] vertices = new Vector4[0];
        public Vector4[] facetNormals = new Vector4[0];
        public float[] facetOffsets = new float[0];
        public Vector2Int[] edges = new Vector2Int[0];

        // Vertices followed by one centroid per cell; this is what the tetrahedra index.
        public Vector4[] slicePoints = new Vector4[0];
        public Tetra[] tetrahedra = new Tetra[0];

        public bool isSphere;
        public float outerRadius, innerRadius;
        public float hypervolume;
        /// <summary>Rotational inertia per unit mass. The same in every plane for these symmetric solids.</summary>
        public float inertiaPerMass;

        public static Shape4D Create(ShapeKind kind, float radius)
        {
            switch (kind)
            {
                case ShapeKind.Hypersphere: return Hypersphere(radius);
                case ShapeKind.Pentachoron: return Pentachoron(radius);
                case ShapeKind.Hexadecachoron: return Hexadecachoron(radius);
                case ShapeKind.Icositetrachoron: return Icositetrachoron(radius);
                default: return Box("Tesseract (8 cubes)", Vector4.one * (radius * 0.5f));
            }
        }

        public static Shape4D Hypersphere(float r) => new Shape4D
        {
            name = "Hypersphere",
            isSphere = true,
            outerRadius = r,
            innerRadius = r,
            hypervolume = Mathf.PI * Mathf.PI * 0.5f * r * r * r * r,
            inertiaPerMass = r * r / 3f
        };

        public static Shape4D Box(string name, Vector4 half)
        {
            var v = new List<Vector4>();
            for (int i = 0; i < 16; i++) v.Add(Vector4.Scale(Signs(i), half));
            return Build(name, v, AxisNormals());
        }

        static Shape4D Pentachoron(float r)
        {
            float s = 1f / Mathf.Sqrt(5f);
            var v = new List<Vector4>
            {
                new Vector4(1, 1, 1, -s), new Vector4(1, -1, -1, -s), new Vector4(-1, 1, -1, -s),
                new Vector4(-1, -1, 1, -s), new Vector4(0, 0, 0, 4 * s)
            };
            var n = new List<Vector4>();
            for (int i = 0; i < v.Count; i++) { v[i] = v[i].normalized * r; n.Add(-v[i].normalized); }
            return Build("5-cell (5 tetrahedra)", v, n);
        }

        static Shape4D Hexadecachoron(float r)
        {
            var v = AxisNormals();
            for (int i = 0; i < v.Count; i++) v[i] *= r;
            var n = new List<Vector4>();
            for (int i = 0; i < 16; i++) n.Add(Signs(i) * 0.5f);
            return Build("16-cell (16 tetrahedra)", v, n);
        }

        static Shape4D Icositetrachoron(float r)
        {
            var v = new List<Vector4>();
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                    for (int s = 0; s < 4; s++)
                    {
                        Vector4 p = Vector4.zero;
                        p[i] = (s & 1) == 0 ? 1 : -1;
                        p[j] = (s & 2) == 0 ? 1 : -1;
                        v.Add(p.normalized * r);
                    }
            var n = AxisNormals();
            for (int i = 0; i < 16; i++) n.Add(Signs(i) * 0.5f);
            return Build("24-cell (24 octahedra)", v, n);
        }

        static Vector4 Signs(int i) => new Vector4(
            (i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1, (i & 8) == 0 ? -1 : 1);

        static List<Vector4> AxisNormals()
        {
            var n = new List<Vector4>();
            for (int i = 0; i < 4; i++)
                for (int s = -1; s <= 1; s += 2) { Vector4 a = Vector4.zero; a[i] = s; n.Add(a); }
            return n;
        }

        static Shape4D Build(string name, List<Vector4> verts, List<Vector4> normals)
        {
            var shape = new Shape4D
            {
                name = name, vertices = verts.ToArray(), facetNormals = normals.ToArray(),
                facetOffsets = new float[normals.Count], innerRadius = float.MaxValue
            };
            foreach (var v in verts) shape.outerRadius = Mathf.Max(shape.outerRadius, v.magnitude);

            // Each cell holds the vertices furthest along its normal.
            var cells = new List<int>[normals.Count];
            var points = new List<Vector4>(verts);
            float eps = shape.outerRadius * 1e-3f;
            for (int f = 0; f < normals.Count; f++)
            {
                float h = float.MinValue;
                foreach (var v in verts) h = Mathf.Max(h, Vector4.Dot(normals[f], v));
                shape.facetOffsets[f] = h;
                shape.innerRadius = Mathf.Min(shape.innerRadius, h);
                cells[f] = new List<int>();
                Vector4 centre = Vector4.zero;
                for (int i = 0; i < verts.Count; i++)
                    if (Vector4.Dot(normals[f], verts[i]) > h - eps) { cells[f].Add(i); centre += verts[i]; }
                points.Add(centre / cells[f].Count);
            }

            // Two cells meet in a polygon. Fan each polygon into triangles, and join those to the
            // cell's centre to fill the cell with tetrahedra.
            var tets = new List<Tetra>();
            for (int f = 0; f < cells.Length; f++)
                for (int g = 0; g < cells.Length; g++)
                {
                    if (f == g) continue;
                    var ring = cells[f].FindAll(cells[g].Contains);
                    if (ring.Count < 3) continue;
                    SortRing(ring, verts);
                    for (int i = 1; i + 1 < ring.Count; i++)
                        tets.Add(new Tetra { a = verts.Count + f, b = ring[0], c = ring[i], d = ring[i + 1], facet = f });
                }

            // In 4D at least three cells meet around every edge.
            var edges = new List<Vector2Int>();
            for (int i = 0; i < verts.Count; i++)
                for (int j = i + 1; j < verts.Count; j++)
                {
                    int shared = 0;
                    foreach (var c in cells) if (c.Contains(i) && c.Contains(j)) shared++;
                    if (shared >= 3) edges.Add(new Vector2Int(i, j));
                }

            shape.slicePoints = points.ToArray();
            shape.tetrahedra = tets.ToArray();
            shape.edges = edges.ToArray();
            shape.ComputeMassProperties();
            return shape;
        }

        static void SortRing(List<int> ring, List<Vector4> verts)
        {
            Vector4 centre = Vector4.zero;
            foreach (int i in ring) centre += verts[i];
            centre /= ring.Count;
            Vector4 u = (verts[ring[0]] - centre).normalized;
            Vector4 w = Vector4.zero;
            for (int i = 1; i < ring.Count; i++)
            {
                Vector4 d = verts[ring[i]] - centre;
                Vector4 candidate = d - u * Vector4.Dot(u, d);
                if (candidate.sqrMagnitude > w.sqrMagnitude) w = candidate;
            }
            w.Normalize();
            float Angle(int i) => Mathf.Atan2(Vector4.Dot(verts[i] - centre, w), Vector4.Dot(verts[i] - centre, u));
            ring.Sort((a, b) => Angle(a).CompareTo(Angle(b)));
        }

        // Exact integrals over the 4-simplices joining each boundary tetrahedron to the origin.
        void ComputeMassProperties()
        {
            float volume = 0, second = 0;
            foreach (var t in tetrahedra)
            {
                Vector4 a = slicePoints[t.a], b = slicePoints[t.b], c = slicePoints[t.c], d = slicePoints[t.d];
                float v = Mathf.Abs(new Matrix4x4(a, b, c, d).determinant) / 24f;
                volume += v;
                second += v * (a.sqrMagnitude + b.sqrMagnitude + c.sqrMagnitude + d.sqrMagnitude
                               + (a + b + c + d).sqrMagnitude) / 30f;
            }
            hypervolume = volume;
            inertiaPerMass = second / volume * 0.5f; // two of the four axes contribute to each plane
        }

        /// <summary>Greatest signed distance to a cell's hyperplane; negative means inside.</summary>
        public float MaxPlaneDistance(Vector4 p, out int facet)
        {
            float best = float.MinValue;
            facet = 0;
            for (int i = 0; i < facetNormals.Length; i++)
            {
                float d = Vector4.Dot(facetNormals[i], p) - facetOffsets[i];
                if (d > best) { best = d; facet = i; }
            }
            return best;
        }

        static readonly Vector4[] corrections = new Vector4[128];

        /// <summary>Closest point of the solid to an outside point (Dykstra's projection).</summary>
        public Vector4 ClosestPoint(Vector4 p)
        {
            int n = facetNormals.Length;
            for (int i = 0; i < n; i++) corrections[i] = Vector4.zero;
            for (int iteration = 0; iteration < 12; iteration++)
            {
                float moved = 0;
                for (int i = 0; i < n; i++)
                {
                    Vector4 q = p + corrections[i];
                    float d = Mathf.Max(0, Vector4.Dot(facetNormals[i], q) - facetOffsets[i]);
                    Vector4 next = q - facetNormals[i] * d;
                    corrections[i] = q - next;
                    moved += (next - p).sqrMagnitude;
                    p = next;
                }
                if (moved < 1e-10f) break;
            }
            return p;
        }
    }
}
