using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>A 3D mouse pointer that floats in front of the desktop and follows the real mouse.</summary>
    public class Cursor3D : MonoBehaviour
    {
        public float planeZ = -3.2f;
        public float followSharpness = 25f;
        public bool hideSystemCursor = true;
        Camera cam;
        Renderer pointerRenderer;

        void Start()
        {
            cam = Camera.main;
            pointerRenderer = GetComponent<Renderer>();
        }
        void OnEnable() { if (hideSystemCursor) Cursor.visible = false; }
        void OnDisable() { Cursor.visible = true; }

        void LateUpdate()
        {
            bool menuOpen = PauseMenu.IsOpen;
            if (pointerRenderer != null) pointerRenderer.enabled = !menuOpen;
            if (hideSystemCursor) Cursor.visible = menuOpen;
            if (menuOpen || cam == null || !DesktopInput.HasMouse) return;
            var ray = cam.ScreenPointToRay(DesktopInput.MousePosition);
            if (!PointerTarget(ray, out var target)) return;
            transform.position = Vector3.Lerp(transform.position, target, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        }

        // Where the pointer floats: on a layer in front of the desktop. With the room's walls on, that layer
        // is cut off at the walls, floor and ceiling (a little in front of each), so over a wall the pointer
        // rides just in front of that wall instead of disappearing behind it.
        bool PointerTarget(Ray ray, out Vector3 target)
        {
            target = default;
            bool hitLayer = new Plane(Vector3.back, new Vector3(0f, 0f, planeZ)).Raycast(ray, out float dLayer);
            if (!DesktopWalls.TryGetRoom(out float left, out float right, out float face, out float front, out _))
            {
                if (hitLayer) target = ray.GetPoint(dLayer);
                return hitLayer;
            }

            const float gap = 0.3f;                               // how far in front of a wall the pointer stays
            float l = left + gap, r = right - gap;
            DesktopWalls.TryGetRoomHeights(out float floorY, out float ceilingY);
            float b = floorY + gap, t = ceilingY - gap;
            var o = ray.origin;
            float best = float.PositiveInfinity;

            if (hitLayer)
            {
                var q = ray.GetPoint(dLayer);
                if (q.x >= l && q.x <= r && q.y >= b && q.y <= t) { best = dLayer; target = q; }
            }
            // The walls, floor and ceiling (only those the camera is inside of), up to just short of the desktop.
            float back = face - gap;
            TryWall(ray, new Plane(Vector3.right, new Vector3(l, 0f, 0f)), o.x > l, l, r, b, t, front, back, ref best, ref target);
            TryWall(ray, new Plane(Vector3.left, new Vector3(r, 0f, 0f)), o.x < r, l, r, b, t, front, back, ref best, ref target);
            TryWall(ray, new Plane(Vector3.up, new Vector3(0f, b, 0f)), o.y > b, l, r, b, t, front, back, ref best, ref target);
            TryWall(ray, new Plane(Vector3.down, new Vector3(0f, t, 0f)), o.y < t, l, r, b, t, front, back, ref best, ref target);

            if (float.IsPositiveInfinity(best))
            {
                if (!hitLayer) return false;
                target = ray.GetPoint(dLayer);                    // outside the room: as before
            }
            return true;
        }

        static void TryWall(Ray ray, Plane plane, bool facing, float l, float r, float b, float t, float front, float back, ref float best, ref Vector3 target)
        {
            if (!facing || !plane.Raycast(ray, out float d) || d >= best) return;
            var q = ray.GetPoint(d);
            const float slack = 0.01f;
            if (q.z > back + slack || q.z < front) return;        // at the desktop, or outside the room's open front
            if (q.x < l - slack || q.x > r + slack || q.y < b - slack || q.y > t + slack) return;
            best = d;
            target = q;
        }
    }
}
