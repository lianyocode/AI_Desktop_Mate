using System.Collections.Generic;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Snow or cherry-blossom petals falling over your desktop. Flakes that reach the top edge of an app
    /// window (the same edges the avatar lands on, from WindowLedges) or the taskbar settle there and pile
    /// up a little, ride along when the window moves, fall again when it closes, is minimised or covered,
    /// and melt (or fade) after a while. Drawn in front of everything, see-through, and never in the way of
    /// clicks. Off at start; the Snow button on the avatar's right-click menu turns it on and off.
    /// TransparentOverlay adds this at start.
    /// </summary>
    public class WeatherOverlay : MonoBehaviour
    {
        public enum Kind { Off, Snow, Petals }

        static Kind requested = Kind.Off;   // off until the Snow button on her menu turns it on
        static WeatherOverlay instance;

        /// <summary>True while snow (or petals) is falling.</summary>
        public static bool IsOn => requested != Kind.Off;

        /// <summary>The Snow button on her right-click menu: snow on, or off (what has fallen melts at once).</summary>
        public static void ToggleSnow() => SetKind(requested == Kind.Off ? (int)Kind.Snow : (int)Kind.Off);

        /// <summary>0 off, 1 snow, 2 petals.</summary>
        public static void SetKind(int kind)
        {
            requested = (Kind)Mathf.Clamp(kind, 0, 2);
            if (instance != null && instance.started) instance.Switch(requested); // before Start: Start applies it
        }

        [Header("Amount")]
        public float snowPerSecond = 28f;
        public float petalsPerSecond = 9f;
        public int maxFalling = 400;
        public int maxSettled = 700;

        [Header("Look (world units; the screen is about 16 tall)")]
        public float flakeSize = 0.09f;
        public float petalSize = 0.17f;
        [Tooltip("How high a pile may grow on an edge.")]
        public float maxPile = 0.22f;
        [Tooltip("Seconds a settled flake lasts before it has melted (random in this range).")]
        public Vector2 settledSeconds = new Vector2(25f, 60f);

        const float Depth = -10f;   // in front of the avatar and the peek mask, behind the camera

        struct Flake
        {
            public Vector3 pos;
            public float fall, sway, phase, size, rot, spin;
            public Color32 color;
        }

        struct Settled
        {
            public bool taskbar;            // on the taskbar (else on 'ledge')
            public OsWindowLedge ledge;
            public float offsetX, height, size, rot, born, life;
            public Vector3 lastPos;         // where it was last drawn (to fall from if its window goes)
            public Color32 color;
        }

        struct Surface { public OsWindowLedge ledge; public float top, left, right; }

        readonly List<Flake> falling = new List<Flake>();
        readonly List<Settled> settled = new List<Settled>();
        readonly List<Surface> surfaces = new List<Surface>();
        ParticleSystem ps;
        ParticleSystem.Particle[] buffer;
        Material snowMaterial, petalMaterial;
        Texture2D snowTexture, petalTexture;
        Kind kind = Kind.Off;
        float spawnDebt;

        void Awake() { instance = this; }

        bool started;

        void Start() { started = true; Switch(requested); }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            foreach (var o in new Object[] { snowMaterial, petalMaterial, snowTexture, petalTexture }) if (o != null) Destroy(o);
        }

        void Switch(Kind k)
        {
            kind = k;
            falling.Clear();
            settled.Clear();
            if (ps == null && k != Kind.Off && !SetUpRenderer()) kind = Kind.Off;
            if (ps != null)
            {
                var r = ps.GetComponent<ParticleSystemRenderer>();
                r.sharedMaterial = k == Kind.Petals ? petalMaterial : snowMaterial;
                ps.Clear();
                ps.gameObject.SetActive(kind != Kind.Off);
            }
        }

        // A particle system used only to draw: the flakes are moved here and handed to it every frame.
        bool SetUpRenderer()
        {
            var browser = FileBrowser.Instance;
            var baseMaterial = browser != null ? browser.iconMaterial : null; // Sprites/Default: unlit, see-through, tinted
            if (baseMaterial == null) { Debug.LogWarning("[Weather] No sprite material to draw with."); return false; }
            snowTexture = MakeSnowTexture();
            petalTexture = MakePetalTexture();
            snowMaterial = new Material(baseMaterial) { name = "Snow", mainTexture = snowTexture };
            petalMaterial = new Material(baseMaterial) { name = "Petals", mainTexture = petalTexture };

            var go = new GameObject("Weather Particles");
            go.transform.SetParent(transform, false);
            ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxFalling + maxSettled;
            main.startLifetime = 1000f;
            main.startSpeed = 0f;
            main.gravityModifier = 0f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sharedMaterial = snowMaterial;
            ps.Play();
            buffer = new ParticleSystem.Particle[maxFalling + maxSettled];
            return true;
        }

        void LateUpdate()
        {
            if (kind == Kind.Off || ps == null) return;
            var cam = Camera.main;
            if (cam == null || !cam.orthographic) return;
            float halfH = cam.orthographicSize, halfW = halfH * cam.aspect;
            var c = cam.transform.position;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);

            CollectSurfaces(c.x - halfW, c.x + halfW);
            Spawn(dt, c.x - halfW, c.x + halfW, c.y + halfH);
            MoveFalling(dt, c.y - halfH - 0.5f);
            UpdateSettled();
            Draw();
        }

        // Where flakes can settle: the visible top edges of app windows, and the taskbar.
        void CollectSurfaces(float screenLeft, float screenRight)
        {
            surfaces.Clear();
            surfaces.Add(new Surface { ledge = null, top = DesktopAvatar.TaskbarTop, left = screenLeft, right = screenRight });
            var browser = FileBrowser.Instance;
            if (browser == null) return;
            foreach (var w in browser.Windows)
            {
                if (!(w is OsWindowLedge l) || l == null || !l.isActiveAndEnabled) continue;
                surfaces.Add(Describe(l));
            }
        }

        static Surface Describe(OsWindowLedge l)
        {
            var p = l.transform.position;
            return new Surface { ledge = l, top = p.y + l.Height * 0.5f, left = p.x - l.Width * 0.5f, right = p.x + l.Width * 0.5f };
        }

        void Spawn(float dt, float left, float right, float top)
        {
            spawnDebt += dt * (kind == Kind.Petals ? petalsPerSecond : snowPerSecond);
            while (spawnDebt >= 1f && falling.Count < maxFalling)
            {
                spawnDebt -= 1f;
                bool petal = kind == Kind.Petals;
                float size = (petal ? petalSize : flakeSize) * Random.Range(0.6f, 1.25f);
                falling.Add(new Flake
                {
                    pos = new Vector3(Random.Range(left - 1f, right + 1f), top + Random.Range(0.1f, 0.8f), Depth),
                    fall = petal ? Random.Range(0.7f, 1.3f) : Random.Range(0.55f, 1.15f) * Mathf.Sqrt(size / flakeSize),
                    sway = petal ? Random.Range(0.35f, 0.8f) : Random.Range(0.08f, 0.25f),
                    phase = Random.Range(0f, 100f),
                    size = size,
                    rot = Random.Range(0f, 360f),
                    spin = petal ? Random.Range(-140f, 140f) : Random.Range(-30f, 30f),
                    color = petal ? PetalColor() : SnowColor()
                });
            }
            if (spawnDebt > 1f) spawnDebt = 1f;
        }

        static Color32 SnowColor() { byte v = (byte)Random.Range(235, 256); return new Color32(v, v, 255, (byte)Random.Range(200, 256)); }

        static Color32 PetalColor() =>
            Color.Lerp(new Color(1f, 0.78f, 0.86f), new Color(0.98f, 0.62f, 0.76f), Random.value);

        void MoveFalling(float dt, float bottom)
        {
            float t = Time.time;
            for (int i = falling.Count - 1; i >= 0; i--)
            {
                var f = falling[i];
                float y0 = f.pos.y;
                f.pos.y -= f.fall * dt;
                f.pos.x += Mathf.Sin(t * 1.3f + f.phase) * f.sway * dt + 0.05f * dt; // a slight breeze to the right
                f.rot += f.spin * dt;

                // Crossed the top of a window (or the taskbar) on the way down? Settle on the highest one.
                int hit = -1;
                for (int s = 0; s < surfaces.Count; s++)
                {
                    var sf = surfaces[s];
                    if (f.pos.x < sf.left || f.pos.x > sf.right) continue;
                    if (y0 + 0.02f < sf.top || f.pos.y > sf.top) continue;
                    if (hit < 0 || sf.top > surfaces[hit].top) hit = s;
                }
                if (hit >= 0) { Settle(f, surfaces[hit]); falling.RemoveAt(i); continue; }
                if (f.pos.y < bottom) { falling.RemoveAt(i); continue; }
                falling[i] = f;
            }
        }

        void Settle(Flake f, Surface s)
        {
            if (settled.Count >= maxSettled) settled.RemoveAt(0);   // the oldest go first
            float originX = s.ledge != null ? s.ledge.transform.position.x : 0f;
            // Pile up: rest on whatever has settled here already.
            float h = 0f, reachX = f.size * 0.7f;
            foreach (var o in settled)
                if (o.taskbar == (s.ledge == null) && o.ledge == s.ledge && Mathf.Abs(o.offsetX + originX - f.pos.x) < reachX)
                    h = Mathf.Max(h, o.height + o.size * 0.35f);
            h = Mathf.Min(h, maxPile);
            settled.Add(new Settled
            {
                taskbar = s.ledge == null, ledge = s.ledge, offsetX = f.pos.x - originX, lastPos = f.pos, height = h + f.size * 0.25f, size = f.size,
                rot = kind == Kind.Petals ? f.rot : 0f, born = Time.time,
                life = Random.Range(settledSeconds.x, Mathf.Max(settledSeconds.x, settledSeconds.y)), color = f.color
            });
        }

        // Settled flakes ride along with their window; when it goes (closed, minimised, covered) they fall.
        void UpdateSettled()
        {
            float now = Time.time;
            for (int i = settled.Count - 1; i >= 0; i--)
            {
                var s = settled[i];
                if (now - s.born > s.life) { settled.RemoveAt(i); continue; }
                if (s.taskbar) continue;
                // Its window closed (the stand-in is destroyed), was minimised or covered, or moved out from under it.
                bool gone = s.ledge == null || !s.ledge.isActiveAndEnabled;
                if (!gone)
                {
                    var d = Describe(s.ledge);
                    float x = s.ledge.transform.position.x + s.offsetX;
                    gone = x < d.left || x > d.right;
                    if (!gone) { s.lastPos = SettledPosition(s); settled[i] = s; continue; }
                }
                // Drop it again from where it was.
                falling.Add(new Flake
                {
                    pos = s.lastPos, fall = 0.9f, sway = kind == Kind.Petals ? 0.5f : 0.15f, phase = Random.value * 100f,
                    size = s.size, rot = s.rot, spin = kind == Kind.Petals ? 90f : 0f, color = s.color
                });
                settled.RemoveAt(i);
            }
        }

        Vector3 SettledPosition(Settled s)
        {
            if (s.taskbar) return new Vector3(s.offsetX, DesktopAvatar.TaskbarTop + s.height, Depth);
            if (s.ledge == null) return s.lastPos;
            var d = Describe(s.ledge);
            return new Vector3(s.ledge.transform.position.x + s.offsetX, d.top + s.height, Depth);
        }

        void Draw()
        {
            int n = 0;
            float now = Time.time;
            foreach (var f in falling)
            {
                if (n >= buffer.Length) break;
                buffer[n++] = Particle(f.pos, f.size, f.rot, f.color);
            }
            foreach (var s in settled)
            {
                if (n >= buffer.Length) break;
                if (!s.taskbar && (s.ledge == null || !s.ledge.isActiveAndEnabled)) continue;
                var col = s.color;
                float left = s.life - (now - s.born);
                if (left < 4f) col.a = (byte)(col.a * Mathf.Clamp01(left / 4f));   // melting away
                buffer[n++] = Particle(SettledPosition(s), s.size, s.rot, col);
            }
            ps.SetParticles(buffer, n);
        }

        static ParticleSystem.Particle Particle(Vector3 pos, float size, float rot, Color32 color) => new ParticleSystem.Particle
        {
            position = pos, startSize = size, rotation = rot, startColor = color,
            remainingLifetime = 1000f, startLifetime = 1000f, velocity = Vector3.zero
        };

        // ------------------------------------------------------------------ textures

        // A soft round flake.
        static Texture2D MakeSnowTexture()
        {
            const int S = 32;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "Snowflake", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = (x + 0.5f) / S * 2f - 1f, dy = (y + 0.5f) / S * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - Mathf.SmoothStep(0.45f, 1f, d));
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }

        // A cherry-blossom petal: an oval, a notch at its tip, a little darker toward the base.
        static Texture2D MakePetalTexture()
        {
            const int S = 48;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "Petal", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + 0.5f) / S * 2f - 1f, v = (y + 0.5f) / S * 2f - 1f;   // -1..1
                    float w = 0.62f * Mathf.Sqrt(Mathf.Clamp01(1f - v * v)) * (0.75f + 0.25f * (v + 1f) * 0.5f);
                    float edge = w - Mathf.Abs(u);
                    float notch = v > 0.6f ? (0.18f - Mathf.Abs(u)) * 1.6f - (1f - v) : -1f;   // the notch at the top
                    float a = Mathf.Clamp01(edge * 14f) * (notch > 0f ? 0f : 1f);
                    float shade = Mathf.Lerp(0.86f, 1f, (v + 1f) * 0.5f);
                    px[y * S + x] = new Color32((byte)(255 * shade), (byte)(255 * shade), (byte)(255 * shade), (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }
    }
}
