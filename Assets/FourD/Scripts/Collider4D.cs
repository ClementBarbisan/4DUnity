using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace FourD
{
    /// <summary>
    /// A collision shape in 4D space.
    /// On a Model4D, or a child of one, it replaces the model's automatic collision shape; several make a
    /// compound. On any other object it is an invisible obstacle that follows the object's transform.
    /// </summary>
    public class Collider4D : MonoBehaviour
    {
        public enum Kind
        {
            /// <summary>A box with a size along all four axes.</summary>
            Box,
            Hypersphere,
            /// <summary>One convex shape wrapped around the model.</summary>
            Hull,
            /// <summary>Several convex shapes that follow the model's hollows and holes.</summary>
            Pieces
        }

        [Tooltip("Box and Hypersphere work anywhere. Hull and Pieces are fitted to a Model4D.")]
        public Kind shape = Kind.Box;
        [Tooltip("Position relative to the object, including along W.")]
        public Vector4 centre;
        [Tooltip("Box: full size along X, Y, Z and W.")]
        public Vector4 size = Vector4.one;
        [Tooltip("Hypersphere only."), Min(0.01f)]
        public float radius = 0.5f;
        [Tooltip("Extra rotation in degrees in each of the six planes.")]
        public Bivector4 turn;
        [Tooltip("Pieces: more follow the model more closely, but cost more."), Range(2, 48)]
        public int pieces = 16;
        [Tooltip("Position along the 4th axis. Ignored on a Model4D, which has its own.")]
        public float w;

        [Header("Behaviour")]
        [Tooltip("Detects bodies without stopping them.")]
        public bool isTrigger;
        [Tooltip("0 to 1, or -1 to use the room's setting."), Range(-1, 1)]
        public float bounciness = -1;
        [Tooltip("0 to 1, or -1 to use the room's setting."), Range(-1, 1)]
        public float friction = -1;

        [Header("Events")]
        [Tooltip("Something starts touching this collider.")]
        public UnityEvent<Body4D> onEnter = new UnityEvent<Body4D>();
        [Tooltip("Something stops touching this collider.")]
        public UnityEvent<Body4D> onExit = new UnityEvent<Body4D>();

        World4D world;
        Model4D model;
        Body4D body;
        bool started, dirty;

        /// <summary>The body this collider belongs to.</summary>
        public Body4D Body => model != null ? model.Body : body;

        void Start() { started = true; Register(); }
        void OnEnable() { if (started) Register(); }

        void Register()
        {
            world = FindFirstObjectByType<World4D>();
            if (world == null) { Debug.LogError("Collider4D needs a World4D in the scene.", this); return; }
            model = GetComponentInParent<Model4D>();
            if (model != null) { model.RefreshColliders(); return; }
            if (shape == Kind.Hull || shape == Kind.Pieces)
                Debug.LogWarning($"'{name}': {shape} needs a Model4D, so a box is used instead.", this);
            world.colliders.Add(this);
            Spawn();
        }

        void OnDisable()
        {
            if (world == null) return;
            if (model != null) { model.RefreshColliders(); return; }
            world.colliders.Remove(this);
            if (body != null) world.Physics.bodies.Remove(body);
            body = null;
        }

        void OnValidate() => dirty = true;

        /// <summary>Applies changes made to the settings from a script.</summary>
        public void Refresh()
        {
            dirty = false;
            if (!started || world == null || !isActiveAndEnabled) return;
            if (model != null) model.RefreshColliders(); else Spawn();
        }

        /// <summary>Creates the obstacle's body. Only for colliders without a model.</summary>
        public void Spawn()
        {
            if (body != null) world.Physics.bodies.Remove(body);
            Pose(out Vector4 position, out Matrix4x4 rotation);
            var solid = CreateShape();
            body = new Body4D(solid, position, 0, Color.white) { rotation = rotation, hidden = true };
            body.parts[0] = CreatePart(solid);
            body.Refresh();
            world.Physics.bodies.Add(body);
        }

        /// <summary>Moves the obstacle along with its object over the coming physics steps.</summary>
        public void Follow(float duration)
        {
            if (dirty) Refresh();
            Pose(out Vector4 position, out Matrix4x4 rotation);
            body.MoveTo(position, rotation, duration);
        }

        void LateUpdate() { if (dirty && model != null) Refresh(); }

        void Pose(out Vector4 position, out Matrix4x4 rotation)
        {
            position = transform.TransformPoint(centre);
            position.w = w + centre.w;
            rotation = Matrix4x4.Rotate(transform.rotation) * Math4D.FromPlanes(turn * Mathf.Deg2Rad);
        }

        Shape4D CreateShape()
        {
            Vector3 s = transform.lossyScale;
            if (shape == Kind.Hypersphere)
                return Shape4D.Hypersphere(Mathf.Max(0.01f, radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z))));
            var half = new Vector4(size.x * s.x, size.y * s.y, size.z * s.z, size.w) * 0.5f;
            for (int i = 0; i < 4; i++) half[i] = Mathf.Max(0.01f, Mathf.Abs(half[i]));
            return Shape4D.Box("Box", half);
        }

        Part4D CreatePart(Shape4D solid) => new Part4D(solid)
            { owner = this, trigger = isTrigger, bounciness = bounciness, friction = friction };

        /// <summary>Adds this collider to a model's body.</summary>
        public void AddParts(List<Part4D> parts, ModelShape4D modelShape, Vector4 origin)
        {
            if (shape == Kind.Pieces)
            {
                foreach (var piece in modelShape.Split(pieces))
                {
                    var part = CreatePart(piece.shape);
                    part.piece = piece;
                    parts.Add(part);
                }
            }
            else if (shape == Kind.Hull) parts.Add(CreatePart(modelShape));
            else
            {
                var part = CreatePart(CreateShape());
                Place(part, origin);
                parts.Add(part);
            }
        }

        /// <summary>Puts a part where its object is now, so that colliders on bones follow an animation.</summary>
        public void Place(Part4D part, Vector4 origin)
        {
            if (shape == Kind.Hull || shape == Kind.Pieces) return;
            Pose(out Vector4 position, out part.turn);
            position.w = origin.w + centre.w;
            part.offset = position - origin;
        }

        // Fits the collider to the object's mesh when it is first added.
        void Reset()
        {
            var parent = GetComponentInParent<Model4D>();
            var filter = GetComponent<MeshFilter>();
            var skinned = GetComponent<SkinnedMeshRenderer>();
            Mesh mesh = filter != null ? filter.sharedMesh : skinned != null ? skinned.sharedMesh : null;
            if (mesh != null)
            {
                centre = mesh.bounds.center;
                size = mesh.bounds.size;
                radius = Mathf.Max(mesh.bounds.extents.x, mesh.bounds.extents.y, mesh.bounds.extents.z);
            }
            size.w = parent == null ? 1
                : parent.conversion == Lift4D.Revolve ? size.x * Mathf.Abs(transform.lossyScale.x) : parent.thickness;
            shape = parent != null && parent.gameObject == gameObject ? Kind.Pieces : Kind.Box;
        }

        void OnDrawGizmosSelected()
        {
            if (shape == Kind.Hull || shape == Kind.Pieces) return;
            Gizmos.color = isTrigger ? new Color(1, 0.85f, 0.2f) : new Color(0.4f, 1, 0.4f);
            var parent = GetComponentInParent<Model4D>();
            float middle = (parent != null ? parent.w : w) + centre.w, half;
            Vector3 s = transform.lossyScale;
            Vector3 top = transform.TransformPoint(centre);
            if (shape == Kind.Box)
            {
                // Only the part of the extra rotation inside X, Y and Z can be drawn here.
                var spin = Math4D.FromPlanes(new Bivector4(turn.xy, turn.xz, 0, turn.yz, 0, 0) * Mathf.Deg2Rad);
                Gizmos.matrix = Matrix4x4.Translate(top) * Matrix4x4.Rotate(transform.rotation) * spin;
                Gizmos.DrawWireCube(Vector3.zero, Vector3.Scale(size, s));
                Gizmos.matrix = Matrix4x4.identity;
                half = Mathf.Abs(size.w) * 0.5f;
            }
            else
            {
                half = radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                Gizmos.DrawWireSphere(top, half);
            }
#if UNITY_EDITOR
            UnityEditor.Handles.Label(top, $"W {middle - half:0.##} to {middle + half:0.##}");
#endif
        }
    }
}
