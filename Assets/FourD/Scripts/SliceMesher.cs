using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FourD
{
    /// <summary>Collects triangles for one frame and uploads them to a Mesh.</summary>
    public class MeshBuffer
    {
        public readonly List<Vector3> positions = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<Vector4> coords = new List<Vector4>();
        public readonly List<int> indices = new List<int>();
        public readonly Mesh mesh;

        public MeshBuffer(string name)
        {
            mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
        }

        public void Clear()
        {
            positions.Clear(); normals.Clear(); colors.Clear(); coords.Clear(); indices.Clear();
        }

        public int Add(Vector3 p, Vector3 n, Color c, Vector4 coord)
        {
            positions.Add(p); normals.Add(n); colors.Add(c); coords.Add(coord);
            return positions.Count - 1;
        }

        /// <summary>Adds a triangle wound so that it faces along n.</summary>
        public void Triangle(int a, int b, int c, Vector3 n)
        {
            bool flip = Vector3.Dot(Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]), n) < 0;
            indices.Add(a); indices.Add(flip ? c : b); indices.Add(flip ? b : c);
        }

        public void Upload()
        {
            mesh.Clear();
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetUVs(0, coords);
            mesh.SetTriangles(indices, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 200f);
        }
    }

    /// <summary>Turns 4D bodies into what a 3D observer sees: exact cross-sections and projected edges.</summary>
    public static class SliceMesher
    {
        static Vector3[] projected = new Vector3[64];
        static float[] depths = new float[64];

        /// <summary>Brightens a colour for a moment after a collision.</summary>
        public static Color Lit(Body4D body, Color color)
        {
            Color c = Color.Lerp(color, Color.white, body.flash * 0.6f);
            c.a = color.a;
            return c;
        }

        /// <summary>Intersects a body with the observer's hyperplane.</summary>
        public static void AddSlice(MeshBuffer buffer, View4D view, Body4D body)
        {
            float centreDepth = view.Depth(body.position);
            if (Mathf.Abs(centreDepth) >= body.OuterRadius) return;
            if (body.shape.isSphere) { AddSphereSlice(buffer, view, body, centreDepth); return; }

            var shape = body.shape;
            int count = shape.slicePoints.Length;
            if (projected.Length < count) { projected = new Vector3[count]; depths = new float[count]; }
            for (int i = 0; i < count; i++)
            {
                Vector4 world = body.ToWorld(shape.slicePoints[i]);
                projected[i] = view.Project(world);
                depths[i] = view.Depth(world);
            }

            Color.RGBToHSV(Lit(body, body.color), out float h, out float s, out float v);
            int facet = -1;
            Vector3 normal = Vector3.up;
            Color color = body.color;
            foreach (var t in shape.tetrahedra)
            {
                if (t.facet != facet)
                {
                    facet = t.facet;
                    normal = view.ProjectDirection(body.rotation * shape.facetNormals[facet]).normalized;
                    // Shade every 3D cell differently, so you can tell which ones the slice crosses.
                    float k = facet * 0.618034f % 1f;
                    color = Color.HSVToRGB((h + (k - 0.5f) * 0.12f + 1f) % 1f, s * (0.7f + 0.3f * k), v);
                }
                SliceTetra(buffer, shape, t, normal, color);
            }
        }

        static void SliceTetra(MeshBuffer buffer, Shape4D shape, Shape4D.Tetra t, Vector3 normal, Color color)
        {
            // Sort corners by which side of the slice they are on: in front from the left, behind from the right.
            int p0 = 0, p1 = 0, p2 = 0, p3 = 0;
            int front = 0, back = 0;
            void Put(int slot, int value)
            {
                if (slot == 0) p0 = value; else if (slot == 1) p1 = value; else if (slot == 2) p2 = value; else p3 = value;
            }
            void Classify(int i) { if (depths[i] >= 0) Put(front++, i); else Put(3 - back++, i); }
            Classify(t.a); Classify(t.b); Classify(t.c); Classify(t.d);
            if (front == 0 || back == 0) return;

            int Cut(int i, int j)
            {
                float k = depths[i] / (depths[i] - depths[j]);
                return buffer.Add(Vector3.LerpUnclamped(projected[i], projected[j], k), normal, color,
                    Vector4.LerpUnclamped(shape.slicePoints[i], shape.slicePoints[j], k));
            }

            if (front == 2)
            {
                int a = Cut(p0, p2), b = Cut(p0, p3), c = Cut(p1, p3), d = Cut(p1, p2);
                buffer.Triangle(a, b, c, normal);
                buffer.Triangle(a, c, d, normal);
            }
            else if (front == 1) buffer.Triangle(Cut(p0, p1), Cut(p0, p2), Cut(p0, p3), normal);
            else buffer.Triangle(Cut(p0, p3), Cut(p1, p3), Cut(p2, p3), normal);
        }

        // The slice of a hypersphere is a sphere that shrinks with distance from the centre.
        static void AddSphereSlice(MeshBuffer buffer, View4D view, Body4D body, float depth)
        {
            const int Rings = 16, Segments = 28;
            float R = body.OuterRadius;
            float r = Mathf.Sqrt(R * R - depth * depth);
            Vector3 centre = view.Project(body.position);
            Vector4 centre4 = body.position - view.ana * depth;
            Color color = Lit(body, body.color);
            color.a = 0; // tells the shader to draw the ball pattern
            int first = buffer.positions.Count;
            for (int i = 0; i <= Rings; i++)
            {
                float polar = Mathf.PI * i / Rings;
                for (int j = 0; j <= Segments; j++)
                {
                    float around = 2 * Mathf.PI * j / Segments;
                    var n = new Vector3(Mathf.Sin(polar) * Mathf.Cos(around), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(around));
                    buffer.Add(centre + n * r, n, color, body.ToLocal(centre4 + view.Lift(n * r)) / body.shape.outerRadius);
                }
            }
            for (int i = 0; i < Rings; i++)
                for (int j = 0; j < Segments; j++)
                {
                    int a = first + i * (Segments + 1) + j, b = a + 1, c = a + Segments + 1, d = c + 1;
                    Vector3 n = buffer.normals[a] + buffer.normals[d];
                    if (i > 0) buffer.Triangle(a, b, d, n);
                    if (i < Rings - 1) buffer.Triangle(a, d, c, n);
                }
        }

        /// <summary>
        /// Draws all edges of a body, including those outside the slice, flattened into 3D.
        /// With perspective, parts further along the hidden axis look smaller, as in the classic
        /// "cube within a cube" picture of a tesseract.
        /// </summary>
        public static void AddGhost(MeshBuffer buffer, View4D view, Body4D body, Vector3 camera, bool perspective)
        {
            if (body.shape.isSphere)
            {
                // One great circle in each of the six coordinate planes.
                const int Segments = 32;
                for (int i = 0; i < 4; i++)
                    for (int j = i + 1; j < 4; j++)
                    {
                        Vector4 previous = Vector4.zero;
                        for (int s = 0; s <= Segments; s++)
                        {
                            float angle = 2 * Mathf.PI * s / Segments;
                            Vector4 p = Vector4.zero;
                            p[i] = Mathf.Cos(angle) * body.shape.outerRadius;
                            p[j] = Mathf.Sin(angle) * body.shape.outerRadius;
                            p = body.ToWorld(p);
                            if (s > 0) AddLine(buffer, view, body, previous, p, camera, perspective, 0.5f);
                            previous = p;
                        }
                    }
                return;
            }
            foreach (var e in body.shape.edges)
                AddLine(buffer, view, body, body.ToWorld(body.shape.slicePoints[e.x]), body.ToWorld(body.shape.slicePoints[e.y]),
                    camera, perspective, 1f);
        }

        /// <summary>Draws the edges of a collision part: green if solid, yellow for a trigger.</summary>
        public static void AddOutline(MeshBuffer buffer, View4D view, Part4D part, Vector3 camera)
        {
            Color tint = part.trigger ? new Color(1, 0.85f, 0.2f) : new Color(0.35f, 1, 0.35f);
            void Line(Vector4 a, Vector4 b) => AddLine(buffer, view.Project(a), view.Project(b),
                Fade(tint, view.Depth(a)), Fade(tint, view.Depth(b)), camera);
            var shape = part.shape;
            if (shape.isSphere)
            {
                const int Segments = 24;
                for (int i = 0; i < 4; i++)
                    for (int j = i + 1; j < 4; j++)
                        for (int s = 0; s < Segments; s++) Line(Circle(i, j, s), Circle(i, j, s + 1));
                Vector4 Circle(int i, int j, int s)
                {
                    float angle = 2 * Mathf.PI * s / Segments;
                    Vector4 p = Vector4.zero;
                    p[i] = Mathf.Cos(angle) * shape.outerRadius;
                    p[j] = Mathf.Sin(angle) * shape.outerRadius;
                    return part.ToWorld(p);
                }
            }
            else if (shape.edges.Length > 0 && !(shape is ModelShape4D))
                foreach (var e in shape.edges) Line(part.ToWorld(shape.slicePoints[e.x]), part.ToWorld(shape.slicePoints[e.y]));
            else
            {
                // A fitted hull only knows its corners. Find the outermost one in each of many directions,
                // and join those of neighbouring directions into a cage.
                var normals = ModelShape4D.CommonNormals;
                for (int f = 0; f < normals.Length; f++)
                {
                    float best = float.MinValue;
                    for (int i = 0; i < shape.vertices.Length; i++)
                    {
                        float d = Vector4.Dot(normals[f], shape.vertices[i]);
                        if (d > best + 1e-5f) { best = d; outermost[f] = i; }
                    }
                }
                drawn.Clear();
                foreach (var pair in ModelShape4D.CommonNeighbours)
                {
                    int a = Mathf.Min(outermost[pair.x], outermost[pair.y]), b = Mathf.Max(outermost[pair.x], outermost[pair.y]);
                    if (a != b && drawn.Add((a, b))) Line(part.ToWorld(shape.vertices[a]), part.ToWorld(shape.vertices[b]));
                }
            }
        }

        static readonly int[] outermost = new int[80];
        static readonly HashSet<(int, int)> drawn = new HashSet<(int, int)>();

        static Color Fade(Color color, float depth)
        {
            color.a = 0.9f / (1 + depth * depth * 1.5f);
            return color;
        }

        static void AddLine(MeshBuffer buffer, View4D view, Body4D body, Vector4 from, Vector4 to,
            Vector3 camera, bool perspective, float strength)
        {
            AddLine(buffer, GhostPoint(view, body, from, perspective), GhostPoint(view, body, to, perspective),
                DepthColor(view.Depth(from), strength), DepthColor(view.Depth(to), strength), camera);
        }

        static void AddLine(MeshBuffer buffer, Vector3 a, Vector3 b, Color ca, Color cb, Vector3 camera)
        {
            Vector3 side = Vector3.Cross(b - a, (a + b) * 0.5f - camera).normalized;
            Vector3 wa = side * (0.004f + 0.0012f * Vector3.Distance(a, camera));
            Vector3 wb = side * (0.004f + 0.0012f * Vector3.Distance(b, camera));
            int i = buffer.Add(a - wa, side, ca, Vector4.zero);
            buffer.Add(a + wa, side, ca, Vector4.zero);
            buffer.Add(b + wb, side, cb, Vector4.zero);
            buffer.Add(b - wb, side, cb, Vector4.zero);
            buffer.indices.Add(i); buffer.indices.Add(i + 1); buffer.indices.Add(i + 2);
            buffer.indices.Add(i); buffer.indices.Add(i + 2); buffer.indices.Add(i + 3);
        }

        static Vector3 GhostPoint(View4D view, Body4D body, Vector4 p, bool perspective)
        {
            Vector3 q = view.Project(p);
            if (!perspective) return q;
            Vector3 centre = view.Project(body.position);
            float focus = body.OuterRadius * 2.2f;
            float scale = focus / (focus + view.Depth(p) - view.Depth(body.position));
            return centre + (q - centre) * scale;
        }

        /// <summary>Orange on the ana side (+), blue on the kata side (-), white in the slice.</summary>
        public static Color DepthColor(float depth, float strength = 1f)
        {
            var side = depth > 0 ? new Color(1f, 0.5f, 0.12f) : new Color(0.2f, 0.55f, 1f);
            Color c = Color.Lerp(Color.white, side, Mathf.Clamp01(Mathf.Abs(depth) * 2.5f));
            c.a = strength * 0.75f / (1f + depth * depth * 0.8f);
            return c;
        }
    }
}
