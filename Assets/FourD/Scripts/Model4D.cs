using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    /// <summary>
    /// Turns the 3D model on this object (and its children) into a 4D solid when the game starts.
    /// Its place in the scene is its place in the 4D room, plus a position along W.
    /// </summary>
    public class Model4D : MonoBehaviour
    {
        [Tooltip("Extrude: the same along W (cube > tesseract).\nInflate: shrinks to a point at both ends of W.\n" +
                 "Revolve: the +X half swept around the X-W plane (ball > hypersphere).")]
        public Lift4D conversion = Lift4D.Extrude;
        [Tooltip("Total size along W. Revolve ignores this and uses the model's width."), Min(0.01f)]
        public float thickness = 1f;
        [Tooltip("Smoothness along W for Inflate and Revolve. Reduced automatically for heavy models."), Range(4, 48)]
        public int layers = 16;
        [Tooltip("Follow the model's own animation (Animator, skinned mesh, blend shapes or moving parts) every " +
                 "frame. Slower, so use simpler models. Movement of the root object is ignored: use Motion4D.")]
        public bool animated;
        [Tooltip("Position along the 4th axis.")]
        public float w;
        [Tooltip("If off, the model floats in place and only follows Spin.")]
        public bool physics = true;
        [Tooltip("Starting rotation speed in each of the six planes, in radians per second.")]
        public Bivector4 spin;

        World4D world;
        Body4D body;
        ModelShape4D shape;

        // What is needed to read an animated model again every frame.
        struct Part
        {
            public Transform transform;
            public SkinnedMeshRenderer skinned;
            public List<Vector3> vertices, normals;
        }
        readonly List<Part> parts = new List<Part>();
        ModelSource pose;
        Mesh baked;
        Animator[] animators;
        float[] animatorSpeeds;
        float hullTimer;
        Motion4D motion;

        public ModelShape4D Shape => shape;
        public Body4D Body => body;

        void Start()
        {
            world = FindFirstObjectByType<World4D>();
            if (world == null) { Debug.LogError("Model4D needs a World4D in the scene.", this); return; }
            motion = GetComponent<Motion4D>();
            Rebuild();
            if (shape == null) return;
            PrepareAnimators();
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            world.models.Add(this);
        }

        void OnDestroy()
        {
            if (baked != null) Destroy(baked);
            if (world == null) return;
            world.models.Remove(this);
            if (body != null) world.Physics.bodies.Remove(body);
        }

        /// <summary>Converts again with the current settings, keeping the body where it is.</summary>
        public void Rebuild()
        {
            var next = Convert();
            if (next == null) { Debug.LogError($"'{name}' has no readable triangles to convert.", this); return; }
            if (shape != null) world.Audio.Forget(shape);
            shape = next;
            world.Audio.StrikeFor(shape); // now, to avoid a hitch on the first bounce
            var old = body;
            Spawn();
            if (old == null) return;
            body.scale = old.scale;
            body.position = old.position;
            body.rotation = old.rotation;
            body.velocity = old.velocity;
            body.angularVelocity = old.angularVelocity;
        }

        /// <summary>Puts the model at its starting place.</summary>
        public void Spawn()
        {
            if (body != null) world.Physics.bodies.Remove(body);
            home = transform.TransformPoint(centreOffset);
            home.w = w;
            home += shape.massCentre;
            fromRoot = home - (Vector4)transform.position;
            body = new Body4D(shape, home, physics && motion == null ? shape.hypervolume : 0, Color.white)
                { angularVelocity = spin };
            body.color = shape.surfaces[0].color;
            AttachColliders(body);
            world.Physics.bodies.Add(body);
        }

        Vector3 centreOffset;
        Vector4 home, fromRoot;
        readonly List<Collider4D> colliders = new List<Collider4D>();

        /// <summary>Rebuilds the collision parts after a Collider4D was added, removed or changed.</summary>
        public void RefreshColliders() { if (body != null) AttachColliders(body); }

        /// <summary>
        /// Gives a body this model's Collider4D shapes. The automatic shape is kept unless one of them is solid.
        /// </summary>
        public void AttachColliders(Body4D target)
        {
            target.model = this;
            var list = new List<Part4D>();
            GetComponentsInChildren(colliders);
            colliders.RemoveAll(c => !c.isActiveAndEnabled || c.GetComponentInParent<Model4D>() != this);
            if (!colliders.Exists(c => !c.isTrigger)) list.Add(new Part4D(shape));
            foreach (var c in colliders) c.AddParts(list, shape, Origin);
            target.parts = list.ToArray();
            target.Refresh();
        }

        // Where the body's centre lies in the scene, going by the object rather than the moving body.
        Vector4 Origin => (Vector4)transform.position + fromRoot;

        /// <summary>Starts again from the beginning, as when the room is reset.</summary>
        public void Restart()
        {
            if (motion != null) motion.Restart();
            Spawn();
        }

        /// <summary>Advances the 4D motion, if there is one. Called before every physics step.</summary>
        public void Drive(float dt)
        {
            if (motion != null && motion.isActiveAndEnabled) motion.Drive(body, home, dt);
        }

        void PrepareAnimators()
        {
            animators = GetComponentsInChildren<Animator>();
            animatorSpeeds = new float[animators.Length];
            for (int i = 0; i < animators.Length; i++)
            {
                // The original renderers are hidden, which would otherwise stop the animation.
                animators[i].cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animatorSpeeds[i] = animators[i].speed;
            }
            foreach (var a in GetComponentsInChildren<Animation>()) a.cullingType = AnimationCullingType.AlwaysAnimate;
        }

        /// <summary>Copies the current pose of an animated model into 4D. Called before drawing.</summary>
        public void Animate()
        {
            for (int i = 0; i < animators.Length; i++)
                if (animators[i] != null) animators[i].speed = world.Paused ? 0 : animatorSpeeds[i] * world.timeScale;
            if (!animated || world.Paused) return;

            pose ??= new ModelSource();
            pose.positions.Clear();
            pose.normals.Clear();
            Matrix4x4 toRoot = Matrix4x4.Translate(-transform.position);
            foreach (var part in parts)
            {
                if (part.transform == null) return;
                if (part.skinned != null) Bake(part.skinned, part.vertices, part.normals);
                pose.AddVertices(part.vertices, part.normals, toRoot * part.transform.localToWorldMatrix);
            }
            shape.Deform(pose);
            foreach (var part in body.parts)
                if (part.owner != null && part.owner.transform != transform) part.owner.Place(part, Origin);

            hullTimer -= Time.deltaTime;
            if (hullTimer > 0) return;
            hullTimer = 0.2f;
            shape.RefreshHull();
        }

        Mesh Bake(SkinnedMeshRenderer skinned, List<Vector3> vertices, List<Vector3> normals)
        {
            if (baked == null) baked = new Mesh { name = "Pose", hideFlags = HideFlags.DontSave };
            skinned.BakeMesh(baked, true);
            if (!baked.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal)) baked.RecalculateNormals();
            baked.GetVertices(vertices);
            baked.GetNormals(normals);
            return baked;
        }

        ModelShape4D Convert()
        {
            var source = new ModelSource();
            parts.Clear();
            // Rotation and scale are baked into the shape; position stays with the body.
            Matrix4x4 toRoot = Matrix4x4.Translate(-transform.position);
            foreach (var filter in GetComponentsInChildren<MeshFilter>())
            {
                var r = filter.GetComponent<MeshRenderer>();
                Add(source, filter.sharedMesh, toRoot, filter.transform, r, null);
            }
            foreach (var skinned in GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skinned.sharedMesh == null) continue;
                Add(source, skinned.sharedMesh, toRoot, skinned.transform, skinned, skinned);
            }
            bool any = false;
            var bounds = new Bounds();
            foreach (var list in source.triangles)
                foreach (int i in list)
                    if (any) bounds.Encapsulate(source.positions[i]);
                    else { bounds = new Bounds(source.positions[i], Vector3.zero); any = true; }
            if (!any) return null;
            centreOffset = transform.InverseTransformPoint(transform.position + bounds.center);
            return ModelShape4D.Create($"{name} ({conversion})", source, conversion, thickness, layers, animated);
        }

        void Add(ModelSource source, Mesh mesh, Matrix4x4 toRoot, Transform t, Renderer r, SkinnedMeshRenderer skinned)
        {
            if (mesh == null) return;
            if (!mesh.isReadable)
            {
                Debug.LogError($"Mesh '{mesh.name}' cannot be read. Tick Read/Write in its import settings.", this);
                return;
            }
            var part = new Part { transform = t, skinned = skinned, vertices = new List<Vector3>(), normals = new List<Vector3>() };
            if (skinned != null) mesh = Bake(skinned, part.vertices, part.normals);
            else if (animated)
            {
                mesh.GetVertices(part.vertices);
                mesh.GetNormals(part.normals);
            }
            parts.Add(part);
            source.Add(mesh, toRoot * t.localToWorldMatrix, r != null ? r.sharedMaterials : new Material[0]);
        }
    }
}
