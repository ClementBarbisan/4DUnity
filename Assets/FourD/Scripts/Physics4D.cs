using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    public class Body4D
    {
        public Shape4D shape;
        public Color color;
        public Vector4 position, velocity;
        public Matrix4x4 rotation = Matrix4x4.identity;
        public Bivector4 angularVelocity;
        public float invMass, invInertia;
        public Vector4[] worldVertices;
        /// <summary>Thrown or scattered bodies, which make room for newer ones.</summary>
        public bool disposable;
        /// <summary>Size relative to the shape, used by animations.</summary>
        public float scale = 1;
        /// <summary>Seconds since it appeared if it is still growing to full size, otherwise -1.</summary>
        public float growth = -1;
        /// <summary>Brightness left over from the last collision, from 0 to 1.</summary>
        public float flash;
        public bool inSlice;
        public float lastSound = -1, lastCrossing = -1;

        public float OuterRadius => shape.outerRadius * scale;
        public float InnerRadius => shape.innerRadius * scale;

        /// <param name="mass">Zero makes the body kinematic: it moves, but nothing can push it.</param>
        public Body4D(Shape4D shape, Vector4 position, float mass, Color color)
        {
            this.shape = shape;
            this.position = position;
            this.color = color;
            if (mass > 0)
            {
                invMass = 1f / mass;
                invInertia = 1f / (mass * shape.inertiaPerMass);
            }
            worldVertices = new Vector4[shape.vertices.Length];
            RefreshVertices();
        }

        public Vector4 ToLocal(Vector4 p)
        {
            p = (p - position) / scale;
            return new Vector4(Vector4.Dot(rotation.GetColumn(0), p), Vector4.Dot(rotation.GetColumn(1), p),
                Vector4.Dot(rotation.GetColumn(2), p), Vector4.Dot(rotation.GetColumn(3), p));
        }

        public Vector4 ToWorld(Vector4 p) => rotation * (p * scale) + position;
        public Vector4 VelocityAt(Vector4 offset) => velocity + angularVelocity.Apply(offset);

        public void ApplyImpulse(Vector4 impulse, Vector4 offset)
        {
            velocity += impulse * invMass;
            angularVelocity += Bivector4.Wedge(impulse, offset) * invInertia;
        }

        public void RefreshVertices()
        {
            if (worldVertices.Length != shape.vertices.Length) worldVertices = new Vector4[shape.vertices.Length];
            for (int i = 0; i < worldVertices.Length; i++) worldVertices[i] = ToWorld(shape.vertices[i]);
        }

        public float KineticEnergy => invMass == 0 ? 0
            : 0.5f * velocity.sqrMagnitude / invMass + 0.5f * angularVelocity.SqrMagnitude / invInertia;
    }

    /// <summary>Rigid-body dynamics with all four spatial dimensions simulated, inside a 4D box room.</summary>
    public class Physics4D
    {
        struct Contact
        {
            public Body4D a, b; // b is null for the room
            public Vector4 normal, ra, rb; // normal points from b to a
            public float depth, bounce, normalMass, impulse;
        }

        public struct Impact
        {
            public Body4D a, b; // b is null for the room
            public Vector4 point;
            public float speed;
        }

        /// <summary>Collisions since this list was last cleared, for sounds and effects.</summary>
        public readonly List<Impact> impacts = new List<Impact>();
        public readonly List<Body4D> bodies = new List<Body4D>();
        public Vector4 roomMin, roomMax;
        public Vector4 gravity = new Vector4(0, -9.81f, 0, 0);
        public float restitution = 0.35f, friction = 0.45f;
        public int iterations = 8;

        readonly List<Contact> contacts = new List<Contact>();

        public void Step(float dt)
        {
            foreach (var body in bodies)
            {
                if (body.invMass > 0) body.velocity += gravity * dt;
                body.RefreshVertices();
            }

            contacts.Clear();
            for (int i = 0; i < bodies.Count; i++)
            {
                if (bodies[i].invMass > 0) CollideRoom(bodies[i]);
                for (int j = i + 1; j < bodies.Count; j++) CollidePair(bodies[i], bodies[j]);
            }

            for (int it = 0; it < iterations; it++)
                for (int c = 0; c < contacts.Count; c++) contacts[c] = Solve(contacts[c], dt);

            foreach (var body in bodies)
            {
                if (body.invMass > 0)
                {
                    // Light air drag, much stronger once nearly at rest so piles settle.
                    float speed = body.velocity.sqrMagnitude
                                  + body.angularVelocity.SqrMagnitude * body.shape.inertiaPerMass;
                    float damping = Mathf.Exp(-dt * (speed < 0.01f ? 4f : 0.08f));
                    body.velocity *= damping;
                    body.angularVelocity *= damping;
                }
                body.position += body.velocity * dt;
                body.rotation = Math4D.Integrate(body.rotation, body.angularVelocity, dt);
            }
        }

        void CollideRoom(Body4D body)
        {
            float reach = body.OuterRadius;
            for (int axis = 0; axis < 4; axis++)
                for (int side = -1; side <= 1; side += 2)
                {
                    float wall = side < 0 ? roomMin[axis] : roomMax[axis];
                    if (side * (wall - body.position[axis]) > reach) continue;
                    Vector4 normal = Vector4.zero;
                    normal[axis] = -side;
                    if (body.shape.isSphere)
                    {
                        AddContact(body, null, normal, body.position - normal * reach,
                            reach - side * (wall - body.position[axis]));
                        continue;
                    }
                    foreach (var v in body.worldVertices)
                    {
                        float depth = side * (v[axis] - wall);
                        if (depth > 0) AddContact(body, null, normal, v, depth);
                    }
                }
        }

        void CollidePair(Body4D a, Body4D b)
        {
            if (a.invMass == 0 && b.invMass == 0) return;
            Vector4 delta = a.position - b.position;
            float reach = a.OuterRadius + b.OuterRadius;
            float sqr = delta.sqrMagnitude;
            if (sqr > reach * reach) return;

            if (a.shape.isSphere && b.shape.isSphere)
            {
                float dist = Mathf.Sqrt(sqr);
                Vector4 n = dist > 1e-5f ? delta / dist : new Vector4(0, 1, 0, 0);
                AddContact(a, b, n, b.position + n * b.OuterRadius, reach - dist);
                return;
            }
            // Corners of each against cells of the other, plus the inscribed hyperspheres. The latter
            // is exact for hypersphere bodies and catches edge-on contacts that no corner reaches.
            if (!b.shape.isSphere) { CornersAgainstCells(a, b); InnerSphereAgainstCells(a, b); }
            if (!a.shape.isSphere) { CornersAgainstCells(b, a); InnerSphereAgainstCells(b, a); }
        }

        void CornersAgainstCells(Body4D a, Body4D b)
        {
            float reach = b.OuterRadius * b.OuterRadius;
            foreach (var v in a.worldVertices)
            {
                if ((v - b.position).sqrMagnitude > reach) continue;
                float d = b.shape.MaxPlaneDistance(b.ToLocal(v), out int facet) * b.scale;
                if (d < 0) AddContact(a, b, b.rotation * b.shape.facetNormals[facet], v, -d);
            }
        }

        void InnerSphereAgainstCells(Body4D a, Body4D b)
        {
            float r = a.InnerRadius;
            Vector4 centre = b.ToLocal(a.position);
            float d = b.shape.MaxPlaneDistance(centre, out int facet) * b.scale;
            if (d > r) return;
            if (d <= 0)
            {
                Vector4 n = b.rotation * b.shape.facetNormals[facet];
                AddContact(a, b, n, a.position - n * r, r - d);
                return;
            }
            Vector4 closest = b.shape.ClosestPoint(centre);
            Vector4 offset = centre - closest;
            float dist = offset.magnitude * b.scale;
            if (dist < r && dist > 1e-5f)
                AddContact(a, b, b.rotation * offset.normalized, b.ToWorld(closest), r - dist);
        }

        void AddContact(Body4D a, Body4D b, Vector4 normal, Vector4 point, float depth)
        {
            var c = new Contact { a = a, b = b, normal = normal, depth = depth, ra = point - a.position };
            if (b != null) c.rb = point - b.position;
            float approach = Vector4.Dot(RelativeVelocity(c), normal);
            c.bounce = approach < -0.6f ? -approach * restitution : 0;
            c.normalMass = 1f / InverseMass(c, normal);
            contacts.Add(c);
            if (approach < -0.6f) Report(a, b, point, -approach);
        }

        // Keeps the hardest contact of each touching pair.
        void Report(Body4D a, Body4D b, Vector4 point, float speed)
        {
            var hit = new Impact { a = a, b = b, point = point, speed = speed };
            for (int i = impacts.Count - 1; i >= 0; i--)
                if (impacts[i].a == a && impacts[i].b == b || impacts[i].a == b && impacts[i].b == a)
                {
                    if (impacts[i].speed < speed) impacts[i] = hit;
                    return;
                }
            if (impacts.Count < 64) impacts.Add(hit);
        }

        static Vector4 RelativeVelocity(in Contact c) =>
            c.b == null ? c.a.VelocityAt(c.ra) : c.a.VelocityAt(c.ra) - c.b.VelocityAt(c.rb);

        static float InverseMass(in Contact c, Vector4 dir)
        {
            float k = c.a.invMass + Bivector4.Wedge(dir, c.ra).SqrMagnitude * c.a.invInertia;
            if (c.b != null) k += c.b.invMass + Bivector4.Wedge(dir, c.rb).SqrMagnitude * c.b.invInertia;
            return k;
        }

        Contact Solve(Contact c, float dt)
        {
            float push = Mathf.Min(Mathf.Max(0, c.depth - 0.004f) * 0.08f / dt, 2f);
            float vn = Vector4.Dot(RelativeVelocity(c), c.normal);
            float total = Mathf.Max(0, c.impulse + (Mathf.Max(c.bounce, push) - vn) * c.normalMass);
            Apply(c, c.normal * (total - c.impulse));
            c.impulse = total;

            // Friction acts in the three directions along the surface.
            Vector4 v = RelativeVelocity(c);
            Vector4 slide = v - c.normal * Vector4.Dot(v, c.normal);
            float speed = slide.magnitude;
            if (speed > 1e-5f)
            {
                Vector4 dir = slide / speed;
                Apply(c, dir * -Mathf.Min(speed / InverseMass(c, dir), friction * c.impulse / iterations));
            }
            return c;
        }

        static void Apply(in Contact c, Vector4 impulse)
        {
            c.a.ApplyImpulse(impulse, c.ra);
            c.b?.ApplyImpulse(-impulse, c.rb);
        }
    }
}
