using System.Collections.Generic;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// Shows an app's taskbar button only while that app has a window open (minimized counts as open),
    /// like a taskbar with nothing pinned. Buttons line up after the search box in the order the apps
    /// were opened, pop in when an app opens, shrink away when its last window closes, and the rest
    /// slide over to close the gap.
    /// </summary>
    public class TaskbarLayout : MonoBehaviour
    {
        public TaskbarButton[] apps;
        [Tooltip("Local X (in the taskbar's space) of the first app button.")]
        public float firstX = 0.19f;
        public float spacing = 0.77f;
        public float animationSpeed = 12f;

        readonly List<TaskbarButton> order = new List<TaskbarButton>();
        readonly Dictionary<TaskbarButton, DesktopObject> objects = new Dictionary<TaskbarButton, DesktopObject>();

        void Start()
        {
            foreach (var app in apps)
            {
                if (app == null) continue;
                var obj = app.GetComponent<DesktopObject>();
                objects[app] = obj;
                obj.appear = 0f;
                app.gameObject.SetActive(false);
            }
        }

        void Update()
        {
            var browser = FileBrowser.Instance;
            float k = 1f - Mathf.Exp(-animationSpeed * Time.unscaledDeltaTime);

            foreach (var app in apps)
            {
                if (app == null || !objects.TryGetValue(app, out var obj)) continue;
                bool open = browser != null && browser.CountInGroup(app.group) > 0;
                int index = order.IndexOf(app);

                if (open && index < 0)
                {
                    // Newly opened: appear straight in its slot at the end of the row.
                    order.Add(app);
                    var rest = obj.RestLocalPosition;
                    rest.x = SlotX(order.Count - 1);
                    obj.RestLocalPosition = rest;
                    if (!app.gameObject.activeSelf)
                    {
                        obj.appear = 0f;
                        app.gameObject.SetActive(true);
                    }
                }
                else if (!open && index >= 0)
                {
                    order.RemoveAt(index);
                }
            }

            foreach (var app in apps)
            {
                if (app == null || !objects.TryGetValue(app, out var obj) || !app.gameObject.activeSelf) continue;
                int index = order.IndexOf(app);
                if (index >= 0)
                {
                    obj.appear = Mathf.Lerp(obj.appear, 1f, k);
                    if (obj.appear > 0.999f) obj.appear = 1f;
                    var rest = obj.RestLocalPosition;
                    rest.x = Mathf.Lerp(rest.x, SlotX(index), k);
                    obj.RestLocalPosition = rest;
                }
                else
                {
                    obj.appear = Mathf.MoveTowards(obj.appear, 0f, Time.unscaledDeltaTime * 6f);
                    if (obj.appear <= 0f)
                    {
                        obj.SetHovered(false);
                        app.gameObject.SetActive(false);
                    }
                }
            }
        }

        float SlotX(int index) => firstX + index * spacing;
    }
}
