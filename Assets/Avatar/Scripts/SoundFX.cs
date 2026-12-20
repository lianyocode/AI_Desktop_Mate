using UnityEngine;

namespace WindowsDesktopScene
{
    public enum Sfx { Click, Hover, Open, Close, Minimize, Restore, Notify, Error, Pick, Drop, Bounce }

    /// <summary>
    /// Small UI sounds synthesised at startup (no audio files needed): clicks, hover ticks,
    /// window open/close, minimize/restore whooshes and a chime for finished AI replies.
    /// </summary>
    public static class SoundFX
    {
        const int Rate = 44100;

        public static bool Enabled = true;
        /// <summary>The click sound alone can be turned off in the Esc menu (other sounds keep playing).</summary>
        public static bool ClickEnabled = true;
        public static float Volume = 0.7f;

        static AudioSource source;
        static AudioClip[] clips;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            source = null;
            clips = null;
            Enabled = true;
            ClickEnabled = true;
        }

        public static void Play(Sfx sound, float volume = 1f)
        {
            if (!Enabled || !Application.isPlaying) return;
            if (sound == Sfx.Click && !ClickEnabled) return;
            if (source == null) Create();
            source.PlayOneShot(clips[(int)sound], volume * Volume);
        }

        static void Create()
        {
            var go = new GameObject("Sound FX");
            source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;

            clips = new AudioClip[System.Enum.GetValues(typeof(Sfx)).Length];
            // Soft, low "tap" (no noise, gentle attack) instead of a sharp tick.
            clips[(int)Sfx.Click] = Tone("Click", 0.07f, 540f, 400f, 45f, 0.006f, 0.38f, 0f);
            clips[(int)Sfx.Hover] = Tone("Hover", 0.04f, 1100f, 1000f, 90f, 0.004f, 0.07f, 0f);
            clips[(int)Sfx.Open] = Tone("Open", 0.20f, 520f, 1150f, 14f, 0.012f, 0.35f, 0f);
            clips[(int)Sfx.Close] = Tone("Close", 0.17f, 950f, 430f, 16f, 0.008f, 0.32f, 0f);
            clips[(int)Sfx.Minimize] = Tone("Minimize", 0.26f, 760f, 240f, 9f, 0.01f, 0.28f, 0.25f);
            clips[(int)Sfx.Restore] = Tone("Restore", 0.24f, 260f, 820f, 9f, 0.01f, 0.28f, 0.25f);
            clips[(int)Sfx.Notify] = Chime("Notify");
            clips[(int)Sfx.Error] = Tone("Error", 0.22f, 240f, 200f, 10f, 0.005f, 0.35f, 0.05f);
            clips[(int)Sfx.Pick] = Tone("Pick", 0.09f, 380f, 620f, 30f, 0.005f, 0.26f, 0f);    // icon picked up
            clips[(int)Sfx.Drop] = Tone("Drop", 0.12f, 300f, 160f, 35f, 0.003f, 0.40f, 0.02f); // icon lands in its slot
            clips[(int)Sfx.Bounce] = Tone("Bounce", 0.05f, 700f, 600f, 70f, 0.002f, 0.16f, 0f); // icon hits a screen edge
        }

        // A sine sweep from f0 to f1 with an attack, exponential decay and a little noise.
        static AudioClip Tone(string name, float duration, float f0, float f1, float decay, float attack, float amp, float noise)
        {
            int n = Mathf.CeilToInt(Rate * duration);
            var data = new float[n];
            var rng = new System.Random(name.GetHashCode());
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float k = t / duration;
                float f = Mathf.Lerp(f0, f1, k);
                phase += 2.0 * Mathf.PI * f / Rate;
                float env = Mathf.Min(1f, t / Mathf.Max(attack, 1e-4f)) * Mathf.Exp(-t * decay) * (1f - k * k);
                float s = (float)System.Math.Sin(phase) + noise * (float)(rng.NextDouble() * 2.0 - 1.0);
                data[i] = Mathf.Clamp(s * env * amp, -1f, 1f);
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // Two soft bell tones.
        static AudioClip Chime(string name)
        {
            const float duration = 0.6f;
            int n = Mathf.CeilToInt(Rate * duration);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float a = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 7f);
                float t2 = Mathf.Max(0f, t - 0.11f);
                float b = t >= 0.11f ? Mathf.Sin(2f * Mathf.PI * 1320f * t2) * Mathf.Exp(-t2 * 6f) : 0f;
                float attack = Mathf.Min(1f, t / 0.004f);
                data[i] = Mathf.Clamp((a * 0.6f + b * 0.5f) * attack * 0.32f, -1f, 1f);
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
