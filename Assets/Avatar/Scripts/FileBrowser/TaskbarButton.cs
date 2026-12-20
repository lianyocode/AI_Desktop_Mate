using System.Collections.Generic;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// A taskbar button that belongs to a group of windows (e.g. all File Explorer windows).
    /// Click: open a window if none is open, minimize it if it's in front, restore it if minimized,
    /// otherwise bring it to the front. Shows an indicator bar under the icon: short when the group has
    /// open windows, long when one of them is the front window. Minimized windows fly into this button.
    /// </summary>
    [RequireComponent(typeof(DesktopObject))]
    public class TaskbarButton : MonoBehaviour
    {
        public string group = "Explorer";
        public ShortcutTarget defaultTarget = ShortcutTarget.Documents;
        [Tooltip("Optional bar under the icon (its local X scale is animated).")]
        public Transform indicator;
        public float openWidth = 0.08f;
        public float focusedWidth = 0.2f;

        static readonly List<TaskbarButton> all = new List<TaskbarButton>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { all.Clear(); }

        DesktopObject obj;

        void Awake()
        {
            obj = GetComponent<DesktopObject>();
            obj.Clicked += OnClicked;
        }

        /// <summary>The button's resting place (it can slide along the taskbar as other apps open and close).</summary>
        Vector3 RestWorldPosition =>
            obj != null && transform.parent != null ? transform.parent.TransformPoint(obj.RestLocalPosition) : transform.position;

        // Registered for the object's whole life: hidden buttons (no window open yet) still say where they go.
        void OnEnable() { if (!all.Contains(this)) all.Add(this); }
        void OnDestroy() { all.Remove(this); }

        /// <summary>Where windows of this group fly to when minimized.</summary>
        public static Vector3? PositionFor(string group)
        {
            foreach (var b in all)
                if (b != null && b.group == group) return b.RestWorldPosition;
            return null;
        }

        void OnClicked()
        {
            var browser = FileBrowser.Instance;
            if (browser == null) return;
            var window = browser.LatestInGroup(group);
            if (window == null) browser.Open(defaultTarget);
            else if (window.IsMinimized || window.IsMinimizing) window.Restore();
            else if (window.IsFront) window.Minimize();
            else browser.Focus(window);
        }

        void Update()
        {
            if (indicator == null) return;
            var browser = FileBrowser.Instance;
            int count = browser != null ? browser.CountInGroup(group) : 0;
            bool show = count > 0;
            if (indicator.gameObject.activeSelf != show) indicator.gameObject.SetActive(show);
            if (!show) return;

            var front = browser.FrontWindow;
            float target = front != null && front.TaskbarGroup == group ? focusedWidth : openWidth;
            var s = indicator.localScale;
            s.x = Mathf.Lerp(s.x, target, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            indicator.localScale = s;
        }
    }
}
