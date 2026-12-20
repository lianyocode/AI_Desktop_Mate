using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Raycasts from the mouse: hovers DesktopObjects, sends clicks and double-clicks,
    /// drags windows by their title bars, resizes them by their edges and corner, and brings pressed windows to
    /// the front. (The mouse wheel zooms the camera everywhere; windows scroll with their scroll bars.)
    /// Put it on the camera.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class DesktopInteraction : MonoBehaviour
    {
        /// <summary>True while the mouse is over any 3D object with a collider (icons, windows...).</summary>
        public static bool IsHoveringObject { get; private set; }

        /// <summary>The 3D window under the mouse, if any (it gets the mouse wheel instead of the camera).</summary>
        public static DesktopWindow HoveredWindow { get; private set; }

        // Supports "Enter Play Mode" without domain reload.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            IsHoveringObject = false;
            HoveredWindow = null;
        }

        Camera cam;
        DesktopObject hovered, pressed;
        IDesktopDraggable dragging; // a title bar being moved or a window edge being resized
        Vector2 pressPosition;

        void Awake() { cam = GetComponent<Camera>(); }

        void Update()
        {
            var mouse = DesktopInput.MousePosition;
            var ray = cam.ScreenPointToRay(mouse);

            Collider hitCollider = null;
            if (!PauseMenu.IsOpen && DesktopInput.HasMouse && Physics.Raycast(ray, out var info, 500f))
                hitCollider = info.collider;

            // While dragging a window, keep hover where it is.
            DesktopObject hit = dragging == null && hitCollider != null ? hitCollider.GetComponentInParent<DesktopObject>() : null;
            if (dragging == null && hit != hovered)
            {
                if (hovered) hovered.SetHovered(false);
                hovered = hit;
                if (hovered) hovered.SetHovered(true);
            }
            IsHoveringObject = hitCollider != null || dragging != null;
            HoveredWindow = hitCollider != null ? hitCollider.GetComponentInParent<DesktopWindow>() : null;

            if (DesktopInput.LeftPressedThisFrame && hitCollider != null)
            {
                pressed = hovered;
                pressPosition = mouse;
                if (HoveredWindow != null) HoveredWindow.Press(); // bring the window to the front
                if (hitCollider.TryGetComponent(out IDesktopDraggable handle))
                {
                    dragging = handle;
                    handle.BeginDrag(ray);
                }
            }

            if (dragging != null)
            {
                if (DesktopInput.LeftHeld) dragging.Drag(ray);
                else
                {
                    dragging.EndDrag();
                    dragging = null;
                }
            }

            if (DesktopInput.LeftReleasedThisFrame)
            {
                if (pressed != null && pressed == hovered && (mouse - pressPosition).sqrMagnitude < 36f)
                    pressed.HandleClick();
                pressed = null;
            }
        }
    }
}
