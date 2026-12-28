using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FourD
{
    public enum GhostMode { Projection, Perspective, Off }

    /// <summary>Owns the 4D room and its bodies, steps the physics and draws what the observer sees.</summary>
    public class World4D : MonoBehaviour
    {
        [Tooltip("Half size of the room along X, Z and the hidden W axis; Y is its full height.")]
        public Vector4 roomSize = new Vector4(9, 7, 9, 5);
        [Range(0, 40)] public int startingBodies = 16;
        [Range(5, 80)] public int maxBodies = 40;
        public float gravity = 9.81f;
        [Range(0, 1)] public float bounciness = 0.35f;
        [Range(0, 1)] public float friction = 0.45f;
        [Range(0, 3)] public float timeScale = 1f;
        public GhostMode ghosts = GhostMode.Projection;
        [Range(0, 1)] public float volume = 0.8f;

        public readonly View4D view = new View4D();
        public Physics4D Physics { get; private set; }
        public bool GravityOn { get; set; } = true;
        public bool Paused { get; set; }
        public bool SoundOn { get; set; } = true;
        public Audio4D Audio { get; private set; }

        const float StepTime = 1f / 200f, GrowTime = 0.35f;
        static readonly float[] Sizes = { 1.0f, 0.95f, 0.85f, 0.8f, 0.55f };

        Shape4D[] shapes;
        Body4D room;
        MeshBuffer solidBuffer, roomBuffer, ghostBuffer;
        readonly Dictionary<Texture, MeshBuffer> texturedBuffers = new Dictionary<Texture, MeshBuffer>();
        System.Func<Texture, MeshBuffer> solidLayer;

        /// <summary>Converted 3D models, which can also be thrown.</summary>
        [System.NonSerialized] public readonly List<Model4D> models = new List<Model4D>();
        [System.NonSerialized] public readonly List<SoundSource4D> sounds = new List<SoundSource4D>();
        float accumulator;

        public int ShapeCount => shapes.Length + models.Count;
        Shape4D GetShape(int kind) => kind < shapes.Length ? shapes[kind] : models[kind - shapes.Length].Shape;
        public string ShapeName(int kind) => GetShape(kind).name;

        void Awake()
        {
            shapes = new Shape4D[Sizes.Length];
            for (int i = 0; i < shapes.Length; i++) shapes[i] = Shape4D.Create((ShapeKind)i, Sizes[i]);

            var half = new Vector4(roomSize.x, roomSize.y * 0.5f, roomSize.z, roomSize.w);
            room = new Body4D(Shape4D.Box("Room", half), new Vector4(0, half.y, 0, 0), 0, Color.white);
            Physics = new Physics4D { roomMin = room.position - half, roomMax = room.position + half };

            solidBuffer = CreateLayer("Slices", "FourD/Slice4D", true);
            roomBuffer = CreateLayer("Room", "FourD/Room4D", false);
            ghostBuffer = CreateLayer("Ghosts", "FourD/Ghost4D", false);
            solidLayer = SolidLayer;

            Audio = new GameObject("Audio").AddComponent<Audio4D>();
            Audio.transform.SetParent(transform, false);
            Audio.Init(view);
            foreach (var shape in shapes) Audio.StrikeFor(shape); // now, to avoid a hitch on the first bounce
            ResetWorld();
        }

        // Models are batched by texture; everything untextured shares one mesh.
        MeshBuffer SolidLayer(Texture texture)
        {
            if (texture == null) return solidBuffer;
            if (!texturedBuffers.TryGetValue(texture, out var buffer))
            {
                buffer = CreateLayer($"Slices ({texture.name})", "FourD/Slice4D", true, texture);
                texturedBuffers[texture] = buffer;
            }
            return buffer;
        }

        MeshBuffer CreateLayer(string layerName, string shader, bool castShadows, Texture texture = null)
        {
            var buffer = new MeshBuffer(layerName);
            var go = new GameObject(layerName);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = buffer.mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = new Material(Resources.Load<Shader>(shader)) { hideFlags = HideFlags.DontSave };
            if (texture != null) r.sharedMaterial.SetTexture("_BaseMap", texture);
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return buffer;
        }

        void OnDestroy()
        {
            foreach (var r in GetComponentsInChildren<MeshRenderer>()) Destroy(r.sharedMaterial);
            Destroy(solidBuffer?.mesh); Destroy(roomBuffer?.mesh); Destroy(ghostBuffer?.mesh);
            foreach (var b in texturedBuffers.Values) Destroy(b.mesh);
        }

        public void ResetWorld()
        {
            Physics.bodies.Clear();
            // Centrepiece: a floating tesseract turning in two independent planes at once,
            // which is only possible in four or more dimensions.
            Physics.bodies.Add(new Body4D(Shape4D.Create(ShapeKind.Tesseract, 2f), new Vector4(0, 3f, 2, 0), 0,
                new Color(0.25f, 0.75f, 0.7f)) { angularVelocity = new Bivector4(0, 0.25f, 0.45f, 0, 0.3f, 0) });

            for (int i = 0; i < startingBodies; i++)
            {
                var p = new Vector4(Random.Range(-0.75f, 0.75f) * roomSize.x, Random.Range(1f, roomSize.y - 1f),
                    Random.Range(-0.5f, 0.75f) * roomSize.z, Random.Range(-0.7f, 0.7f) * roomSize.w);
                Spawn(i % shapes.Length, p, Vector4.zero);
            }
            foreach (var model in models) model.Restart();
        }

        public Body4D Spawn(int kind, Vector4 position, Vector4 velocity)
        {
            var shape = GetShape(kind);
            while (Physics.bodies.Count >= maxBodies)
            {
                int oldest = Physics.bodies.FindIndex(b => b.disposable);
                if (oldest < 0) break;
                Physics.bodies.RemoveAt(oldest);
            }
            var body = new Body4D(shape, position, shape.hypervolume,
                Color.HSVToRGB(Random.value, Random.Range(0.55f, 0.75f), 0.95f))
            {
                disposable = true,
                growth = 0,
                scale = 0.15f,
                velocity = velocity,
                rotation = Math4D.RandomRotation(),
                angularVelocity = Bivector4.Random(2f)
            };
            if (shape is ModelShape4D model) body.color = model.surfaces[0].color;
            Physics.bodies.Add(body);
            return body;
        }

        public Vector4 ClampToRoom(Vector4 p, float margin)
        {
            for (int i = 0; i < 4; i++)
                p[i] = Mathf.Clamp(p[i], Physics.roomMin[i] + margin, Physics.roomMax[i] - margin);
            return p;
        }

        void Update()
        {
            Physics.gravity = new Vector4(0, GravityOn ? -gravity : 0, 0, 0);
            Physics.restitution = bounciness;
            Physics.friction = friction;
            if (!Paused) Simulate(Mathf.Min(Time.deltaTime, 0.04f) * timeScale);

            Physics.impacts.Sort((a, b) => b.speed.CompareTo(a.speed)); // hardest first
            int played = 0;
            foreach (var hit in Physics.impacts)
            {
                if (played++ < 6) Audio.PlayImpact(hit);
                float flash = Mathf.Clamp01(hit.speed / 8f);
                hit.a.flash = Mathf.Max(hit.a.flash, flash);
                if (hit.b != null) hit.b.flash = Mathf.Max(hit.b.flash, flash);
            }
            Physics.impacts.Clear();
            float fade = Mathf.Exp(-7 * Time.deltaTime);
            foreach (var body in Physics.bodies) body.flash *= fade;
        }

        public void Simulate(float seconds)
        {
            accumulator += seconds;
            for (; accumulator >= StepTime; accumulator -= StepTime)
            {
                foreach (var model in models) model.Drive(StepTime);
                foreach (var body in Physics.bodies) Grow(body);
                Physics.Step(StepTime);
            }
        }

        // New bodies swell up to full size instead of appearing at once.
        static void Grow(Body4D body)
        {
            if (body.growth < 0) return;
            body.growth += StepTime;
            body.scale = Mathf.SmoothStep(0.15f, 1, body.growth / GrowTime);
            if (body.growth >= GrowTime) body.growth = -1;
        }

        /// <summary>Rebuilds the visible geometry. Called by the player once the camera has moved.</summary>
        public void Render(Vector3 cameraPosition)
        {
            foreach (var model in models) model.Animate();
            solidBuffer.Clear(); roomBuffer.Clear(); ghostBuffer.Clear();
            foreach (var b in texturedBuffers.Values) b.Clear();
            SliceMesher.AddSlice(roomBuffer, view, room);
            foreach (var body in Physics.bodies)
            {
                if (body.shape is ModelShape4D) ModelSlicer.AddSlice(solidLayer, view, body);
                else SliceMesher.AddSlice(solidBuffer, view, body);
                if (ghosts != GhostMode.Off)
                    SliceMesher.AddGhost(ghostBuffer, view, body, cameraPosition, ghosts == GhostMode.Perspective);
            }
            solidBuffer.Upload(); roomBuffer.Upload(); ghostBuffer.Upload();
            foreach (var b in texturedBuffers.Values) b.Upload();
            UpdateSound(cameraPosition);
        }

        void UpdateSound(Vector3 listener)
        {
            Audio.Volume = SoundOn ? volume : 0;
            Audio.Tick(listener, view.eye.w);
            foreach (var sound in sounds) sound.Tick(Audio);
            foreach (var body in Physics.bodies)
            {
                bool inSlice = Mathf.Abs(view.Depth(body.position)) < body.OuterRadius;
                if (inSlice != body.inSlice) Audio.PlayCrossing(body, inSlice);
                body.inSlice = inSlice;
            }
        }
    }
}
