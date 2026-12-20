using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>Anything the mouse can drag (DesktopInteraction looks for this on the collider under the mouse).</summary>
    public interface IDesktopDraggable
    {
        void BeginDrag(Ray ray);
        void Drag(Ray ray);
        void EndDrag();
    }

    /// <summary>Put on a collider (e.g. a title bar) to let the mouse drag 'target' across the desktop.</summary>
    public class WindowDragHandle : MonoBehaviour, IDesktopDraggable
    {
        public Transform target;
        public Vector2 limitsX = new Vector2(-9f, 9f);
        public Vector2 limitsY = new Vector2(-4.2f, 5f);

        Plane plane;
        Vector3 offset;

        public void BeginDrag(Ray ray)
        {
            if (target == null) return;
            plane = new Plane(Vector3.back, target.position);
            offset = plane.Raycast(ray, out float d) ? target.position - ray.GetPoint(d) : Vector3.zero;
        }

        public void Drag(Ray ray)
        {
            if (target == null || !plane.Raycast(ray, out float d)) return;
            var p = ray.GetPoint(d) + offset;
            p.x = Mathf.Clamp(p.x, limitsX.x, limitsX.y);
            p.y = Mathf.Clamp(p.y, limitsY.x, limitsY.y);
            p.z = target.position.z;
            target.position = p;
        }

        public void EndDrag() { }
    }

    /// <summary>A window's scroll bar track: press to jump there, drag to scroll (see DesktopWindow.BuildScrollBar).</summary>
    public class ScrollBarHandle : MonoBehaviour, IDesktopDraggable
    {
        public DesktopWindow window;
        public void BeginDrag(Ray ray) { if (window != null) window.ScrollFromPointer(ray, true); }
        public void Drag(Ray ray) { if (window != null) window.ScrollFromPointer(ray, false); }
        public void EndDrag() { }
    }

    /// <summary>Put on a collider at a window's edge or corner to resize the window by dragging.</summary>
    public class WindowResizeHandle : MonoBehaviour, IDesktopDraggable
    {
        DesktopWindow window;
        bool resizeX, resizeY;

        Plane plane;
        Vector3 startPoint, topLeft;
        Vector2 startSize;
        bool active;

        public void Setup(DesktopWindow owner, bool horizontal, bool vertical)
        {
            window = owner;
            resizeX = horizontal;
            resizeY = vertical;
        }

        public void BeginDrag(Ray ray)
        {
            active = false;
            if (window == null) return;
            plane = new Plane(Vector3.back, window.transform.position);
            if (!plane.Raycast(ray, out float d)) return;
            startPoint = ray.GetPoint(d);
            startSize = new Vector2(window.Width, window.Height);
            topLeft = window.TopLeftWorld;
            active = true;
        }

        public void Drag(Ray ray)
        {
            if (!active || window == null || !plane.Raycast(ray, out float d)) return;
            var delta = (ray.GetPoint(d) - startPoint) / Mathf.Max(0.0001f, window.transform.lossyScale.x);
            float w = resizeX ? startSize.x + delta.x : startSize.x;
            float h = resizeY ? startSize.y - delta.y : startSize.y; // dragging down makes it taller
            window.Resize(w, h, topLeft);
        }

        public void EndDrag()
        {
            if (active && window != null) window.FinishResize();
            active = false;
        }
    }
}
