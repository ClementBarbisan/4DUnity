using UnityEngine;

namespace FourD
{
    /// <summary>Turns the final mix down when many sounds pile up, so that it never distorts.</summary>
    [RequireComponent(typeof(AudioListener))]
    public class AudioLimiter : MonoBehaviour
    {
        const float Ceiling = 0.85f, Recovery = 0.00005f;
        float gain = 1;

        // Runs on the audio thread, on everything the listener hears.
        void OnAudioFilterRead(float[] data, int channels)
        {
            for (int i = 0; i + channels <= data.Length; i += channels)
            {
                float peak = 0;
                for (int c = 0; c < channels; c++) peak = Mathf.Max(peak, Mathf.Abs(data[i + c]));
                gain += (1 - gain) * Recovery;
                if (peak * gain > Ceiling) gain = Ceiling / peak;
                for (int c = 0; c < channels; c++) data[i + c] *= gain;
            }
        }
    }
}
