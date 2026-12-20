using TMPro;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>Shows a small 3D tooltip above a desktop object after the mouse rests on it.</summary>
    [RequireComponent(typeof(DesktopObject))]
    public class HoverTooltip : MonoBehaviour
    {
        [TextArea] public string text;
        public float delay = 0.45f;

        DesktopObject obj;
        BoxCollider box;
        float hoverTime;

        void Awake()
        {
            obj = GetComponent<DesktopObject>();
            box = GetComponent<BoxCollider>();
        }

        void Update()
        {
            if (obj.IsHovered && !PauseMenu.IsOpen && !string.IsNullOrEmpty(text))
            {
                hoverTime += Time.unscaledDeltaTime;
                if (hoverTime >= delay) TooltipDisplay.Show(this, text, Anchor());
            }
            else if (hoverTime > 0f)
            {
                hoverTime = 0f;
                TooltipDisplay.Hide(this);
            }
        }

        void OnDisable() { TooltipDisplay.Hide(this); }

        Vector3 Anchor()
        {
            var b = box != null ? box.bounds : new Bounds(transform.position, Vector3.one * 0.4f);
            return new Vector3(b.center.x, b.max.y + 0.32f, b.min.z - 0.3f);
        }
    }

    /// <summary>The one tooltip shown at a time: a dark rounded label built from 3D parts.</summary>
    public static class TooltipDisplay
    {
        static GameObject root;
        static TextMeshPro label;
        static Transform background;
        static object owner;
        static string shownText;

        public static void Show(object who, string text, Vector3 anchor)
        {
            if (!RuntimeModels.Ready) return;
            if (root == null)
            {
                root = new GameObject("Tooltip");
                label = RuntimeModels.Text("Text", root.transform, new Vector3(0, 0, -0.04f), "", 0.17f, new Color(0.95f, 0.96f, 0.98f), TextAlignmentOptions.Center);
                shownText = null;
            }
            owner = who;
            if (text != shownText)
            {
                shownText = text;
                label.text = text;
                float w = Mathf.Max(0.6f, label.GetPreferredValues(text).x + 0.36f);
                if (background != null) Object.Destroy(background.gameObject);
                background = RuntimeModels.RoundedBox("Background", root.transform, Vector3.zero, w, 0.38f, 0.04f, 0.1f,
                    RuntimeModels.Mat(new Color(0.12f, 0.14f, 0.20f), 0.7f));
            }
            anchor.x = Mathf.Clamp(anchor.x, -8.6f, 8.6f);
            root.transform.position = anchor;
            if (!root.activeSelf) root.SetActive(true);
        }

        public static void Hide(object who)
        {
            if (root == null || owner != who) return;
            owner = null;
            root.SetActive(false);
        }
    }
}
