using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Right-drag (or left-drag on empty space) to orbit, scroll to zoom.
    /// When left alone, the camera drifts slowly so the depth of the desktop shows.
    /// With the room's walls on, the camera can tilt further, up to looking straight down at the floor:
    /// past floorViewStartPitch it glides over the middle of the room and backs up until the whole floor
    /// (with your desktop's icons on it) fits on screen. Scrolling zooms that view in and out too, so the
    /// floor can fill the screen. Tilt back down and it returns to the desktop.
    /// </summary>
    public class OrbitCameraController : MonoBehaviour
    {
        public Vector3 target = Vector3.zero;
        public float rotateSpeed = 3f;
        public float zoomSpeed = 0.1f;
        public float minDistance = 3f;
        public float maxDistance = 30f;
        public Vector2 yawLimits = new Vector2(-75f, 75f);
        public Vector2 pitchLimits = new Vector2(-40f, 60f);
        public bool idleSway = true;
        public float idleDelay = 3f;
        public float idleYawAmount = 12f;
        public float idlePitchAmount = 4f;
        [Tooltip("With the room's walls on: how far down the camera can tilt (90 = straight down at the floor).")]
        public float floorViewPitch = 88f;
        [Tooltip("With the walls on: tilting past this, the camera starts moving over the room to frame the floor.")]
        public float floorViewStartPitch = 45f;

        float yaw, pitch, distance, baseYaw, basePitch;
        float startDistance = 13.6f;   // the zoom the scene starts at (the floor view's "whole floor" zoom)
        float lastInputTime = -100f;
        bool leftOrbitAllowed;

        void Start()
        {
            var offset = transform.position - target;
            distance = offset.magnitude;
            if (distance > 0.01f) startDistance = distance;
            var rot = Quaternion.LookRotation(-offset.normalized, Vector3.up).eulerAngles;
            yaw = baseYaw = rot.y > 180f ? rot.y - 360f : rot.y;
            pitch = basePitch = rot.x > 180f ? rot.x - 360f : rot.x;
        }

        void LateUpdate()
        {
            if (DesktopInput.LeftPressedThisFrame) leftOrbitAllowed = !DesktopInteraction.IsHoveringObject;
            bool menuOpen = PauseMenu.IsOpen;
            bool dragging = !menuOpen && (DesktopInput.RightHeld || (DesktopInput.LeftHeld && leftOrbitAllowed));
            var delta = DesktopInput.MouseDelta;
            // The mouse wheel zooms, over windows too (they scroll with their scroll bars); the Start menu
            // keeps it for its list.
            float scroll = menuOpen || FileBrowsing.StartMenu.PointerOver ? 0f : DesktopInput.Scroll;

            if (dragging && delta.sqrMagnitude > 0f)
            {
                yaw = Mathf.Clamp(yaw + delta.x * rotateSpeed, yawLimits.x, yawLimits.y);
                pitch = Mathf.Clamp(pitch - delta.y * rotateSpeed, pitchLimits.x, MaxPitch());
                baseYaw = yaw; basePitch = pitch;
                lastInputTime = Time.time;
            }
            if (Mathf.Abs(scroll) > 0.001f)
            {
                distance = Mathf.Clamp(distance * (1f - scroll * zoomSpeed), minDistance, maxDistance);
                lastInputTime = Time.time;
            }

            if (idleSway && Time.time - lastInputTime > idleDelay)
            {
                float t = Time.time - lastInputTime - idleDelay;
                float blend = Mathf.Clamp01(t / 2f);
                yaw = baseYaw + Mathf.Sin(t * 0.25f) * idleYawAmount * blend;
                pitch = basePitch + Mathf.Sin(t * 0.17f) * idlePitchAmount * blend;
            }

            pitch = Mathf.Min(pitch, MaxPitch()); // e.g. the walls were just turned off while looking down
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            FloorView(out var focus, out float dist);
            transform.position = focus - rotation * Vector3.forward * dist;
            transform.rotation = rotation;
        }

        // How far down the camera may tilt: further when there's a room floor to look at.
        float MaxPitch() =>
            DesktopWalls.TryGetRoomHeights(out _, out _) ? Mathf.Max(pitchLimits.y, floorViewPitch) : pitchLimits.y;

        // The point the camera orbits and its distance. Normally the target and the zoom; tilted down past
        // floorViewStartPitch with the walls on, they glide to the middle of the floor and to a distance at
        // which the whole floor fits on screen at the starting zoom. Zooming scales that distance the same
        // way it scales the normal view (from about a quarter of it, the floor filling the screen, to
        // twice as far).
        void FloorView(out Vector3 focus, out float dist)
        {
            focus = target;
            dist = distance;
            if (!DesktopWalls.TryGetRoom(out float left, out float right, out float face, out float front, out _)) return;
            if (!DesktopWalls.TryGetRoomHeights(out float floorY, out _)) return;
            float t = Mathf.InverseLerp(floorViewStartPitch, Mathf.Max(floorViewStartPitch + 1f, floorViewPitch), pitch);
            if (t <= 0f) return;
            t = Mathf.SmoothStep(0f, 1f, t);

            var floorCentre = new Vector3((left + right) * 0.5f, floorY, (face + front) * 0.5f);
            var cam = GetComponent<Camera>();
            float fov = cam != null ? cam.fieldOfView : 45f, aspect = cam != null && cam.aspect > 0f ? cam.aspect : 16f / 9f;
            float halfDepth = Mathf.Abs(face - front) * 0.5f, halfWidth = (right - left) * 0.5f;
            float halfTan = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            float fit = Mathf.Max(halfDepth, halfWidth / aspect) * 1.08f / halfTan; // whole floor, small margin

            focus = Vector3.Lerp(target, floorCentre, t);
            float zoom = distance / Mathf.Max(0.01f, startDistance);   // 1 at the starting zoom
            dist = Mathf.Lerp(distance, fit * zoom, t);
        }
    }
}
