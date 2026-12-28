using System.Collections.Generic;
using UnityEngine;

namespace FourD
{
    /// <summary>
    /// Makes and plays every sound. Clips are synthesised when needed, so no audio files are required.
    /// Sounds are placed in 4D: see <see cref="Place"/>.
    /// </summary>
    public class Audio4D : MonoBehaviour
    {
        const int Rate = 44100, VoiceCount = 20;

        class Voice
        {
            public AudioSource source;
            public AudioLowPassFilter filter;
            public Body4D body;
            public Vector4 position;
            public float gain, pitch;
        }

        /// <summary>Overall volume, from 0 to 1.</summary>
        public float Volume { get; set; } = 1f;

        readonly List<Voice> voices = new List<Voice>();
        readonly Dictionary<Shape4D, AudioClip> strikes = new Dictionary<Shape4D, AudioClip>();
        readonly List<Object> clips = new List<Object>();
        AudioClip enter, leave, toss, knock;
        AudioSource drone, rush;
        View4D view;
        Vector3 listener;
        Vector4 lastEye, lastAna;
        float rushAmount;
        bool started;

        public int ActiveVoices
        {
            get { int n = 0; foreach (var v in voices) if (v.source.isPlaying) n++; return n; }
        }

        public void Init(View4D view)
        {
            this.view = view;
            for (int i = 0; i < VoiceCount; i++)
            {
                var source = CreateSource("Voice", transform, out var filter);
                voices.Add(new Voice { source = source, filter = filter });
            }
            enter = Keep(Sweep("Enter slice", 520, 880, 0.16f));
            leave = Keep(Sweep("Leave slice", 700, 390, 0.16f));
            toss = Keep(Noise("Throw", 0.28f, 0.10f, false));
            knock = Keep(Strike("Knock", 85, new[] { 1f, 1.6f }, 0.12f, 0.5f));

            drone = Background("Room tone", Keep(Hum("Room tone", 55, new[] { 1f, 1.5f, 2f, 3f })));
            rush = Background("W rush", Keep(Noise("W rush", 3f, 0.03f, true)));
        }

        AudioSource Background(string label, AudioClip clip)
        {
            var s = CreateSource(label, transform, out _);
            s.clip = clip;
            s.loop = true;
            s.spatialBlend = 0;
            s.volume = 0;
            s.Play();
            return s;
        }

        public static AudioSource CreateSource(string label, Transform parent, out AudioLowPassFilter filter)
        {
            var go = new GameObject(label);
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.dopplerLevel = 0;
            // Unity only knows three dimensions, so its own fading with distance is switched off.
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = 5000;
            s.maxDistance = 5001;
            filter = go.AddComponent<AudioLowPassFilter>();
            return s;
        }

        AudioClip Keep(AudioClip clip) { clips.Add(clip); return clip; }

        void OnDestroy() { foreach (var c in clips) Destroy(c); }

        // ---------------------------------------------------------------- playing

        /// <summary>
        /// Sets up a source so that it is heard from a point in 4D space. Along the hidden axis it has no
        /// left or right, so it loses its direction, gets muffled, and shifts slightly in pitch: up
        /// towards ana, down towards kata.
        /// </summary>
        /// <returns>The 4D distance to the listener.</returns>
        public float Place(AudioSource source, AudioLowPassFilter filter, Vector4 position, float gain, float pitch, float range)
        {
            Vector3 p = view.Project(position);
            float depth = view.Depth(position);
            float flat = Vector3.Distance(p, listener);
            float distance = Mathf.Sqrt(flat * flat + depth * depth);
            source.transform.position = p;
            source.spatialBlend = distance > 0.01f ? flat / distance : 0;
            source.volume = Volume * gain * Fade(distance, range);
            source.pitch = pitch * DepthPitch(depth);
            filter.cutoffFrequency = 300 + 21000 * Mathf.Exp(-0.9f * Mathf.Abs(depth));
            return distance;
        }

        /// <summary>
        /// In 4D a sound spreads over a 3D wavefront, so its power falls with the cube of distance and
        /// its amplitude with the power 1.5, faster than in our space.
        /// </summary>
        public static float Fade(float distance, float range) =>
            Mathf.Pow(1 + distance * distance / (range * range), -0.75f);

        public static float DepthPitch(float depth) => Mathf.Pow(2, Mathf.Clamp(depth, -6, 6) * 0.04f);

        void Play(AudioClip clip, Vector4 position, Body4D follow, float gain, float pitch)
        {
            if (!started || Volume <= 0) return;
            float distance = Mathf.Sqrt((view.Project(position) - listener).sqrMagnitude + Mathf.Pow(view.Depth(position), 2));
            float loudness = Volume * gain * Fade(distance, 4);
            if (loudness < 0.004f) return;

            // Take a free voice, or else the quietest one if this sound is louder.
            Voice best = null;
            foreach (var v in voices)
            {
                if (!v.source.isPlaying) { best = v; break; }
                if (v.source.volume < loudness && (best == null || v.source.volume < best.source.volume)) best = v;
            }
            if (best == null) return;
            best.body = follow;
            best.position = position;
            best.gain = gain;
            best.pitch = pitch;
            best.source.Stop();
            best.source.clip = clip;
            Place(best.source, best.filter, position, gain, pitch, 4);
            best.source.Play();
        }

        public void PlayImpact(in Physics4D.Impact hit)
        {
            float strength = Mathf.Clamp01(hit.speed / 9f);
            if (!hit.a.hidden) Ring(hit.a, hit.point, strength);
            if (hit.b != null && !hit.b.hidden) Ring(hit.b, hit.point, strength);
            else Play(knock, hit.point, null, strength * 0.5f, Random.Range(0.92f, 1.08f));
        }

        void Ring(Body4D body, Vector4 point, float strength)
        {
            if (Time.time - body.lastSound < 0.07f) return;
            body.lastSound = Time.time;
            Play(StrikeFor(body.shape), point, body, strength * 0.7f, Random.Range(0.97f, 1.03f));
        }

        public void PlayThrow(Body4D body) => Play(toss, body.position, body, 0.35f, Random.Range(0.9f, 1.1f));

        /// <summary>A soft blip as a body starts or stops crossing the visible slice.</summary>
        public void PlayCrossing(Body4D body, bool entering)
        {
            if (Time.time - body.lastCrossing < 0.4f) return;
            body.lastCrossing = Time.time;
            Play(entering ? enter : leave, body.position, body, 0.1f, Mathf.Clamp(0.9f / body.OuterRadius, 0.6f, 1.6f));
        }

        /// <summary>Moves every sound to match the listener. Called once per frame.</summary>
        public void Tick(Vector3 listenerPosition, float w)
        {
            listener = listenerPosition;
            foreach (var v in voices)
            {
                if (!v.source.isPlaying) continue;
                if (v.body != null) v.position = v.body.position;
                Place(v.source, v.filter, v.position, v.gain, v.pitch, 4);
            }

            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            if (!started)
            {
                lastEye = view.eye;
                lastAna = view.ana;
                started = true;
                var ears = FindFirstObjectByType<AudioListener>();
                if (ears != null && ears.GetComponent<AudioLimiter>() == null) ears.gameObject.AddComponent<AudioLimiter>();
            }
            // A rush of air while moving, or turning, along the hidden axis.
            float speed = Mathf.Abs(Vector4.Dot(view.eye - lastEye, view.ana)) / dt + (view.ana - lastAna).magnitude / dt * 2;
            lastEye = view.eye;
            lastAna = view.ana;
            rushAmount = Mathf.Lerp(rushAmount, Mathf.Clamp01(speed / 4), 1 - Mathf.Exp(-8 * dt));
            rush.volume = Volume * 0.22f * rushAmount;
            rush.pitch = 0.6f + 0.6f * rushAmount;
            drone.volume = Volume * 0.05f;
            drone.pitch = DepthPitch(w); // the room itself sounds higher towards +W
        }

        // ---------------------------------------------------------------- making clips

        public AudioClip StrikeFor(Shape4D shape)
        {
            if (strikes.TryGetValue(shape, out var clip)) return clip;
            float size = Mathf.Max(shape.outerRadius, 0.1f);
            clip = Keep(Strike(shape.name, Pitch(shape), Modes(shape), 0.35f * Mathf.Sqrt(size), 0.12f));
            strikes[shape] = clip;
            return clip;
        }

        /// <summary>Releases the clip of a shape that is no longer used.</summary>
        public void Forget(Shape4D shape)
        {
            if (!strikes.TryGetValue(shape, out var clip)) return;
            strikes.Remove(shape);
            clips.Remove(clip);
            Destroy(clip);
        }

        public AudioClip HumFor(Shape4D shape) => Keep(shape == null
            ? Hum("Hum", 110, new[] { 1f, 1.5f, 2f })
            : Hum(shape.name + " hum", Pitch(shape) * 0.5f, Modes(shape)));

        static float Pitch(Shape4D shape) => Mathf.Clamp(260f / Mathf.Max(shape.outerRadius, 0.1f), 90, 1400);

        /// <summary>
        /// The tones a shape rings with, relative to the lowest. Regular solids use the natural
        /// vibrations of their own edges as springs, the hypersphere those of waves on its surface,
        /// and models those of a 4D box of the same proportions.
        /// </summary>
        public static float[] Modes(Shape4D shape)
        {
            var squares = new List<float>();
            if (shape.isSphere)
                for (int l = 1; l <= 5; l++) squares.Add(l * (l + 2));
            else if (shape is ModelShape4D)
            {
                Vector4 size = Vector4.zero;
                foreach (var p in shape.vertices)
                    for (int i = 0; i < 4; i++) size[i] = Mathf.Max(size[i], Mathf.Abs(p[i]), shape.outerRadius * 0.15f);
                for (int i = 1; i < 16; i++)
                {
                    float sum = 0;
                    for (int axis = 0; axis < 4; axis++) if ((i >> axis & 1) != 0) sum += 1 / (size[axis] * size[axis]);
                    squares.Add(sum);
                }
            }
            else squares.AddRange(SpringEigenvalues(shape));

            squares.Sort();
            var modes = new List<float>();
            foreach (float s in squares)
            {
                if (s < 1e-3f) continue;
                float ratio = modes.Count == 0 ? 1 : Mathf.Sqrt(s / squares.Find(q => q >= 1e-3f));
                if (modes.Count == 0 || ratio > modes[modes.Count - 1] * 1.01f) modes.Add(ratio);
                if (modes.Count == 6) break;
            }
            return modes.ToArray();
        }

        // Eigenvalues of the edge network's Laplacian matrix, by Jacobi rotations.
        static List<float> SpringEigenvalues(Shape4D shape)
        {
            int n = shape.vertices.Length;
            var m = new double[n, n];
            foreach (var e in shape.edges) { m[e.x, e.x]++; m[e.y, e.y]++; m[e.x, e.y]--; m[e.y, e.x]--; }
            for (int sweep = 0; sweep < 20; sweep++)
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        if (System.Math.Abs(m[p, q]) < 1e-12) continue;
                        double angle = 0.5 * System.Math.Atan2(2 * m[p, q], m[q, q] - m[p, p]);
                        double c = System.Math.Cos(angle), s = System.Math.Sin(angle);
                        for (int k = 0; k < n; k++)
                        {
                            double a = m[k, p], b = m[k, q];
                            m[k, p] = c * a - s * b; m[k, q] = s * a + c * b;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double a = m[p, k], b = m[q, k];
                            m[p, k] = c * a - s * b; m[q, k] = s * a + c * b;
                        }
                    }
            var result = new List<float>();
            for (int i = 0; i < n; i++) result.Add((float)m[i, i]);
            return result;
        }

        /// <summary>A struck object: decaying tones plus a short click.</summary>
        static AudioClip Strike(string label, float pitch, float[] modes, float decay, float click)
        {
            var data = new float[(int)(Rate * Mathf.Min(decay * 5, 2f))];
            for (int k = 0; k < modes.Length; k++)
            {
                float f = pitch * modes[k], amplitude = 1f / (1 + k * 0.8f), fall = decay / Mathf.Sqrt(modes[k]);
                if (f > Rate * 0.4f) break;
                for (int i = 0; i < data.Length; i++)
                {
                    float t = (float)i / Rate;
                    data[i] += amplitude * Mathf.Exp(-t / fall) * Mathf.Sin(2 * Mathf.PI * f * t);
                }
            }
            var random = new System.Random(1);
            for (int i = 0; i < data.Length && i < Rate / 50; i++)
                data[i] += click * ((float)random.NextDouble() * 2 - 1) * Mathf.Exp(-i / (Rate * 0.003f));
            return Finish(label, data, 0.9f, Rate / 1000, Rate / 50);
        }

        /// <summary>A steady chord. Every tone fits a whole number of times, so it loops without a click.</summary>
        static AudioClip Hum(string label, float pitch, float[] modes)
        {
            const int Seconds = 4;
            var data = new float[Rate * Seconds];
            for (int k = 0; k < modes.Length; k++)
            {
                float cycles = Mathf.Round(pitch * modes[k] * Seconds), wobble = k + 1;
                for (int i = 0; i < data.Length; i++)
                {
                    float t = (float)i / data.Length;
                    data[i] += (0.75f + 0.25f * Mathf.Sin(2 * Mathf.PI * wobble * t)) / (1 + k)
                               * (float)System.Math.Sin(2 * System.Math.PI * cycles * t);
                }
            }
            return Finish(label, data, 0.8f, 0, 0);
        }

        static AudioClip Sweep(string label, float from, float to, float seconds)
        {
            var data = new float[(int)(Rate * seconds)];
            float phase = 0;
            for (int i = 0; i < data.Length; i++)
            {
                float t = (float)i / data.Length;
                phase += 2 * Mathf.PI * Mathf.Lerp(from, to, t) / Rate;
                data[i] = Mathf.Sin(phase) * Mathf.Sin(Mathf.PI * t);
            }
            return Finish(label, data, 0.8f, 0, 0);
        }

        /// <param name="softness">0 to 1: lower is darker.</param>
        static AudioClip Noise(string label, float seconds, float softness, bool loop)
        {
            int length = (int)(Rate * seconds), overlap = loop ? Rate / 4 : 0;
            var raw = new float[length + overlap];
            var random = new System.Random(2);
            float a = 0, b = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                a += ((float)random.NextDouble() * 2 - 1 - a) * softness;
                b += (a - b) * softness;
                raw[i] = b;
            }
            var data = new float[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = raw[i];
                if (loop && i < overlap) // blend the tail into the start
                {
                    float t = (float)i / overlap;
                    data[i] = raw[i] * Mathf.Sqrt(t) + raw[length + i] * Mathf.Sqrt(1 - t);
                }
                else if (!loop) data[i] *= Mathf.Sin(Mathf.PI * i / length);
            }
            return Finish(label, data, 0.8f, 0, 0);
        }

        static AudioClip Finish(string label, float[] data, float peak, int fadeIn, int fadeOut)
        {
            float max = 1e-6f;
            for (int i = 0; i < data.Length; i++)
            {
                if (i < fadeIn) data[i] *= (float)i / fadeIn;
                if (data.Length - 1 - i < fadeOut) data[i] *= (float)(data.Length - 1 - i) / fadeOut;
                max = Mathf.Max(max, Mathf.Abs(data[i]));
            }
            for (int i = 0; i < data.Length; i++) data[i] *= peak / max;
            var clip = AudioClip.Create(label, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
