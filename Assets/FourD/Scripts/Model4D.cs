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
        [Tooltip("Position along the 4th axis.")]
        public float w;
        [Tooltip("If off, the model floats in place and only follows Spin.")]
        public bool physics = true;
        [Tooltip("Starting rotation speed in each of the six planes, in radians per second.")]
        public Bivector4 spin;

        World4D world;
        Body4D body;
        ModelShape4D shape;

        public ModelShape4D Shape => shape;

        void Start()
        {
            world = FindFirstObjectByType<World4D>();
            if (world == null) { Debug.LogError("Model4D needs a World4D in the scene.", this); return; }
            Rebuild();
            if (shape == null) return;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            world.models.Add(this);
        }

        void OnDestroy()
        {
            if (world == null) return;
            world.models.Remove(this);
            if (body != null) world.Physics.bodies.Remove(body);
        }

        /// <summary>Converts again with the current settings, keeping the body where it is.</summary>
        public void Rebuild()
        {
            var next = Convert();
            if (next == null) { Debug.LogError($"'{name}' has no readable triangles to convert.", this); return; }
            shape = next;
            var old = body;
            Spawn();
            if (old == null) return;
            body.position = old.position;
            body.rotation = old.rotation;
            body.velocity = old.velocity;
            body.angularVelocity = old.angularVelocity;
        }

        /// <summary>Puts the model at its starting place.</summary>
        public void Spawn()
        {
            if (body != null) world.Physics.bodies.Remove(body);
            Vector4 position = transform.TransformPoint(centreOffset);
            position.w = w;
            body = new Body4D(shape, position + shape.massCentre, physics ? shape.hypervolume : 0, Color.white)
                { angularVelocity = spin };
            body.color = shape.surfaces[0].color;
            world.Physics.bodies.Add(body);
        }

        Vector3 centreOffset;

        ModelShape4D Convert()
        {
            var source = new ModelSource();
            // Rotation and scale are baked into the shape; position stays with the body.
            Matrix4x4 toRoot = Matrix4x4.Translate(-transform.position);
            foreach (var filter in GetComponentsInChildren<MeshFilter>())
            {
                var r = filter.GetComponent<MeshRenderer>();
                Add(source, filter.sharedMesh, toRoot * filter.transform.localToWorldMatrix, r);
            }
            foreach (var skinned in GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skinned.sharedMesh == null) continue;
                var pose = new Mesh();
                skinned.BakeMesh(pose, true);
                Add(source, pose, toRoot * skinned.transform.localToWorldMatrix, skinned);
                Destroy(pose);
            }
            bool any = false;
            var bounds = new Bounds();
            foreach (var list in source.triangles)
                foreach (int i in list)
                    if (any) bounds.Encapsulate(source.positions[i]);
                    else { bounds = new Bounds(source.positions[i], Vector3.zero); any = true; }
            if (!any) return null;
            centreOffset = transform.InverseTransformPoint(transform.position + bounds.center);
            return ModelShape4D.Create($"{name} ({conversion})", source, conversion, thickness, layers);
        }

        void Add(ModelSource source, Mesh mesh, Matrix4x4 matrix, Renderer r)
        {
            if (mesh == null) return;
            if (!mesh.isReadable)
            {
                Debug.LogError($"Mesh '{mesh.name}' cannot be read. Tick Read/Write in its import settings.", this);
                return;
            }
            source.Add(mesh, matrix, r != null ? r.sharedMaterials : new Material[0]);
        }
    }
}
