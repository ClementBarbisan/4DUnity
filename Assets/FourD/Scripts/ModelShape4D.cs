using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    public enum Lift4D
    {
        /// <summary>Same model all along W, like a cube becoming a tesseract.</summary>
        Extrude,
        /// <summary>Full size in the middle of W, rounding down to a point at both ends.</summary>
        Inflate,
        /// <summary>The +X half swept around the X-W plane, like a ball becoming a hypersphere.</summary>
        Revolve
    }

    /// <summary>Triangles gathered from one or more meshes, in the space of the root object.</summary>
    public class ModelSource
    {
        public struct Surface { public Color color; public Texture texture; }

        public readonly List<Vector3> positions = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<Surface> surfaces = new List<Surface>();
        public readonly List<List<int>> triangles = new List<List<int>>(); // one list per surface

        public void Add(Mesh mesh, Matrix4x4 matrix, Material[] materials)
        {
            int first = positions.Count;
            Vector3[] v = mesh.vertices, n = mesh.normals;
            Vector2[] uv = mesh.uv;
            Matrix4x4 normalMatrix = matrix.inverse.transpose;
            bool flip = matrix.determinant < 0;
            bool hasNormals = n.Length == v.Length;
            for (int i = 0; i < v.Length; i++)
            {
                positions.Add(matrix.MultiplyPoint3x4(v[i]));
                normals.Add(hasNormals ? normalMatrix.MultiplyVector(n[i]).normalized : Vector3.zero);
                uvs.Add(uv.Length == v.Length ? uv[i] : Vector2.zero);
            }
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                var list = new List<int>();
                int[] source = mesh.GetTriangles(s);
                for (int i = 0; i < source.Length; i += 3)
                {
                    int a = first + source[i], b = first + source[i + (flip ? 2 : 1)], c = first + source[i + (flip ? 1 : 2)];
                    Vector3 face = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                    if (face.sqrMagnitude < 1e-16f) continue;
                    if (!hasNormals) { normals[a] += face; normals[b] += face; normals[c] += face; }
                    list.Add(a); list.Add(b); list.Add(c);
                }
                triangles.Add(list);
                surfaces.Add(ReadMaterial(materials.Length > 0 ? materials[Mathf.Min(s, materials.Length - 1)] : null));
            }
            if (!hasNormals) for (int i = first; i < normals.Count; i++) normals[i] = normals[i].normalized;
        }

        static Surface ReadMaterial(Material m)
        {
            var s = new Surface { color = Color.white };
            if (m == null) return s;
            if (m.HasProperty("_BaseColor")) s.color = m.GetColor("_BaseColor");
            else if (m.HasProperty("_Color")) s.color = m.GetColor("_Color");
            if (m.HasProperty("_BaseMap")) s.texture = m.GetTexture("_BaseMap");
            else if (m.HasProperty("_MainTex")) s.texture = m.GetTexture("_MainTex");
            s.color.a = 1;
            return s;
        }

        /// <summary>Discards everything on the -X side of the given plane.</summary>
        public void ClipToPositiveX(float x)
        {
            var polygon = new List<int>();
            foreach (var list in triangles)
            {
                var old = list.ToArray();
                list.Clear();
                for (int t = 0; t < old.Length; t += 3)
                {
                    polygon.Clear();
                    for (int k = 0; k < 3; k++)
                    {
                        int i = old[t + k], j = old[t + (k + 1) % 3];
                        float di = positions[i].x - x, dj = positions[j].x - x;
                        if (di >= 0) polygon.Add(i);
                        if (di * dj < 0)
                        {
                            float f = di / (di - dj);
                            Vector3 p = Vector3.Lerp(positions[i], positions[j], f);
                            p.x = x;
                            positions.Add(p);
                            normals.Add(Vector3.Lerp(normals[i], normals[j], f).normalized);
                            uvs.Add(Vector2.Lerp(uvs[i], uvs[j], f));
                            polygon.Add(positions.Count - 1);
                        }
                    }
                    for (int k = 1; k + 1 < polygon.Count; k++)
                    {
                        list.Add(polygon[0]); list.Add(polygon[k]); list.Add(polygon[k + 1]);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A 4D solid built from a 3D triangle mesh. Triangles swept through the 4th dimension become
    /// prisms, stored as tetrahedra. Collisions use a convex hull approximation of the result.
    /// </summary>
    public class ModelShape4D : Shape4D
    {
        const int TetraBudget = 150000;

        public Vector4[] pointNormals;
        public Vector2[] pointUvs;
        public List<ModelSource.Surface> surfaces;
        public Vector4[] tetraNormals; // true outward directions, used for orientation rather than shading
        public int[] surfaceStart; // first tetrahedron of each surface, plus the total

        // Flat ends of an extrusion: the model's whole interior, so they are filled when drawn.
        public int[] capTriangles;
        public Vector4[] capTriangleNormals;
        public int capOffset; // from a point at the -W end to the same point at the +W end

        public static ModelShape4D Create(string name, ModelSource model, Lift4D mode, float thickness, int layers)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (var list in model.triangles)
                foreach (int i in list)
                {
                    if (any) bounds.Encapsulate(model.positions[i]);
                    else { bounds = new Bounds(model.positions[i], Vector3.zero); any = true; }
                }
            if (!any) return null;

            Vector3 centre = bounds.center;
            if (mode == Lift4D.Revolve) model.ClipToPositiveX(centre.x);

            int triangleCount = 0;
            foreach (var list in model.triangles) triangleCount += list.Count / 3;
            if (triangleCount == 0) return null;
            int most = Mathf.Max(4, TetraBudget / (3 * triangleCount));
            layers = mode == Lift4D.Extrude ? 1 : Mathf.Clamp(layers, 4, most);
            bool ring = mode == Lift4D.Revolve;

            var outline = FindOutline(model, bounds, ring);

            // Place a copy of every vertex on each layer.
            int n = model.positions.Count, rows = ring ? layers : layers + 1;
            var shape = new ModelShape4D
            {
                name = name, surfaces = model.surfaces, slicePoints = new Vector4[n * rows],
                pointNormals = new Vector4[n * rows], pointUvs = new Vector2[n * rows]
            };
            float half = thickness * 0.5f;
            for (int row = 0; row < rows; row++)
            {
                float t = (float)row / layers;
                float angle = ring ? 2 * Mathf.PI * t : Mathf.PI * (t - 0.5f);
                float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = model.positions[i] - centre, m = model.normals[i];
                    Vector4 q, normal;
                    switch (mode)
                    {
                        case Lift4D.Inflate:
                            q = new Vector4(p.x * cos, p.y * cos, p.z * cos, half * sin);
                            normal = new Vector4(m.x * half * cos, m.y * half * cos, m.z * half * cos, sin * Vector3.Dot(m, p));
                            break;
                        case Lift4D.Revolve:
                            q = new Vector4(p.x * cos, p.y, p.z, p.x * sin);
                            normal = new Vector4(m.x * cos, m.y, m.z, m.x * sin);
                            break;
                        default:
                            q = new Vector4(p.x, p.y, p.z, row == 0 ? -half : half);
                            normal = m;
                            break;
                    }
                    shape.slicePoints[row * n + i] = q;
                    shape.pointNormals[row * n + i] = normal.normalized;
                    shape.pointUvs[row * n + i] = model.uvs[i];
                }
            }

            int[] weld = Weld(model.positions, bounds.size.magnitude * 1e-5f);
            shape.BuildTetrahedra(model, weld, n, layers, rows, mode, half, centre);
            if (mode == Lift4D.Extrude) shape.BuildCaps(model, n);
            shape.BuildOutline(outline, n, rows, ring);
            shape.CentreMass(triangleCount);
            shape.BuildHull();
            return shape;
        }

        // Meshes duplicate vertices along texture seams; give those copies one shared number.
        static int[] Weld(List<Vector3> positions, float cell)
        {
            cell = Mathf.Max(cell, 1e-7f);
            var seen = new Dictionary<(long, long, long), int>();
            var weld = new int[positions.Count];
            for (int i = 0; i < weld.Length; i++)
            {
                Vector3 p = positions[i] / cell;
                var key = ((long)System.Math.Round(p.x), (long)System.Math.Round(p.y), (long)System.Math.Round(p.z));
                if (!seen.TryGetValue(key, out weld[i])) seen[key] = weld[i] = i;
            }
            return weld;
        }

        void BuildTetrahedra(ModelSource model, int[] weld, int n, int layers, int rows,
            Lift4D mode, float half, Vector3 centre)
        {
            var tets = new List<Tetra>();
            var facing = new List<Vector4>();
            bool ring = mode == Lift4D.Revolve;
            surfaceStart = new int[model.triangles.Count + 1];
            for (int s = 0; s < model.triangles.Count; s++)
            {
                var list = model.triangles[s];
                for (int t = 0; t < list.Count; t += 3)
                {
                    Vector3 pa = model.positions[list[t]], pb = model.positions[list[t + 1]], pc = model.positions[list[t + 2]];
                    Vector3 face = Vector3.Cross(pb - pa, pc - pa).normalized;
                    float height = Vector3.Dot(face, pa - centre);
                    // A consistent corner order makes neighbouring prisms split their shared side alike.
                    int a = list[t], b = list[t + 1], c = list[t + 2];
                    if (weld[a] > weld[b]) (a, b) = (b, a);
                    if (weld[b] > weld[c]) (b, c) = (c, b);
                    if (weld[a] > weld[b]) (a, b) = (b, a);
                    for (int row = 0; row < layers; row++)
                    {
                        int lo = row * n, hi = (row + 1) % rows * n;
                        tets.Add(new Tetra { a = lo + a, b = lo + b, c = lo + c, d = hi + c, facet = s });
                        tets.Add(new Tetra { a = lo + a, b = lo + b, c = hi + b, d = hi + c, facet = s });
                        tets.Add(new Tetra { a = lo + a, b = hi + a, c = hi + b, d = hi + c, facet = s });

                        // Which way is out, halfway between the two layers.
                        float middle = (row + 0.5f) / layers;
                        float angle = ring ? 2 * Mathf.PI * middle : Mathf.PI * (middle - 0.5f);
                        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                        Vector4 outward = face;
                        if (mode == Lift4D.Inflate)
                            outward = new Vector4(face.x * half * cos, face.y * half * cos, face.z * half * cos, sin * height);
                        else if (ring) outward = new Vector4(face.x * cos, face.y, face.z, face.x * sin);
                        for (int k = tets.Count - 3; k < tets.Count; k++) facing.Add(TetraNormal(tets[k], outward.normalized));
                    }
                }
                surfaceStart[s + 1] = tets.Count;
            }
            tetrahedra = tets.ToArray();
            tetraNormals = facing.ToArray();
        }

        Vector4 TetraNormal(in Tetra t, Vector4 outward)
        {
            Vector4 a = slicePoints[t.a], u = slicePoints[t.b] - a, v = slicePoints[t.c] - a, w = slicePoints[t.d] - a;
            float size = Mathf.Max(u.magnitude, Mathf.Max(v.magnitude, w.magnitude));
            if (size < 1e-12f) return outward;
            u /= size; v /= size; w /= size;
            // Four-dimensional cross product: perpendicular to all three edges.
            float Minor(int i, int j, int k) =>
                u[i] * (v[j] * w[k] - v[k] * w[j]) - u[j] * (v[i] * w[k] - v[k] * w[i]) + u[k] * (v[i] * w[j] - v[j] * w[i]);
            var n = new Vector4(Minor(1, 2, 3), -Minor(0, 2, 3), Minor(0, 1, 3), -Minor(0, 1, 2));
            float length = n.magnitude;
            if (length < 1e-9f) return outward;
            return n * (Mathf.Sign(Vector4.Dot(n, outward)) / length);
        }

        void BuildCaps(ModelSource model, int n)
        {
            var all = new List<int>();
            foreach (var list in model.triangles) all.AddRange(list);
            capTriangles = all.ToArray();
            capOffset = n;
            capTriangleNormals = new Vector4[all.Count / 3];
            for (int t = 0; t < capTriangleNormals.Length; t++)
            {
                Vector3 a = model.positions[all[t * 3]], b = model.positions[all[t * 3 + 1]], c = model.positions[all[t * 3 + 2]];
                capTriangleNormals[t] = Vector3.Cross(b - a, c - a).normalized;
            }
        }

        // Lines for the ghost view: the model's sharp edges or, if it is smooth, the curves where the
        // three planes through its centre cross it. Curve points are appended to the model.
        static List<Vector2Int> FindOutline(ModelSource model, Bounds bounds, bool ring)
        {
            const int MostEdges = 400;
            float size = bounds.size.magnitude, cutX = bounds.center.x + size * 1e-4f;
            int[] weld = Weld(model.positions, size * 1e-5f);
            var firstNormal = new Dictionary<(int, int), Vector3>();
            var sharp = new List<Vector2Int>();
            foreach (var list in model.triangles)
                for (int t = 0; t < list.Count; t += 3)
                {
                    Vector3 a = model.positions[list[t]], b = model.positions[list[t + 1]], c = model.positions[list[t + 2]];
                    Vector3 face = Vector3.Cross(b - a, c - a).normalized;
                    for (int k = 0; k < 3; k++)
                    {
                        int i = weld[list[t + k]], j = weld[list[t + (k + 1) % 3]];
                        if (i == j || ring && model.positions[i].x < cutX && model.positions[j].x < cutX) continue;
                        var key = i < j ? (i, j) : (j, i);
                        if (!firstNormal.TryGetValue(key, out Vector3 other)) firstNormal[key] = face;
                        else if (Vector3.Dot(face, other) < 0.85f) sharp.Add(new Vector2Int(i, j));
                    }
                }
            if (sharp.Count >= 8) return Thin(sharp, MostEdges);

            var curves = new List<Vector2Int>();
            var onEdge = new Dictionary<(int, int), int>();
            for (int axis = ring ? 1 : 0; axis < 3; axis++)
            {
                float level = bounds.center[axis] + size * 1.3e-4f; // just off centre, to miss vertices
                onEdge.Clear();
                foreach (var list in model.triangles)
                    for (int t = 0; t < list.Count; t += 3)
                    {
                        int from = -1;
                        for (int k = 0; k < 3; k++)
                        {
                            int i = weld[list[t + k]], j = weld[list[t + (k + 1) % 3]];
                            float di = model.positions[i][axis] - level, dj = model.positions[j][axis] - level;
                            if (di >= 0 == dj >= 0) continue;
                            var key = i < j ? (i, j) : (j, i);
                            if (!onEdge.TryGetValue(key, out int p))
                            {
                                onEdge[key] = p = model.positions.Count;
                                float f = di / (di - dj);
                                model.positions.Add(Vector3.Lerp(model.positions[i], model.positions[j], f));
                                model.normals.Add(model.normals[i]);
                                model.uvs.Add(model.uvs[i]);
                            }
                            if (from < 0) from = p; else curves.Add(new Vector2Int(from, p));
                        }
                    }
            }
            return Thin(curves, MostEdges);
        }

        // Repeats the outline on a few layers and joins them along the new dimension.
        void BuildOutline(List<Vector2Int> outline, int n, int rows, bool ring)
        {
            int mostJoins = ring ? 6 : 20;
            var result = new List<Vector2Int>();
            int[] outlineRows = rows == 2 ? new[] { 0, 1 }
                : ring ? new[] { 0, rows / 4, rows / 2, rows * 3 / 4 }
                : new[] { rows / 4, rows / 2, rows - 1 - rows / 4 };
            foreach (int row in outlineRows)
                foreach (var e in outline) result.Add(new Vector2Int(row * n + e.x, row * n + e.y));

            var corners = new HashSet<int>();
            foreach (var e in outline) { corners.Add(e.x); corners.Add(e.y); }
            foreach (int i in Thin(new List<int>(corners), mostJoins))
                for (int row = 0; row < (ring ? rows : rows - 1); row++)
                    result.Add(new Vector2Int(row * n + i, (row + 1) % rows * n + i));
            edges = result.ToArray();
        }

        static List<T> Thin<T>(List<T> list, int most)
        {
            if (list.Count <= most) return list;
            var result = new List<T>();
            for (int i = 0; i < most; i++) result.Add(list[(int)((long)i * list.Count / most)]);
            return result;
        }

        // Integrates over signed 4-simplices joining the boundary to the origin, then moves the centre
        // of mass there. Rotational inertia is averaged into one number, so long thin models tumble a
        // little more uniformly than they should.
        void CentreMass(int triangleCount)
        {
            double volume = 0, second = 0;
            Vector4 first = Vector4.zero;
            void Simplex(Vector4 a, Vector4 b, Vector4 c, Vector4 d, float sign)
            {
                float v = Mathf.Abs(new Matrix4x4(a, b, c, d).determinant) / 24f * sign;
                Vector4 sum = a + b + c + d;
                volume += v;
                first += sum * (v / 5f);
                second += v * (a.sqrMagnitude + b.sqrMagnitude + c.sqrMagnitude + d.sqrMagnitude + sum.sqrMagnitude) / 30f;
            }
            for (int i = 0; i < tetrahedra.Length; i++)
            {
                var t = tetrahedra[i];
                Vector4 a = slicePoints[t.a], b = slicePoints[t.b], c = slicePoints[t.c], d = slicePoints[t.d];
                Simplex(a, b, c, d, Mathf.Sign(Vector4.Dot(tetraNormals[i], a + b + c + d)));
            }
            if (capTriangles != null)
                for (int end = 0; end < 2; end++)
                    for (int t = 0; t < capTriangles.Length; t += 3)
                    {
                        Vector4 a = slicePoints[capTriangles[t] + end * capOffset];
                        Vector4 b = slicePoints[capTriangles[t + 1] + end * capOffset];
                        Vector4 c = slicePoints[capTriangles[t + 2] + end * capOffset];
                        Simplex(new Vector4(0, 0, 0, a.w), a, b, c, Mathf.Sign(Vector4.Dot(capTriangleNormals[t / 3], a)));
                    }

            Vector4 min = Vector4.positiveInfinity, max = Vector4.negativeInfinity;
            foreach (var p in slicePoints) { min = Vector4.Min(min, p); max = Vector4.Max(max, p); }
            Vector4 size = max - min;
            float box = Mathf.Max(size.x, 0.01f) * Mathf.Max(size.y, 0.01f) * Mathf.Max(size.z, 0.01f) * Mathf.Max(size.w, 0.01f);
            Vector4 centre = Vector4.zero;
            if (volume > box * 1e-3f)
            {
                centre = first / (float)volume;
                second = second / volume - centre.sqrMagnitude;
            }
            else { volume = box * 0.1f; second = size.sqrMagnitude / 12f; } // an open or paper-thin mesh
            for (int i = 0; i < slicePoints.Length; i++) slicePoints[i] -= centre;
            massCentre = centre;
            hypervolume = (float)volume;
            inertiaPerMass = Mathf.Max((float)second * 0.5f, 1e-5f);
        }

        /// <summary>Where the centre of mass lies relative to the centre of the 3D model's bounds.</summary>
        public Vector4 massCentre;

        void BuildHull()
        {
            var normals = new List<Vector4>();
            for (int i = 0; i < 81; i++) // every direction made of -1, 0 and 1
            {
                var d = new Vector4(i % 3 - 1, i / 3 % 3 - 1, i / 9 % 3 - 1, i / 27 - 1);
                if (d.sqrMagnitude > 0) normals.Add(d.normalized);
            }
            var corners = new HashSet<int>();
            facetNormals = normals.ToArray();
            facetOffsets = new float[normals.Count];
            innerRadius = float.MaxValue;
            for (int f = 0; f < facetNormals.Length; f++)
            {
                float h = float.MinValue;
                int best = 0;
                for (int i = 0; i < slicePoints.Length; i++)
                {
                    float d = Vector4.Dot(facetNormals[f], slicePoints[i]);
                    if (d > h + 1e-5f) { h = d; best = i; }
                }
                facetOffsets[f] = h;
                innerRadius = Mathf.Min(innerRadius, h);
                corners.Add(best);
            }
            innerRadius = Mathf.Max(innerRadius, 0.001f);
            var unique = new List<Vector4>();
            foreach (int i in corners)
                if (!unique.Exists(p => (p - slicePoints[i]).sqrMagnitude < 1e-8f)) unique.Add(slicePoints[i]);
            vertices = unique.ToArray();
            foreach (var p in slicePoints) outerRadius = Mathf.Max(outerRadius, p.magnitude);
        }
    }
}
