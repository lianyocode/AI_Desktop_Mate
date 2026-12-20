using TMPro;
using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>Adds a blinking text caret to the end of a TextMesh Pro text.</summary>
    [RequireComponent(typeof(TMP_Text))]
    public class TextBlink : MonoBehaviour
    {
        public float interval = 0.53f;
        public string caret = "|";
        TMP_Text text;
        string baseText;
        bool shown;

        void Awake()
        {
            text = GetComponent<TMP_Text>();
            baseText = text.text;
        }

        void Update()
        {
            bool show = Mathf.FloorToInt(Time.unscaledTime / interval) % 2 == 0;
            if (show == shown) return;
            shown = show;
            text.text = show ? baseText + caret : baseText;
        }
    }
}
