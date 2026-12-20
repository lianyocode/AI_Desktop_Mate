using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Little effects that show how the avatar is doing: "Z"s drifting up from her head while she's asleep,
    /// and 3D music notes floating up around her while she dances (one on each beat of the music playing
    /// on the PC, which the animation controller already listens to; with no music, at a steady pace).
    /// TransparentOverlay adds this at start.
    /// </summary>
    public class MoodParticles : MonoBehaviour
    {
        [Header("Sleeping")]
        public float zEverySeconds = 1.1f;
        public float zLife = 2.8f;
        public Color zColor = new Color(0.80f, 0.88f, 1f);

        [Header("Dancing")]
        [Tooltip("With no beat detected (no music playing), a note this often.")]
        public float noteEverySeconds = 0.7f;
        public float noteLife = 2.3f;
        public float noteSize = 0.45f;

        static readonly Color[] NoteColors =
        {
            new Color(1f, 0.55f, 0.75f), new Color(0.65f, 0.55f, 1f), new Color(0.45f, 0.78f, 1f),
            new Color(1f, 0.82f, 0.35f), new Color(0.50f, 0.90f, 0.70f)
        };

        class Bit
        {
            public Transform t;
            public TextMeshPro text;      // a "Z"; null for a note
            public float born, life, size, sway, phase;
            public Vector3 start, drift;
        }

        readonly List<Bit> bits = new List<Bit>();
        float nextZ, nextNote, lastPulse, lastBeat = -10f;

        void Update()
        {
            var avatar = DesktopAvatar.Instance;
            var anim = avatar != null ? avatar.AnimController : null;
            bool ready = RuntimeModels.Ready && avatar != null && avatar.HasAvatar && anim != null && !avatar.IsHeld;
            float now = Time.time;

            if (ready && avatar.TryGetChatAnchor(out var headTop, out float left, out float right, out float frontZ))
            {
                // Asleep: a Z every so often, from just beside the top of her head.
                if (anim.IsAsleep && now >= nextZ)
                {
                    nextZ = now + zEverySeconds;
                    SpawnZ(new Vector3(headTop.x + 0.35f, headTop.y - 0.15f, frontZ - 0.3f));
                }

                // Dancing: a note on each beat (the pulse jumps up), or steadily with no music.
                if (anim.isDancing)
                {
                    float pulse = anim.BeatPulse;
                    bool beat = pulse > lastPulse + 0.3f;
                    lastPulse = pulse;
                    if (beat) lastBeat = now;
                    bool steady = now - lastBeat > 1.5f && now >= nextNote;
                    if ((beat && now >= nextNote - 0.45f) || steady)
                    {
                        nextNote = now + noteEverySeconds;
                        float w = Mathf.Max(0.6f, right - left);
                        var at = new Vector3(Random.Range(left - 0.3f, right + 0.3f), headTop.y - Random.Range(0.3f, 1.6f) * (w / 1.6f),
                            frontZ - 0.35f);
                        SpawnNote(at);
                    }
                }
                else lastPulse = 0f;
            }

            Animate(now);
        }

        void SpawnZ(Vector3 at)
        {
            var text = RuntimeModels.Text("Z", transform, at, "Z", 0.32f, zColor, TextAlignmentOptions.Center, 0f, 1, FontStyles.Bold);
            text.outlineWidth = 0.18f;
            text.outlineColor = new Color32(40, 52, 90, 255);
            bits.Add(new Bit
            {
                t = text.transform, text = text, born = Time.time, life = zLife, size = Random.Range(0.8f, 1.1f),
                sway = 0.12f, phase = Random.value * 10f, start = at, drift = new Vector3(0.45f, 1.1f, 0f)
            });
        }

        // An eighth note: a round head, a stem and a little flag, in a soft random colour.
        void SpawnNote(Vector3 at)
        {
            var root = RuntimeModels.Group("Note", transform, at);
            var m = RuntimeModels.Mat(NoteColors[Random.Range(0, NoteColors.Length)], 0.6f, 0.35f);
            RuntimeModels.Ball("Head", root, new Vector3(-0.1f, -0.22f, 0f), new Vector3(0.26f, 0.2f, 0.1f), m);
            RuntimeModels.Box("Stem", root, new Vector3(0.02f, 0.06f, 0f), new Vector3(0.05f, 0.56f, 0.06f), m);
            RuntimeModels.Box("Flag", root, new Vector3(0.12f, 0.26f, 0f), new Vector3(0.2f, 0.07f, 0.06f), m, new Vector3(0f, 0f, -35f));
            foreach (var r in root.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            root.localEulerAngles = new Vector3(0f, 0f, Random.Range(-20f, 20f));
            bits.Add(new Bit
            {
                t = root, born = Time.time, life = noteLife, size = noteSize * Random.Range(0.8f, 1.15f),
                sway = 0.25f, phase = Random.value * 10f, start = at,
                drift = new Vector3(Random.Range(-0.35f, 0.35f), 1.5f, 0f)
            });
        }

        // Rise, sway, grow in, and fade (Zs) or shrink away (notes) at the end.
        void Animate(float now)
        {
            for (int i = bits.Count - 1; i >= 0; i--)
            {
                var b = bits[i];
                float u = (now - b.born) / b.life;
                if (u >= 1f || b.t == null)
                {
                    if (b.t != null) Destroy(b.t.gameObject);
                    bits.RemoveAt(i);
                    continue;
                }
                float age = now - b.born;
                b.t.position = b.start + b.drift * age + Vector3.right * Mathf.Sin(age * 2.6f + b.phase) * b.sway;
                float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.15f));
                if (b.text != null)
                {
                    b.t.localScale = Vector3.one * b.size * Mathf.Lerp(0.7f, 1.4f, u) * grow;
                    var c = b.text.color;
                    c.a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.55f) / 0.45f));
                    b.text.color = c;
                }
                else
                {
                    float shrink = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.75f) / 0.25f));
                    b.t.localScale = Vector3.one * b.size * grow * shrink;
                    b.t.localEulerAngles = new Vector3(0f, 0f, Mathf.Sin(age * 3f + b.phase) * 15f);
                }
            }
        }
    }
}
