using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    /// <summary>
    /// Keyframe animation through 4D space for a Model4D: position, rotation in all six planes, and size.
    /// The model pushes others out of its way but cannot be pushed itself.
    /// Right-click the component's title in the Inspector for ready-made motions.
    /// </summary>
    [RequireComponent(typeof(Model4D))]
    public class Motion4D : MonoBehaviour
    {
        public enum Repeat { Loop, PingPong, Once }

        [System.Serializable]
        public class Key
        {
            [Tooltip("Seconds from the start.")] public float time;
            [Tooltip("Distance from the starting place, including along W.")] public Vector4 offset;
            [Tooltip("Degrees turned in each plane.")] public Bivector4 turn;
            [Tooltip("Size; 0 counts as 1.")] public float scale = 1;

            public Key() { }
            public Key(float time, Vector4 offset, Bivector4 turn, float scale = 1)
            {
                this.time = time; this.offset = offset; this.turn = turn; this.scale = scale;
            }
        }

        struct Pose
        {
            public Vector4 offset;
            public Bivector4 turn;
            public float scale;
            public static Pose operator +(Pose a, Pose b) => new Pose
                { offset = a.offset + b.offset, turn = a.turn + b.turn, scale = a.scale + b.scale };
            public static Pose operator *(Pose a, float s) => new Pose
                { offset = a.offset * s, turn = a.turn * s, scale = a.scale * s };
        }

        [Tooltip("Loop: jumps from the last key to the first, so make them match for a seamless cycle.")]
        public Repeat repeat = Repeat.Loop;
        public float speed = 1f;
        [Tooltip("Point the model's Z axis along its path, even when that leads into the 4th dimension.")]
        public bool faceTravel;
        [Tooltip("In order of time.")]
        public List<Key> keys = new List<Key>();

        float time;
        bool placed;
        Matrix4x4 heading = Matrix4x4.identity;

        void Reset() => DriftThroughW();

        [ContextMenu("Motion: Drift through W")]
        void DriftThroughW() => Set(Repeat.Loop, false,
            new Key(0, Vector4.zero, default), new Key(2, new Vector4(0, 0, 0, 1.5f), default),
            new Key(4, Vector4.zero, default), new Key(6, new Vector4(0, 0, 0, -1.5f), default),
            new Key(8, Vector4.zero, default));

        [ContextMenu("Motion: Double rotation")]
        void DoubleRotation() => Set(Repeat.Loop, false,
            new Key(0, Vector4.zero, default), new Key(12, Vector4.zero, new Bivector4(0, 360, 0, 0, 360, 0)));

        [ContextMenu("Motion: Orbit into W")]
        void OrbitIntoW()
        {
            var circle = new Key[9];
            for (int i = 0; i < circle.Length; i++)
            {
                float a = 2 * Mathf.PI * i / (circle.Length - 1);
                circle[i] = new Key(i, new Vector4(2 * Mathf.Cos(a), 0, 0, 2 * Mathf.Sin(a)), default);
            }
            Set(Repeat.Loop, false, circle);
        }

        [ContextMenu("Motion: Breathe")]
        void Breathe() => Set(Repeat.PingPong, false,
            new Key(0, Vector4.zero, default, 0.7f), new Key(2, Vector4.zero, new Bivector4(0, 0, 90, 0, 0, 0), 1.2f));

        public void Set(Repeat mode, bool face, params Key[] newKeys)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.Undo.RecordObject(this, "Set 4D motion");
#endif
            repeat = mode;
            faceTravel = face;
            keys = new List<Key>(newKeys);
        }

        public void Restart()
        {
            time = 0;
            placed = false;
            heading = Matrix4x4.identity;
        }

        /// <summary>Gives the body the velocity that brings it to its next pose after one physics step.</summary>
        public void Drive(Body4D body, Vector4 home, float dt)
        {
            if (keys.Count == 0) return;
            time += dt * speed;
            Pose pose = Evaluate(time);
            Vector4 position = home + pose.offset;

            if (faceTravel)
            {
                Vector4 travel = Evaluate(time + 0.05f).offset - pose.offset;
                if (travel.sqrMagnitude > 1e-8f) heading = Face(heading, travel.normalized);
            }
            Matrix4x4 rotation = heading * Math4D.FromPlanes(pose.turn * Mathf.Deg2Rad);

            if (!placed || (position - body.position).sqrMagnitude > 0.25f) // the start, or a jump
            {
                body.position = position;
                body.rotation = rotation;
                body.velocity = Vector4.zero;
                body.angularVelocity = default;
                placed = true;
            }
            else
            {
                body.velocity = (position - body.position) / dt;
                body.angularVelocity = Math4D.Difference(body.rotation, rotation) * (1 / dt);
            }
            body.scale = Mathf.Max(pose.scale, 0.02f);
        }

        // Turns a frame so its Z axis points along the path, then rolls it to keep Y as upright as
        // possible. Both are the shortest rotations that do the job, so the other axes drift smoothly.
        static Matrix4x4 Face(Matrix4x4 frame, Vector4 direction)
        {
            frame = Turn(frame, 2, direction);
            Vector4 up = new Vector4(0, 1, 0, 0) - direction * direction.y;
            return Math4D.Orthonormalize(up.sqrMagnitude > 0.01f ? Turn(frame, 1, up.normalized) : frame);
        }

        // Rotates a whole frame so that one of its axes lands on the target, within the plane of the two.
        static Matrix4x4 Turn(Matrix4x4 frame, int axis, Vector4 target)
        {
            Vector4 from = frame.GetColumn(axis);
            float cos = Vector4.Dot(from, target);
            if (cos < -0.999f) // straight back: any plane will do, so go by way of the X axis
            {
                frame = Turn(frame, axis, frame.GetColumn(0));
                from = frame.GetColumn(axis);
                cos = Vector4.Dot(from, target);
            }
            Vector4 sum = from + target;
            for (int c = 0; c < 4; c++)
            {
                Vector4 v = frame.GetColumn(c);
                frame.SetColumn(c, v - sum * (Vector4.Dot(sum, v) / (1 + cos)) + target * (2 * Vector4.Dot(from, v)));
            }
            return frame;
        }

        Pose PoseOf(int i) => new Pose
            { offset = keys[i].offset, turn = keys[i].turn, scale = keys[i].scale > 0 ? keys[i].scale : 1 };

        Pose Slope(int from, int to) =>
            (PoseOf(to) + PoseOf(from) * -1) * (1 / Mathf.Max(keys[to].time - keys[from].time, 1e-4f));

        // How fast the pose is changing at a key, so the motion flows through it.
        Pose Tangent(int i)
        {
            int last = keys.Count - 1;
            if (i > 0 && i < last) return Slope(i - 1, i + 1);
            return repeat == Repeat.Loop ? (Slope(0, 1) + Slope(last - 1, last)) * 0.5f : default;
        }

        Pose Evaluate(float t)
        {
            int last = keys.Count - 1;
            float start = keys[0].time, length = keys[last].time - start;
            if (last == 0 || length <= 0) return PoseOf(0);
            t = repeat == Repeat.Loop ? Mathf.Repeat(t, length)
                : repeat == Repeat.PingPong ? Mathf.PingPong(t, length) : Mathf.Clamp(t, 0, length);
            t += start;

            int i = 0;
            while (i < last - 1 && t > keys[i + 1].time) i++;
            float span = Mathf.Max(keys[i + 1].time - keys[i].time, 1e-4f);
            float k = Mathf.Clamp01((t - keys[i].time) / span), k2 = k * k, k3 = k2 * k;
            return PoseOf(i) * (2 * k3 - 3 * k2 + 1) + Tangent(i) * ((k3 - 2 * k2 + k) * span)
                 + PoseOf(i + 1) * (3 * k2 - 2 * k3) + Tangent(i + 1) * ((k3 - k2) * span);
        }
    }
}
