using UnityEngine;

namespace FourD
{
    /// <summary>
    /// A sound with a place in 4D space. On an object with a Model4D it follows the model; otherwise it
    /// stays at the object's position and the W given here.
    /// </summary>
    public class SoundSource4D : MonoBehaviour
    {
        [Tooltip("Leave empty for a hum made from the model's own proportions.")]
        public AudioClip clip;
        [Range(0, 1)] public float volume = 0.4f;
        [Range(0.1f, 3f)] public float pitch = 1f;
        [Tooltip("Distance at which the sound begins to fade clearly."), Min(0.1f)] public float range = 3f;
        public bool loop = true;
        public bool playOnStart = true;
        [Tooltip("Position along the 4th axis. Ignored when a Model4D is on the same object.")]
        public float w;

        World4D world;
        Model4D model;
        AudioSource source;
        AudioLowPassFilter filter;
        float lastDistance = -1, doppler = 1;
        bool starting;

        public AudioSource Source => source;

        void Start()
        {
            world = FindFirstObjectByType<World4D>();
            if (world == null) { Debug.LogError("SoundSource4D needs a World4D in the scene.", this); return; }
            model = GetComponent<Model4D>();
            source = Audio4D.CreateSource("4D sound", world.transform, out filter);
            source.name = name + " sound";
            source.loop = loop;
            source.volume = 0;
            world.sounds.Add(this);
            if (playOnStart) Play();
        }

        void OnDestroy()
        {
            if (world != null) world.sounds.Remove(this);
            if (source != null) Destroy(source.gameObject);
        }

        public void Play()
        {
            // Waits for the next Tick, when the sound has its place and the model has its shape.
            starting = true;
        }

        public void Stop()
        {
            starting = false;
            if (source != null) source.Stop();
        }

        /// <summary>Called by the world once per frame, after everything has moved.</summary>
        public void Tick(Audio4D audio)
        {
            Vector4 position = transform.position;
            position.w = w;
            if (model != null && model.Body != null) position = model.Body.position;
            float distance = audio.Place(source, filter, position, volume, pitch * doppler, range);

            if (starting)
            {
                starting = false;
                if (source.clip == null) source.clip = clip != null ? clip : audio.HumFor(model != null ? model.Shape : null);
                source.Play();
            }

            // Doppler shift from the change in 4D distance, exaggerated so that it can be heard.
            float dt = Time.unscaledDeltaTime;
            if (lastDistance >= 0 && dt > 0)
            {
                float speed = Mathf.Clamp((distance - lastDistance) / dt, -12, 12);
                doppler = Mathf.Lerp(doppler, 60f / (60f + speed), 1 - Mathf.Exp(-6 * dt));
            }
            lastDistance = distance;
        }
    }
}
