using System;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>Shows the current date/time in a TextMesh Pro text, using a .NET format string.</summary>
    [RequireComponent(typeof(TMP_Text))]
    public class DesktopClock : MonoBehaviour
    {
        [Tooltip("e.g. \"h:mm tt\" -> 10:24 PM, \"dddd\" -> Tuesday, \"MMM d, yyyy\" -> Dec 1, 2026")]
        public string format = "h:mm tt";
        public bool upperCase;

        TMP_Text text;
        float nextUpdate;

        void Awake() { text = GetComponent<TMP_Text>(); }

        void Update()
        {
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 1f;
            string s = DateTime.Now.ToString(format, CultureInfo.InvariantCulture);
            text.text = upperCase ? s.ToUpperInvariant() : s;
        }
    }
}
