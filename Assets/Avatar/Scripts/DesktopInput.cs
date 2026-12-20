using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace WindowsDesktopScene
{
    /// <summary>Mouse and keyboard input that works with both the legacy Input Manager and the new Input System.</summary>
    public static class DesktopInput
    {
#if ENABLE_INPUT_SYSTEM
        static Mouse M => Mouse.current;
        public static bool HasMouse => M != null;
        static Vector2 RawMousePosition => M != null ? M.position.ReadValue() : Vector2.zero;
        public static bool LeftHeld => M != null && M.leftButton.isPressed;
        public static bool RightHeld => M != null && (M.rightButton.isPressed || M.middleButton.isPressed);
        public static bool LeftPressedThisFrame => M != null && M.leftButton.wasPressedThisFrame;
        public static bool LeftReleasedThisFrame => M != null && M.leftButton.wasReleasedThisFrame;
        public static bool RightPressedThisFrame => M != null && M.rightButton.wasPressedThisFrame;
        public static bool RightReleasedThisFrame => M != null && M.rightButton.wasReleasedThisFrame;
        public static Vector2 MouseDelta => M != null ? M.delta.ReadValue() * 0.1f : Vector2.zero;
        public static bool EscapePressedThisFrame => Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        public static float Scroll
        {
            get
            {
                if (M == null) return 0f;
                float raw = M.scroll.ReadValue().y;
                return Mathf.Abs(raw) > 10f ? raw / 120f : raw;
            }
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        public static bool HasMouse => Input.mousePresent;
        static Vector2 RawMousePosition => Input.mousePosition;
        public static bool LeftHeld => Input.GetMouseButton(0);
        public static bool RightHeld => Input.GetMouseButton(1) || Input.GetMouseButton(2);
        public static bool LeftPressedThisFrame => Input.GetMouseButtonDown(0);
        public static bool LeftReleasedThisFrame => Input.GetMouseButtonUp(0);
        public static bool RightPressedThisFrame => Input.GetMouseButtonDown(1);
        public static bool RightReleasedThisFrame => Input.GetMouseButtonUp(1);
        public static Vector2 MouseDelta => new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
        public static float Scroll => Input.mouseScrollDelta.y;
        public static bool EscapePressedThisFrame => Input.GetKeyDown(KeyCode.Escape);
#else
        public static bool HasMouse => false;
        static Vector2 RawMousePosition => Vector2.zero;
        public static bool LeftHeld => false;
        public static bool RightHeld => false;
        public static bool LeftPressedThisFrame => false;
        public static bool LeftReleasedThisFrame => false;
        public static bool RightPressedThisFrame => false;
        public static bool RightReleasedThisFrame => false;
        public static Vector2 MouseDelta => Vector2.zero;
        public static float Scroll => 0f;
        public static bool EscapePressedThisFrame => false;
#endif

        /// <summary>When set (the transparent overlay), where the pointer is, in screen pixels from the bottom left.
        /// The overlay reads the real Windows pointer, which keeps moving while clicks pass through the window.</summary>
        public static System.Func<Vector2> MousePositionOverride;

        public static Vector2 MousePosition => MousePositionOverride != null ? MousePositionOverride() : RawMousePosition;

        // ------------------------------------------------------------------ keyboard (used by the 3D terminal)

        public enum Key3D { Up, Down, PageUp, PageDown, C, V, L, Shift }

#if ENABLE_INPUT_SYSTEM
        static Keyboard hookedKeyboard;
        static readonly System.Text.StringBuilder typed = new System.Text.StringBuilder();
        static int typedFrame = -1;          // frame the characters in 'typed' arrived in
        static int consumedFrame = -1;
        static string typedThisFrame = "";
        static string composition = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void HookAtStartup()
        {
            // Without a domain reload the old subscription survives between play sessions: drop it first.
            if (hookedKeyboard != null)
            {
                hookedKeyboard.onTextInput -= OnText;
                hookedKeyboard.onIMECompositionChange -= OnComposition;
                hookedKeyboard = null;
            }
            typed.Clear();
            typedFrame = consumedFrame = -1;
            typedThisFrame = composition = "";
            imeKeyboard = null;
            Hook();
        }

        // (Re)attaches to the current keyboard's text and IME events.
        static void Hook()
        {
            var kb = Keyboard.current;
            if (kb == hookedKeyboard) return;
            if (hookedKeyboard != null)
            {
                hookedKeyboard.onTextInput -= OnText;
                hookedKeyboard.onIMECompositionChange -= OnComposition;
            }
            hookedKeyboard = kb;
            if (kb != null)
            {
                kb.onTextInput += OnText;
                kb.onIMECompositionChange += OnComposition;
            }
        }

        static void OnText(char c)
        {
            // Only keep this frame's characters: text typed while nothing was reading it (menu open,
            // no window in front) must not pop up later in the next text box.
            if (typedFrame != Time.frameCount) { typed.Clear(); typedFrame = Time.frameCount; }
            if (typed.Length < 512) typed.Append(c);
        }

        static void OnComposition(UnityEngine.InputSystem.LowLevel.IMECompositionString s) { composition = s.ToString() ?? ""; }

        /// <summary>Characters typed this frame ('\b' = Backspace, '\r' or '\n' = Enter). Every caller in
        /// the same frame gets the same text.</summary>
        public static string ConsumeTypedText()
        {
            if (Time.frameCount == consumedFrame) return typedThisFrame;
            consumedFrame = Time.frameCount;
            Hook();
            typedThisFrame = typedFrame == Time.frameCount ? typed.ToString() : "";
            typed.Clear();
            return typedThisFrame;
        }

        /// <summary>Turns the IME (e.g. Chinese/Japanese input) on while a text box has focus.</summary>
        public static void SetIme(bool on)
        {
            Hook();
            var kb = Keyboard.current;
            if (kb == null || (kb == imeKeyboard && imeOn == on)) return; // called every frame: only tell the device on a change
            imeKeyboard = kb;
            imeOn = on;
            kb.SetIMEEnabled(on);
        }
        static Keyboard imeKeyboard;
        static bool imeOn;

        /// <summary>Text being composed in the IME, not yet committed.</summary>
        public static string CompositionString => composition;

        public static bool CtrlHeld => Keyboard.current != null && Keyboard.current.ctrlKey.isPressed;

        public static bool KeyDown(Key3D key)
        {
            var kb = Keyboard.current;
            if (kb == null) return false;
            switch (key)
            {
                case Key3D.Up: return kb.upArrowKey.wasPressedThisFrame;
                case Key3D.Down: return kb.downArrowKey.wasPressedThisFrame;
                case Key3D.PageUp: return kb.pageUpKey.wasPressedThisFrame;
                case Key3D.PageDown: return kb.pageDownKey.wasPressedThisFrame;
                case Key3D.C: return kb.cKey.wasPressedThisFrame;
                case Key3D.V: return kb.vKey.wasPressedThisFrame;
                case Key3D.L: return kb.lKey.wasPressedThisFrame;
                case Key3D.Shift: return kb.shiftKey.isPressed;
            }
            return false;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        /// <summary>Characters typed this frame ('\b' = Backspace, '\r' or '\n' = Enter).</summary>
        public static string ConsumeTypedText() => Input.inputString;

        /// <summary>Turns the IME (e.g. Chinese/Japanese input) on while a text box has focus.</summary>
        public static void SetIme(bool on) { Input.imeCompositionMode = on ? IMECompositionMode.On : IMECompositionMode.Auto; }

        /// <summary>Text being composed in the IME, not yet committed.</summary>
        public static string CompositionString => Input.compositionString;

        public static bool CtrlHeld => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

        public static bool KeyDown(Key3D key)
        {
            switch (key)
            {
                case Key3D.Up: return Input.GetKeyDown(KeyCode.UpArrow);
                case Key3D.Down: return Input.GetKeyDown(KeyCode.DownArrow);
                case Key3D.PageUp: return Input.GetKeyDown(KeyCode.PageUp);
                case Key3D.PageDown: return Input.GetKeyDown(KeyCode.PageDown);
                case Key3D.C: return Input.GetKeyDown(KeyCode.C);
                case Key3D.V: return Input.GetKeyDown(KeyCode.V);
                case Key3D.L: return Input.GetKeyDown(KeyCode.L);
                case Key3D.Shift: return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            }
            return false;
        }
#else
        public static string ConsumeTypedText() => "";
        public static void SetIme(bool on) { }
        public static string CompositionString => "";
        public static bool CtrlHeld => false;
        public static bool KeyDown(Key3D key) => false;
#endif
    }
}
