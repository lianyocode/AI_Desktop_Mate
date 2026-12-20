using System.Collections.Generic;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Lets you drag a desktop icon around with a bit of playful physics: it lifts off the desktop,
    /// trails the mouse and tilts as it moves. Let go while moving and it slides, bouncing off the
    /// screen edges, then springs into the nearest free grid slot. Positions are remembered.
    /// A press without moving is still a normal click.
    /// </summary>
    [RequireComponent(typeof(DesktopObject))]
    public class DraggableIcon : MonoBehaviour, IDesktopDraggable
    {
        [Tooltip("How far the icon lifts toward you while dragged.")]
        public float liftHeight = 0.7f;
        [Tooltip("Mouse movement (world units) before a press turns into a drag.")]
        public float dragThreshold = 0.12f;

        enum State { Resting, Pressed, Dragging, Sliding, Snapping }
        State state;

        DesktopObject obj;
        float restZ;
        Plane plane;
        Vector3 pressPoint, grabOffset, velocity, snapTarget;
        Vector2Int cell;
        float lastDragTime;

        public Vector2Int Cell => cell;

        void Awake()
        {
            obj = GetComponent<DesktopObject>();
            restZ = transform.position.z;
            DesktopIconGrid.Register(this);
        }

        void OnDestroy() { DesktopIconGrid.Unregister(this); }

        void Start() { DesktopIconGrid.EnsureLaidOut(); }

        /// <summary>Puts the icon straight into a grid cell (used when laying out and restoring).</summary>
        public void PlaceInCell(Vector2Int c)
        {
            cell = c;
            var world = DesktopIconGrid.CellWorld(c, restZ);
            transform.position = world;
            obj.RestLocalPosition = transform.parent != null ? transform.parent.InverseTransformPoint(world) : world;
        }

        // ------------------------------------------------------------------ dragging (called by DesktopInteraction)

        public void BeginDrag(Ray ray)
        {
            plane = new Plane(Vector3.back, new Vector3(0f, 0f, restZ));
            if (!plane.Raycast(ray, out float d)) return;
            pressPoint = ray.GetPoint(d);
            var flat = transform.position;
            flat.z = restZ;
            grabOffset = flat - pressPoint;
            // Grabbing an icon that is still sliding or springing catches it straight away.
            state = state == State.Sliding || state == State.Snapping ? State.Dragging : State.Pressed;
            if (state == State.Dragging) StartDragging();
        }

        public void Drag(Ray ray)
        {
            if (state != State.Pressed && state != State.Dragging) return;
            if (!plane.Raycast(ray, out float d)) return;
            var point = ray.GetPoint(d);

            if (state == State.Pressed)
            {
                if ((point - pressPoint).magnitude < dragThreshold) return;
                state = State.Dragging;
                StartDragging();
            }

            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            var target = DesktopIconGrid.ClampToDesktop(point + grabOffset);
            target.z = restZ - liftHeight;
            var before = transform.position;
            transform.position = Vector3.Lerp(before, target, 1f - Mathf.Exp(-22f * dt));
            var v = (transform.position - before) / dt;
            v.z = 0f;
            velocity = Vector3.Lerp(velocity, v, 0.35f); // smoothed, for tilting and throwing
            lastDragTime = Time.unscaledTime;
            Tilt(dt);
        }

        public void EndDrag()
        {
            if (state == State.Pressed) { state = State.Resting; return; } // it was a click
            if (state != State.Dragging) return;
            if (Time.unscaledTime - lastDragTime > 0.1f) velocity = Vector3.zero; // held still before letting go
            state = State.Sliding;
        }

        void StartDragging()
        {
            obj.enabled = false; // take over from the hover/bob animation
            obj.SetHovered(false);
            DesktopIconGrid.Vacate(this);
            SoundFX.Play(Sfx.Pick);
        }

        // ------------------------------------------------------------------ physics after letting go

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (state == State.Sliding) Slide(dt);
            else if (state == State.Snapping) Spring(dt);
        }

        void Slide(float dt)
        {
            var p = transform.position + velocity * dt;
            velocity *= Mathf.Exp(-3.2f * dt); // friction

            // Bounce off the edges of the desktop.
            var b = DesktopIconGrid.Bounds;
            bool bounced = false;
            if (p.x < b.xMin) { p.x = b.xMin; velocity.x = Mathf.Abs(velocity.x) * 0.6f; bounced = true; }
            if (p.x > b.xMax) { p.x = b.xMax; velocity.x = -Mathf.Abs(velocity.x) * 0.6f; bounced = true; }
            if (p.y < b.yMin) { p.y = b.yMin; velocity.y = Mathf.Abs(velocity.y) * 0.6f; bounced = true; }
            if (p.y > b.yMax) { p.y = b.yMax; velocity.y = -Mathf.Abs(velocity.y) * 0.6f; bounced = true; }
            if (bounced && velocity.magnitude > 1f) SoundFX.Play(Sfx.Bounce);

            p.z = Mathf.Lerp(p.z, restZ - liftHeight * 0.6f, 1f - Mathf.Exp(-6f * dt));
            transform.position = p;
            Tilt(dt);

            if (velocity.magnitude < 0.9f)
            {
                cell = DesktopIconGrid.NearestFreeCell(p, this);
                DesktopIconGrid.Occupy(cell, this);
                snapTarget = DesktopIconGrid.CellWorld(cell, restZ);
                state = State.Snapping;
            }
        }

        // A bouncy spring into the grid slot (slightly under-damped so it wobbles in).
        void Spring(float dt)
        {
            const float stiffness = 140f, damping = 13f;
            var p = transform.position;
            var accel = (snapTarget - p) * stiffness - velocity * damping;
            velocity += accel * dt;
            p += velocity * dt;
            transform.position = p;
            Tilt(dt);

            if ((snapTarget - p).sqrMagnitude < 0.00004f && velocity.sqrMagnitude < 0.004f)
            {
                transform.position = snapTarget;
                transform.localRotation = Quaternion.identity;
                velocity = Vector3.zero;
                obj.RestLocalPosition = transform.parent != null ? transform.parent.InverseTransformPoint(snapTarget) : snapTarget;
                obj.enabled = true;
                state = State.Resting;
                SoundFX.Play(Sfx.Drop);
                DesktopIconGrid.Save();
            }
        }

        // Leans into the direction of travel, like something light being carried.
        void Tilt(float dt)
        {
            var target = Quaternion.Euler(Mathf.Clamp(velocity.y * 3.5f, -28f, 28f), Mathf.Clamp(-velocity.x * 3.5f, -28f, 28f), Mathf.Clamp(-velocity.x * 1.5f, -12f, 12f));
            transform.localRotation = Quaternion.Slerp(transform.localRotation, target, 1f - Mathf.Exp(-12f * dt));
        }
    }

    /// <summary>The desktop icon grid: which icon sits in which cell, snapping and saving positions.</summary>
    public static class DesktopIconGrid
    {
        // Grid in 1920x1080 screen pixels (matches the original icon layout).
        const float X0 = 71f, Y0 = 65f, DX = 141f, DY = 161f;
        public const int Columns = 13, Rows = 6;
        const string PrefKey = "WindowsDesktopScene.IconCells";

        static readonly List<DraggableIcon> icons = new List<DraggableIcon>();
        static readonly Dictionary<Vector2Int, DraggableIcon> cells = new Dictionary<Vector2Int, DraggableIcon>();
        static bool laidOut;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            icons.Clear();
            cells.Clear();
            laidOut = false;
        }

        /// <summary>Area icons can slide around in (world units, the desktop above the taskbar).</summary>
        public static Rect Bounds => Rect.MinMaxRect(Px(X0 - 30f), PyWorld(Y0 + DY * (Rows - 1) + 40f), Px(1920f - X0 + 30f), PyWorld(Y0 - 20f));

        static float Px(float x) => (x - 960f) * 0.01f;
        static float PyWorld(float y) => (540f - y) * 0.01f;

        public static Vector3 CellWorld(Vector2Int c, float z) => new Vector3(Px(X0 + DX * c.x), PyWorld(Y0 + DY * c.y), z);

        public static Vector3 ClampToDesktop(Vector3 p)
        {
            var b = Bounds;
            p.x = Mathf.Clamp(p.x, b.xMin, b.xMax);
            p.y = Mathf.Clamp(p.y, b.yMin, b.yMax);
            return p;
        }

        // The top-right cells sit under the clock widget.
        static bool Blocked(Vector2Int c) => c.x >= Columns - 2 && c.y == 0;

        /// <summary>The desktop icons (the avatar stops walking when it reaches one).</summary>
        public static IReadOnlyList<DraggableIcon> Icons => icons;

        public static void Register(DraggableIcon icon) { if (!icons.Contains(icon)) icons.Add(icon); }
        public static void Unregister(DraggableIcon icon) { icons.Remove(icon); Vacate(icon); }

        public static void Vacate(DraggableIcon icon)
        {
            Vector2Int? key = null;
            foreach (var kv in cells) if (kv.Value == icon) { key = kv.Key; break; }
            if (key.HasValue) cells.Remove(key.Value);
        }

        public static void Occupy(Vector2Int c, DraggableIcon icon)
        {
            Vacate(icon);
            cells[c] = icon;
        }

        public static Vector2Int NearestFreeCell(Vector3 world, DraggableIcon who)
        {
            var best = new Vector2Int(0, 0);
            float bestDist = float.MaxValue;
            for (int x = 0; x < Columns; x++)
                for (int y = 0; y < Rows; y++)
                {
                    var c = new Vector2Int(x, y);
                    if (Blocked(c)) continue;
                    if (cells.TryGetValue(c, out var other) && other != null && other != who) continue;
                    var w = CellWorld(c, world.z);
                    float dist = (new Vector2(w.x, w.y) - new Vector2(world.x, world.y)).sqrMagnitude;
                    if (dist < bestDist) { bestDist = dist; best = c; }
                }
            return best;
        }

        /// <summary>Once all icons exist: put saved icons back in their cells, then snap the rest.</summary>
        public static void EnsureLaidOut()
        {
            if (laidOut) return;
            laidOut = true;
            cells.Clear();
            var saved = Load();
            var placed = new HashSet<DraggableIcon>();
            foreach (var icon in icons)
            {
                if (icon == null || !saved.TryGetValue(icon.name, out var c)) continue;
                if (c.x < 0 || c.x >= Columns || c.y < 0 || c.y >= Rows || Blocked(c) || cells.ContainsKey(c)) continue;
                cells[c] = icon;
                icon.PlaceInCell(c);
                placed.Add(icon);
            }
            foreach (var icon in icons)
            {
                if (icon == null || placed.Contains(icon)) continue;
                var c = NearestFreeCell(icon.transform.position, icon);
                cells[c] = icon;
                icon.PlaceInCell(c);
            }
        }

        public static void Save()
        {
            var parts = new List<string>();
            foreach (var kv in cells)
                if (kv.Value != null) parts.Add(kv.Value.name.Replace(";", "").Replace("=", "") + "=" + kv.Key.x + "," + kv.Key.y);
            PlayerPrefs.SetString(PrefKey, string.Join(";", parts));
            PlayerPrefs.Save();
        }

        static Dictionary<string, Vector2Int> Load()
        {
            var result = new Dictionary<string, Vector2Int>();
            string data = PlayerPrefs.GetString(PrefKey, "");
            foreach (var part in data.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var xy = part.Substring(eq + 1).Split(',');
                if (xy.Length == 2 && int.TryParse(xy[0], out int x) && int.TryParse(xy[1], out int y))
                    result[part.Substring(0, eq)] = new Vector2Int(x, y);
            }
            return result;
        }

        /// <summary>Forgets saved positions (icons go back to their original places on the next start).</summary>
        public static void ResetSaved()
        {
            PlayerPrefs.DeleteKey(PrefKey);
            PlayerPrefs.Save();
        }
    }
}
