using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace WindowsDesktopScene
{
    /// <summary>
    /// A separate 3D element of the desktop (icon, taskbar button, file tile...).
    /// Lifts toward the viewer on hover, can spin when clicked, can bob gently when idle,
    /// and raises Clicked / DoubleClicked events.
    /// </summary>
    public class DesktopObject : MonoBehaviour
    {
        public float hoverLift = 0.3f;
        public float hoverScale = 1.06f;
        public float bobAmplitude = 0f;
        public float bobSpeed = 1.3f;
        public bool spinOnClick = true;

        public const float DoubleClickTime = 0.4f;

        public event Action Clicked;
        public event Action DoubleClicked;

        Vector3 restPosition, restScale;
        Quaternion restRotation;
        float phase, hover, pop;
        float lastClickTime = -10f;
        bool hovered;

        void Awake()
        {
            restPosition = transform.localPosition;
            restScale = transform.localScale;
            restRotation = transform.localRotation;
            phase = Random.value * 10f;
        }

        public bool IsHovered => hovered;

        /// <summary>Where the object rests (local space). Change it to move the object, e.g. after dragging.</summary>
        public Vector3 RestLocalPosition
        {
            get => restPosition;
            set => restPosition = value;
        }
        public bool playSounds = true;

        /// <summary>Extra scale for appear/disappear animations (1 = normal size).</summary>
        [System.NonSerialized] public float appear = 1f;

        public void SetHovered(bool value)
        {
            if (value && !hovered && playSounds) SoundFX.Play(Sfx.Hover);
            hovered = value;
        }
        public void Pop() { pop = 1f; }

        /// <summary>Called by DesktopInteraction when the object is clicked.</summary>
        public void HandleClick()
        {
            if (playSounds) SoundFX.Play(Sfx.Click);
            if (spinOnClick) Pop();
            Clicked?.Invoke();
            if (this == null) return; // a click handler may have destroyed this object

            float now = Time.unscaledTime;
            if (now - lastClickTime <= DoubleClickTime)
            {
                lastClickTime = -10f;
                DoubleClicked?.Invoke();
            }
            else
            {
                lastClickTime = now;
            }
        }

        void Update()
        {
            hover = Mathf.MoveTowards(hover, hovered ? 1f : 0f, Time.deltaTime * 6f);
            float e = hover * hover * (3f - 2f * hover);
            pop = Mathf.MoveTowards(pop, 0f, Time.deltaTime * 1.4f);

            float bob = bobAmplitude * Mathf.Sin(Time.time * bobSpeed + phase);
            transform.localPosition = restPosition + new Vector3(0f, bob, -hoverLift * e);
            transform.localScale = restScale * (appear * (1f + (hoverScale - 1f) * e));

            float t = 1f - pop;
            float spin = pop > 0f ? t * t * (3f - 2f * t) * 360f : 0f;
            transform.localRotation = restRotation * Quaternion.Euler(0f, spin, 0f);
        }
    }
}
