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
            mesh.GetVertices(vertexBuffer);
            mesh.GetNormals(normalBuffer);
            bool hasNormals = normalBuffer.Count == vertexBuffer.Count;
            AddVertices(vertexBuffer, normalBuffer, matrix);
            Vector2[] uv = mesh.uv;
            for (int i = 0; i < vertexBuffer.Count; i++) uvs.Add(uv.Length == vertexBuffer.Count ? uv[i] : Vector2.zero);
            bool flip = matrix.determinant < 0;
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

        static readonly List<Vector3> vertexBuffer = new List<Vector3>(), normalBuffer = new List<Vector3>();

        /// <summary>Adds only points, to move a model whose triangles are already known.</summary>
        public void AddVertices(List<Vector3> v, List<Vector3> n, Matrix4x4 matrix)
        {
            Matrix4x4 normalMatrix = matrix.inverse.transpose;
            bool hasNormals = n.Count == v.Count;
            for (int i = 0; i < v.Count; i++)
            {
                positions.Add(matrix.MultiplyPoint3x4(v[i]));
                normals.Add(hasNormals ? normalMatrix.MultiplyVector(n[i]).normalized : Vector3.zero);
            }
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
        const int TetraBudget = 150000, AnimatedTetraBudget = 40000;

        public Vector4[] pointNormals;
        public Vector2[] pointUvs;
        public List<ModelSource.Surface> surfaces;
        public int[] surfaceStart; // first tetrahedron of each surface, plus the total

        // Flat ends of an extrusion: the model's whole interior, so they are filled when drawn.
        public int[] capTriangles;
        public int capOffset; // from a point at the -W end to the same point at the +W end

        // How the 3D model was placed in 4D, so that an animated model can be placed again every frame.
        Lift4D mode;
        float half;
        int layers, rows, vertexCount;
        bool foldOntoAxis;
        Vector3 centre;
        int[] triangles;
        ModelSource current;
        Vector4[] tetraNormals; // true outward directions, kept only while the model does not change
        readonly List<(int a, int b, float f)> curvePoints = new List<(int, int, float)>();

        public static ModelShape4D Create(string name, ModelSource model, Lift4D mode, float thickness, int layers,
            bool animated = false)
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
            // Cutting would change the triangles from frame to frame, so animated models are folded instead.
            if (mode == Lift4D.Revolve && !animated) model.ClipToPositiveX(centre.x);

            int triangleCount = 0;
            foreach (var list in model.triangles) triangleCount += list.Count / 3;
            if (triangleCount == 0) return null;
            int most = Mathf.Max(4, (animated ? AnimatedTetraBudget : TetraBudget) / (3 * triangleCount));
            layers = mode == Lift4D.Extrude ? 1 : Mathf.Clamp(layers, 4, most);
            bool ring = mode == Lift4D.Revolve;

            int rows = ring ? layers : layers + 1;
            var shape = new ModelShape4D
            {
                name = name, surfaces = model.surfaces, mode = mode, half = thickness * 0.5f, layers = layers, rows = rows,
                vertexCount = model.positions.Count, foldOntoAxis = ring && animated, centre = centre, current = model
            };
            var outline = shape.FindOutline(model, bounds, ring);

            int n = model.positions.Count;
            shape.slicePoints = new Vector4[n * rows];
            shape.pointNormals = new Vector4[n * rows];
            shape.pointUvs = new Vector2[n * rows];
            for (int row = 0; row < rows; row++)
                for (int i = 0; i < n; i++) shape.pointUvs[row * n + i] = model.uvs[i];
            shape.PlacePoints();

            int[] weld = Weld(model.positions, bounds.size.magnitude * 1e-5f);
            shape.BuildTetrahedra(model, weld, n);
            if (mode == Lift4D.Extrude) shape.BuildCaps(n);
            shape.BuildOutline(outline, n, rows, ring);
            shape.CentreMass(triangleCount);
            shape.BuildHull(1);
            if (animated) shape.tetraNormals = null;
            else shape.current = null;
            return shape;
        }

        /// <summary>
        /// Moves an animated model to a new pose. The source must hold the same vertices, in the same
        /// order, as when the shape was made.
        /// </summary>
        public void Deform(ModelSource pose)
        {
            if (pose.positions.Count != vertexCount) return;
            foreach (var (a, b, f) in curvePoints)
            {
                pose.positions.Add(Vector3.Lerp(pose.positions[a], pose.positions[b], f));
                pose.normals.Add(pose.normals[a]);
            }
            current = pose;
            if (foldOntoAxis)
            {
                // Keep the axis in the middle as the model bends from side to side.
                float min = float.MaxValue, max = float.MinValue;
                foreach (var p in pose.positions) { min = Mathf.Min(min, p.x); max = Mathf.Max(max, p.x); }
                centre.x = (min + max) * 0.5f;
            }
            PlacePoints();
        }

        /// <summary>Updates the collision shape after deforming, using a sample of the points.</summary>
        public void RefreshHull()
        {
            BuildHull(Mathf.Max(1, slicePoints.Length / 1500));
            if (pieces == null) return;
            foreach (var piece in pieces) FitPiece(piece, Mathf.Max(1, piece.points.Length / 250));
        }

        Vector3 SourcePoint(int i)
        {
            Vector3 p = current.positions[i] - centre;
            if (foldOntoAxis && p.x < 0) p.x = 0;
            return p;
        }

        // Puts a copy of every vertex on each layer.
        void PlacePoints()
        {
            int n = current.positions.Count;
            float far = 0;
            for (int row = 0; row < rows; row++)
            {
                LayerAngle(row, out float cos, out float sin);
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = SourcePoint(i), m = current.normals[i];
                    Vector4 q, normal;
                    switch (mode)
                    {
                        case Lift4D.Inflate:
                            q = new Vector4(p.x * cos, p.y * cos, p.z * cos, half * sin);
                            normal = new Vector4(m.x * half * cos, m.y * half * cos, m.z * half * cos, sin * Vector3.Dot(m, p)).normalized;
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
                    q -= massCentre;
                    far = Mathf.Max(far, q.sqrMagnitude);
                    slicePoints[row * n + i] = q;
                    pointNormals[row * n + i] = normal;
                }
            }
            outerRadius = Mathf.Sqrt(far);
        }

        void LayerAngle(float row, out float cos, out float sin)
        {
            float t = row / layers;
            float angle = mode == Lift4D.Revolve ? 2 * Mathf.PI * t : Mathf.PI * (t - 0.5f);
            cos = Mathf.Cos(angle);
            sin = Mathf.Sin(angle);
        }

        /// <summary>The outward direction of a tetrahedron. Exact, unlike the smoothed shading normals.</summary>
        public Vector4 Facing(int tetra)
        {
            if (tetraNormals != null) return tetraNormals[tetra];

            // Which way is out, from the triangle it was swept from, halfway between two layers.
            int triangle = tetra / (3 * layers), row = tetra / 3 % layers;
            Vector3 a = SourcePoint(triangles[triangle * 3]);
            Vector3 face = Vector3.Cross(SourcePoint(triangles[triangle * 3 + 1]) - a, SourcePoint(triangles[triangle * 3 + 2]) - a).normalized;
            LayerAngle(row + 0.5f, out float cos, out float sin);
            Vector4 outward = face;
            if (mode == Lift4D.Inflate)
                outward = new Vector4(face.x * half * cos, face.y * half * cos, face.z * half * cos, sin * Vector3.Dot(face, a));
            else if (mode == Lift4D.Revolve) outward = new Vector4(face.x * cos, face.y, face.z, face.x * sin);
            return TetraNormal(tetrahedra[tetra], outward.normalized);
        }

        public Vector4 CapTriangleNormal(int first)
        {
            Vector3 a = slicePoints[capTriangles[first]];
            return Vector3.Cross((Vector3)slicePoints[capTriangles[first + 1]] - a,
                (Vector3)slicePoints[capTriangles[first + 2]] - a).normalized;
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

        void BuildTetrahedra(ModelSource model, int[] weld, int n)
        {
            var tets = new List<Tetra>();
            var all = new List<int>();
            surfaceStart = new int[model.triangles.Count + 1];
            for (int s = 0; s < model.triangles.Count; s++)
            {
                var list = model.triangles[s];
                all.AddRange(list);
                for (int t = 0; t < list.Count; t += 3)
                {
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
                    }
                }
                surfaceStart[s + 1] = tets.Count;
            }
            tetrahedra = tets.ToArray();
            triangles = all.ToArray();
            var facing = new Vector4[tetrahedra.Length];
            for (int t = 0; t < facing.Length; t++) facing[t] = Facing(t);
            tetraNormals = facing;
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

        void BuildCaps(int n)
        {
            capTriangles = triangles;
            capOffset = n;
        }

        // Lines for the ghost view: the model's sharp edges or, if it is smooth, the curves where the
        // three planes through its centre cross it. Curve points are appended to the model.
        List<Vector2Int> FindOutline(ModelSource model, Bounds bounds, bool ring)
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
                                curvePoints.Add((i, j, f));
                                model.positions.Add(Vector3.Lerp(model.positions[i], model.positions[j], f));
                                model.normals.Add(model.normals[i]);
                                model.uvs.Add(model.uvs[i]);
                            }
                            if (from < 0) from = p;
                            else if (!ring || model.positions[from].x > cutX || model.positions[p].x > cutX)
                                curves.Add(new Vector2Int(from, p));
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
                        Simplex(new Vector4(0, 0, 0, a.w), a, b, c, Mathf.Sign(Vector4.Dot(CapTriangleNormal(t), a)));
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

        // Every direction made of -1, 0 and 1.
        static readonly Vector4[] hullNormals = HullNormals();
        static Vector4[] HullNormals()
        {
            var normals = new List<Vector4>();
            for (int i = 0; i < 81; i++)
            {
                var d = new Vector4(i % 3 - 1, i / 3 % 3 - 1, i / 9 % 3 - 1, i / 27 - 1);
                if (d.sqrMagnitude > 0) normals.Add(d.normalized);
            }
            return normals.ToArray();
        }

        /// <summary>The directions every fitted hull has in common, and which of them are next to each other.</summary>
        public static Vector4[] CommonNormals => hullNormals;
        public static readonly List<Vector2Int> CommonNeighbours = FindNeighbours();
        static List<Vector2Int> FindNeighbours()
        {
            var result = new List<Vector2Int>();
            for (int i = 0; i < hullNormals.Length; i++)
                for (int j = i + 1; j < hullNormals.Length; j++)
                    if (Vector4.Dot(hullNormals[i], hullNormals[j]) > 0.7f) result.Add(new Vector2Int(i, j));
            return result;
        }

        const int SurfaceNormals = 24;

        // The common directions plus the most distinct ones among the model's own surfaces, so that its
        // flat sides are matched exactly. Uses the given tetrahedra, or all of them.
        Vector4[] ChooseNormals(int[] subset)
        {
            int count = subset?.Length ?? tetrahedra.Length, step = Mathf.Max(1, count / 200);
            var candidates = new List<Vector4>();
            for (int i = 0; i < count; i += step) candidates.Add(Facing(subset != null ? subset[i] : i));
            var closeness = new float[candidates.Count];
            var result = new List<Vector4>(hullNormals);
            for (int i = 0; i < closeness.Length; i++)
            {
                closeness[i] = -1;
                foreach (var n in hullNormals) closeness[i] = Mathf.Max(closeness[i], Vector4.Dot(n, candidates[i]));
            }
            for (int k = 0; k < SurfaceNormals; k++)
            {
                int best = -1;
                for (int i = 0; i < closeness.Length; i++)
                    if (candidates[i].sqrMagnitude > 0.9f && (best < 0 || closeness[i] < closeness[best])) best = i;
                if (best < 0 || closeness[best] > 0.9995f) break;
                Vector4 chosen = candidates[best];
                result.Add(chosen);
                for (int i = 0; i < closeness.Length; i++)
                    closeness[i] = Mathf.Max(closeness[i], Vector4.Dot(chosen, candidates[i]));
            }
            return result.ToArray();
        }

        void BuildHull(int stride)
        {
            FitHull(this, ChooseNormals(null), null, stride, Vector4.zero);
            outerRadius = 0;
            foreach (var p in slicePoints) outerRadius = Mathf.Max(outerRadius, p.magnitude);
        }

        static readonly int[] support = new int[80 + SurfaceNormals];

        // Wraps a shape around some of the points (all of them if none are given), measured from an origin.
        void FitHull(Shape4D hull, Vector4[] normals, int[] subset, int stride, Vector4 origin)
        {
            int count = subset?.Length ?? slicePoints.Length;
            hull.facetNormals = normals;
            if (hull.facetOffsets.Length != normals.Length) hull.facetOffsets = new float[normals.Length];
            hull.innerRadius = float.MaxValue;
            for (int f = 0; f < normals.Length; f++)
            {
                Vector4 normal = normals[f];
                float h = float.MinValue;
                for (int i = 0; i < count; i += stride)
                {
                    int point = subset != null ? subset[i] : i;
                    float d = Vector4.Dot(normal, slicePoints[point]);
                    if (d > h + 1e-5f) { h = d; support[f] = point; }
                }
                hull.facetOffsets[f] = h - Vector4.Dot(normal, origin);
                hull.innerRadius = Mathf.Min(hull.innerRadius, hull.facetOffsets[f]);
            }
            hull.innerRadius = Mathf.Max(hull.innerRadius, 0.001f);

            var unique = new List<Vector4>();
            for (int f = 0; f < normals.Length; f++)
            {
                Vector4 p = slicePoints[support[f]] - origin;
                if (!unique.Exists(q => (p - q).sqrMagnitude < 1e-8f)) unique.Add(p);
            }
            hull.vertices = unique.ToArray();
        }

        /// <summary>A convex part of the model, measured from its own centre.</summary>
        public class Piece
        {
            public readonly Shape4D shape = new Shape4D();
            public Vector4 centre;
            public int[] points, tetras;
        }

        List<Piece> pieces;
        int requestedPieces;

        /// <summary>
        /// Divides the model's surface into neighbouring patches and wraps each in its own hull, so that
        /// hollows and holes stay open.
        /// </summary>
        public List<Piece> Split(int count)
        {
            if (pieces != null && requestedPieces == count) return pieces;
            requestedPieces = count;

            // Group sample points spread over the surface by which of the moving centres is nearest.
            var centroids = new Vector4[tetrahedra.Length];
            for (int i = 0; i < centroids.Length; i++)
            {
                var t = tetrahedra[i];
                centroids[i] = (slicePoints[t.a] + slicePoints[t.b] + slicePoints[t.c] + slicePoints[t.d]) * 0.25f;
            }
            int step = Mathf.Max(1, centroids.Length / 3000);
            count = Mathf.Clamp(count, 1, (centroids.Length + step - 1) / step);
            var centres = new Vector4[count];
            centres[0] = centroids[0];
            for (int k = 1; k < count; k++) // start with points far apart
            {
                float far = -1;
                for (int i = 0; i < centroids.Length; i += step)
                {
                    float d = Nearest(centres, k, centroids[i], out _);
                    if (d > far) { far = d; centres[k] = centroids[i]; }
                }
            }
            var sums = new Vector4[count];
            var members = new int[count];
            for (int pass = 0; pass < 12; pass++)
            {
                System.Array.Clear(sums, 0, count);
                System.Array.Clear(members, 0, count);
                for (int i = 0; i < centroids.Length; i += step)
                {
                    Nearest(centres, count, centroids[i], out int k);
                    sums[k] += centroids[i];
                    members[k]++;
                }
                for (int k = 0; k < count; k++) if (members[k] > 0) centres[k] = sums[k] / members[k];
            }

            // Whole tetrahedra are shared out, corners included, so neighbours overlap and leave no gap.
            var points = new HashSet<int>[count];
            var tetras = new List<int>[count];
            for (int k = 0; k < count; k++) { points[k] = new HashSet<int>(); tetras[k] = new List<int>(); }
            for (int i = 0; i < centroids.Length; i++)
            {
                Nearest(centres, count, centroids[i], out int k);
                var t = tetrahedra[i];
                tetras[k].Add(i);
                points[k].Add(t.a); points[k].Add(t.b); points[k].Add(t.c); points[k].Add(t.d);
            }
            pieces = new List<Piece>();
            for (int k = 0; k < count; k++)
            {
                var set = points[k];
                if (set.Count == 0) continue;
                var piece = new Piece { points = new int[set.Count], tetras = tetras[k].ToArray() };
                set.CopyTo(piece.points);
                FitPiece(piece, 1);
                pieces.Add(piece);
            }
            return pieces;
        }

        static float Nearest(Vector4[] centres, int count, Vector4 p, out int index)
        {
            float best = float.MaxValue;
            index = 0;
            for (int k = 0; k < count; k++)
            {
                float d = (centres[k] - p).sqrMagnitude;
                if (d < best) { best = d; index = k; }
            }
            return best;
        }

        void FitPiece(Piece piece, int stride)
        {
            Vector4 centre = Vector4.zero;
            int used = 0;
            for (int i = 0; i < piece.points.Length; i += stride) { centre += slicePoints[piece.points[i]]; used++; }
            piece.centre = centre / used;
            piece.shape.name = name;
            FitHull(piece.shape, ChooseNormals(piece.tetras), piece.points, stride, piece.centre);
            piece.shape.outerRadius = 0;
            foreach (int i in piece.points)
                piece.shape.outerRadius = Mathf.Max(piece.shape.outerRadius, (slicePoints[i] - piece.centre).magnitude);
        }
    }
}
