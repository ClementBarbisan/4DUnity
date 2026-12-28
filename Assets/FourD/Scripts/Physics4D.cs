using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    /// <summary>One convex piece of a body's collision shape.</summary>
    public class Part4D
    {
        public Shape4D shape;
        /// <summary>Place and orientation within the body.</summary>
        public Vector4 offset;
        public Matrix4x4 turn = Matrix4x4.identity;
        /// <summary>Set for a piece of a model, which moves when the model is animated.</summary>
        public ModelShape4D.Piece piece;

        public Collider4D owner; // null for automatic shapes
        public bool trigger;
        public float bounciness = -1, friction = -1; // -1 uses the room's setting

        // Where the part is now, updated at every step.
        public Body4D body;
        public Vector4 position;
        public Matrix4x4 rotation = Matrix4x4.identity;
        public float scale = 1;
        public Vector4[] worldVertices;

        public Part4D(Shape4D shape)
        {
            this.shape = shape;
            worldVertices = new Vector4[shape.vertices.Length];
        }

        public float OuterRadius => shape.outerRadius * scale;
        public float InnerRadius => shape.innerRadius * scale;

        public Vector4 ToWorld(Vector4 p) => rotation * (p * scale) + position;

        public Vector4 ToLocal(Vector4 p)
        {
            p = (p - position) / scale;
            return new Vector4(Vector4.Dot(rotation.GetColumn(0), p), Vector4.Dot(rotation.GetColumn(1), p),
                Vector4.Dot(rotation.GetColumn(2), p), Vector4.Dot(rotation.GetColumn(3), p));
        }

        public void Refresh(Body4D owningBody)
        {
            body = owningBody;
            if (piece != null) offset = piece.centre;
            position = body.ToWorld(offset);
            rotation = body.rotation * turn;
            scale = body.scale;
            if (worldVertices.Length != shape.vertices.Length) worldVertices = new Vector4[shape.vertices.Length];
            for (int i = 0; i < worldVertices.Length; i++) worldVertices[i] = ToWorld(shape.vertices[i]);
        }

        /// <summary>Tests a hypersphere against this part. The normal points from the part to the sphere.</summary>
        public bool Touches(Vector4 centre, float radius, out Vector4 normal, out Vector4 point, out float depth)
        {
            normal = new Vector4(0, 1, 0, 0);
            point = centre;
            depth = 0;
            if (shape.isSphere)
            {
                Vector4 delta = centre - position;
                float gap = delta.magnitude;
                depth = radius + OuterRadius - gap;
                if (gap > 1e-5f) normal = delta / gap;
                point = position + normal * OuterRadius;
                return depth > 0;
            }
            Vector4 local = ToLocal(centre);
            float d = shape.MaxPlaneDistance(local, out int facet) * scale;
            if (d > radius) return false;
            if (d <= 0)
            {
                normal = rotation * shape.facetNormals[facet];
                point = centre - normal * radius;
                depth = radius - d;
                return true;
            }
            Vector4 closest = shape.ClosestPoint(local);
            Vector4 offsetFromSurface = local - closest;
            float distance = offsetFromSurface.magnitude * scale;
            if (distance >= radius || distance < 1e-5f) return false;
            normal = rotation * offsetFromSurface.normalized;
            point = ToWorld(closest);
            depth = radius - distance;
            return true;
        }
    }

    public class Body4D
    {
        public Shape4D shape;
        public Color color;
        public Vector4 position, velocity;
        public Matrix4x4 rotation = Matrix4x4.identity;
        public Bivector4 angularVelocity;
        public float invMass, invInertia;
        /// <summary>What the body collides with. By default a single part with the body's own shape.</summary>
        public Part4D[] parts;
        /// <summary>Not drawn: obstacles and the player.</summary>
        public bool hidden;
        /// <summary>The converted model this body shows, if any.</summary>
        public Model4D model;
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
        /// <summary>Distance from the centre that the collision parts reach.</summary>
        public float Reach { get; private set; }
        public bool HasTrigger { get; private set; }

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
            parts = new[] { new Part4D(shape) };
            Refresh();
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

        /// <summary>Moves the collision parts to where the body is.</summary>
        public void Refresh()
        {
            Reach = 0;
            HasTrigger = false;
            foreach (var part in parts)
            {
                part.Refresh(this);
                Reach = Mathf.Max(Reach, part.offset.magnitude * scale + part.OuterRadius);
                HasTrigger |= part.trigger;
            }
        }

        /// <summary>Sets the velocity that brings a kinematic body to a pose after the given time.</summary>
        public void MoveTo(Vector4 target, Matrix4x4 orientation, float duration)
        {
            if ((target - position).sqrMagnitude > 1) // a jump, not a movement
            {
                position = target;
                rotation = orientation;
            }
            velocity = (target - position) / duration;
            angularVelocity = Math4D.Difference(rotation, orientation) * (1 / duration);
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
            public float depth, bounce, friction, normalMass, impulse;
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

        /// <summary>Which bodies have touched which colliders since this set was last cleared.</summary>
        public readonly HashSet<(Collider4D, Body4D)> touches = new HashSet<(Collider4D, Body4D)>();

        readonly List<Contact> contacts = new List<Contact>();
        bool sensing, touched; // for the pair of parts being tested

        public void Step(float dt)
        {
            foreach (var body in bodies)
            {
                if (body.invMass > 0) body.velocity += gravity * dt;
                body.Refresh();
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
            sensing = false;
            foreach (var part in body.parts)
            {
                if (part.trigger) continue;
                float reach = part.OuterRadius;
                for (int axis = 0; axis < 4; axis++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float wall = side < 0 ? roomMin[axis] : roomMax[axis];
                        float gap = side * (wall - part.position[axis]);
                        if (gap > reach) continue;
                        Vector4 normal = Vector4.zero;
                        normal[axis] = -side;
                        if (part.shape.isSphere)
                        {
                            AddContact(part, null, normal, part.position - normal * reach, reach - gap);
                            continue;
                        }
                        foreach (var v in part.worldVertices)
                        {
                            float depth = side * (v[axis] - wall);
                            if (depth > 0) AddContact(part, null, normal, v, depth);
                        }
                    }
            }
        }

        void CollidePair(Body4D a, Body4D b)
        {
            bool fixedPair = a.invMass == 0 && b.invMass == 0;
            if (fixedPair && !a.HasTrigger && !b.HasTrigger) return;
            float reach = a.Reach + b.Reach;
            if ((a.position - b.position).sqrMagnitude > reach * reach) return;

            foreach (var p in a.parts)
                foreach (var q in b.parts)
                {
                    sensing = p.trigger || q.trigger;
                    if (fixedPair && !sensing) continue;
                    float limit = p.OuterRadius + q.OuterRadius;
                    if ((p.position - q.position).sqrMagnitude > limit * limit) continue;
                    touched = false;
                    CollideParts(p, q);
                    if (!touched) continue;
                    if (p.owner is not null) touches.Add((p.owner, b));
                    if (q.owner is not null) touches.Add((q.owner, a));
                }
        }

        void CollideParts(Part4D a, Part4D b)
        {
            // Corners of each against cells of the other, plus the inscribed hyperspheres. The latter
            // is exact for hyperspheres and catches edge-on contacts that no corner reaches.
            if (b.shape.isSphere) { InnerSphereAgainst(b, a); return; }
            InnerSphereAgainst(a, b);
            if (a.shape.isSphere || sensing && touched) return;
            InnerSphereAgainst(b, a);
            CornersAgainstCells(a, b);
            CornersAgainstCells(b, a);
        }

        void InnerSphereAgainst(Part4D ball, Part4D part)
        {
            if (part.Touches(ball.position, ball.InnerRadius, out Vector4 normal, out Vector4 point, out float depth))
                AddContact(ball, part, normal, point, depth);
        }

        void CornersAgainstCells(Part4D a, Part4D b)
        {
            Vector4[] normals = b.shape.facetNormals;
            float[] offsets = b.shape.facetOffsets;
            Vector4 centre = b.ToLocal(a.position);
            float reach = b.OuterRadius * b.OuterRadius;
            foreach (var v in a.worldVertices)
            {
                if ((v - b.position).sqrMagnitude > reach) continue;
                Vector4 p = b.ToLocal(v);
                float best = float.MinValue;
                int facet = 0;
                for (int i = 0; i < normals.Length && best < 0; i++)
                {
                    float d = Vector4.Dot(normals[i], p) - offsets[i];
                    if (d > best) { best = d; facet = i; }
                }
                if (best >= 0) continue;
                if (Vector4.Dot(normals[facet], centre - p) < 0)
                    FindFront(b, p, centre, Mathf.Min(a.OuterRadius, b.OuterRadius) * 0.4f, ref best, ref facet);
                AddContact(a, b, b.rotation * normals[facet], v, -best * b.scale);
                if (sensing) return;
            }
        }

        // The nearest way out for this corner leads away from its own part. If that is because it went past
        // the middle of a thin wall, push it back through the front instead, or it would get stuck.
        static void FindFront(Part4D wall, Vector4 corner, Vector4 centre, float thin, ref float distance, ref int facet)
        {
            Vector4[] normals = wall.shape.facetNormals;
            float back = distance, front = -thin / wall.scale - back;
            int found = -1;
            for (int i = 0; i < normals.Length; i++)
            {
                if (Vector4.Dot(normals[i], normals[facet]) > -0.7f || Vector4.Dot(normals[i], centre - corner) <= 0) continue;
                float d = Vector4.Dot(normals[i], corner) - wall.shape.facetOffsets[i];
                if (d > front) { front = d; found = i; }
            }
            if (found < 0) return;
            distance = front;
            facet = found;
        }

        void AddContact(Part4D p, Part4D q, Vector4 normal, Vector4 point, float depth)
        {
            touched = true;
            if (sensing) return;
            Body4D a = p.body, b = q?.body;
            var c = new Contact { a = a, b = b, normal = normal, depth = depth, ra = point - a.position };
            if (b != null) c.rb = point - b.position;
            float approach = Vector4.Dot(RelativeVelocity(c), normal);
            c.bounce = approach < -0.6f ? -approach * Mix(p.bounciness, q?.bounciness ?? -1, restitution) : 0;
            c.friction = Mix(p.friction, q?.friction ?? -1, friction);
            c.normalMass = 1f / InverseMass(c, normal);
            contacts.Add(c);
            if (approach < -0.6f) Report(a, b, point, -approach);
        }

        // The average of the settings that were given, or the room's if neither was.
        static float Mix(float a, float b, float room) =>
            a < 0 ? (b < 0 ? room : b) : b < 0 ? a : (a + b) * 0.5f;

        /// <summary>
        /// Moves a hypersphere out of every solid part it overlaps. Bodies that can be pushed give way, so
        /// they only hold it back partly.
        /// </summary>
        public Vector4 PushOut(Vector4 centre, float radius, Body4D ignore)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                foreach (var body in bodies)
                {
                    if (body == ignore) continue;
                    float reach = body.Reach + radius;
                    if ((body.position - centre).sqrMagnitude > reach * reach) continue;
                    if (body.invMass > 0 && pass > 0) continue;
                    foreach (var part in body.parts)
                    {
                        if (part.trigger || !part.Touches(centre, radius, out Vector4 normal, out _, out float depth)) continue;
                        centre += normal * (body.invMass > 0 ? depth * 0.5f : depth);
                        moved = true;
                    }
                }
                if (!moved) break;
            }
            return centre;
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
                Apply(c, dir * -Mathf.Min(speed / InverseMass(c, dir), c.friction * c.impulse / iterations));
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
