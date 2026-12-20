using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using TMPro;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Talk to the avatar, like Mate Engine's chat: the Chat button of the avatar's right-click menu opens a
    /// text balloon beside the avatar ("Talk to me!"). Type and press Enter: the text goes to the local Ollama
    /// server (the same one the AI Chat window uses) and the reply streams into a speech balloon above the
    /// avatar's head while her mouth moves. Esc closes the input balloon; the Chat button again ends the chat
    /// (stops her reply, hides both balloons and forgets the conversation). A click
    /// elsewhere gives the keyboard back to the windows (click the balloon to type again).
    /// DesktopAvatar creates this object.
    /// </summary>
    public class AvatarChat : MonoBehaviour
    {
        [Tooltip("What the avatar is told about itself (Ollama's system prompt).")]
        [TextArea(4, 14)]
        public string systemPrompt =
            "You are a cute, cheerful anime girl who lives on the user's computer desktop as their companion. " +
            "Talk casually and warmly, like a close friend, and keep your answers short: one to three sentences " +
            "unless the user asks for more. Never say you are an AI or an assistant. Reply in the user's language.";

        [Tooltip("Ollama model to use. Empty: the model picked in the AI Chat window, or the first installed one.")]
        public string model = "";
        [Tooltip("Most tokens a reply may use when thinking is off (about 3/4 of a word each). Stops a runaway reply.")]
        public int maxReplyTokens = 300;
        [Tooltip("Most tokens when thinking is on (the reasoning counts too, so it needs more room).")]
        public int maxThinkingTokens = 1500;
        [Tooltip("Sampling temperature (Qwen's recommendation: 0.7). Some randomness keeps the model from looping.")]
        public float temperature = 0.7f;
        [Tooltip("Top-p sampling (Qwen's recommendation: 0.8).")]
        public float topP = 0.8f;
        [Tooltip("How many earlier messages (yours and hers) are sent along, so she remembers the conversation.")]
        public int historyMessages = 20;
        [Tooltip("Width of the balloons (world units; the desktop is 19.2 wide).")]
        public float balloonWidth = 3.6f;
        [Tooltip("Text size in the balloons.")]
        public float textSize = 0.2f;
        [Tooltip("Most lines a reply balloon shows (a longer reply shows its end).")]
        public int maxReplyLines = 9;
        [Tooltip("Seconds a finished reply stays up (plus a little per character).")]
        public float replySeconds = 8f;

        public static AvatarChat Instance { get; private set; }

        /// <summary>True while the input balloon has the keyboard (windows don't take typing then).</summary>
        public static bool HasKeyboard => Instance != null && Instance.open && Instance.focused && !PauseMenu.IsOpen;

        /// <summary>True when Esc belongs to the chat this frame (it closes the balloon, not the Esc menu).</summary>
        public static bool UsesEscape => Instance != null && (HasKeyboard || Instance.escapeFrame == Time.frameCount);

        public bool IsOpen => open;

        static readonly Color BalloonColor = new Color(0.99f, 0.99f, 1f);
        static readonly Color InputColor = new Color(0.93f, 0.96f, 1f);
        static readonly Color Outline = new Color(0.62f, 0.72f, 0.95f);
        static readonly Color TextDark = new Color(0.13f, 0.14f, 0.20f);
        static readonly Color TextGray = new Color(0.52f, 0.55f, 0.62f);
        static readonly Color ErrorColor = new Color(0.80f, 0.20f, 0.25f);
        const float Pad = 0.2f;

        class Balloon
        {
            public Transform root, bg;
            public TextMeshPro text;
            public BoxCollider col;
            public Material fill, rim;
            public float w, h;
            public bool tail;
            public float inset;          // room kept free at the right for a button
        }

        Balloon inputBalloon, replyBalloon;
        // The screen button on the input balloon: a monitor with a checkbox. Checked, Enter sends a picture of
        // the screen along with the typed text; unchecked, just the text. Remembered between runs.
        Transform cameraButton, checkMark;
        static bool SendScreen
        {
            get => PlayerPrefs.GetInt("ChatSendScreen", 0) == 1;
            set { PlayerPrefs.SetInt("ChatSendScreen", value ? 1 : 0); PlayerPrefs.Save(); }
        }
        BoxCollider cameraCollider;
        Material cameraFill;
        bool capturing, lastSentImage;
        const float CameraSize = 0.46f;
        static readonly Color CameraColor = new Color(0.80f, 0.86f, 1f);
        static readonly Color CameraHover = new Color(0.68f, 0.77f, 1f);
        bool built, open, focused;
        int escapeFrame = -1;

        string input = "", lastComposition = "";
        string reply = "";
        bool replyIsError, streaming, waitingForModels;
        float replyHideAt = -1f;
        int request;
        string useModel;
        List<string> installed;
        readonly List<ChatMessage> history = new List<ChatMessage>();
        readonly ConcurrentQueue<ChatEvent> events = new ConcurrentQueue<ChatEvent>();
        CancellationTokenSource stream;
        bool inputDirty = true, replyDirty = true;

        void Awake() { Instance = this; }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            stream?.Cancel();
        }

        // ------------------------------------------------------------------ open / close

        /// <summary>The avatar menu's Chat button: starts chatting, or, while chatting, ends it completely.</summary>
        public void Toggle()
        {
            if (open) EndChat();
            else Open();
        }

        /// <summary>Ends the chat: closes the input balloon, stops a reply that's still coming, hides her
        /// speech balloon and forgets the conversation, so the next chat starts fresh.</summary>
        public void EndChat()
        {
            Close();
            stream?.Cancel();
            stream = null;
            request++;                 // anything still arriving from the old request is ignored
            streaming = false;
            waitingForModels = false;
            reply = "";
            replyIsError = false;
            input = "";
            inputDirty = replyDirty = true;
            history.Clear();
            HideReply();
            var avatar = DesktopAvatar.Instance;
            if (avatar != null) avatar.IsTalking = false;
        }

        public void Open()
        {
            if (!RuntimeModels.Ready) return;
            var avatar = DesktopAvatar.Instance;
            if (avatar == null || !avatar.HasAvatar) return;
            Build();
            open = focused = true;
            inputBalloon.root.gameObject.SetActive(true);
            inputDirty = true;
            SoundFX.Play(Sfx.Open, 0.6f);
        }

        public void Close()
        {
            if (!open) return;
            open = focused = false;
            if (inputBalloon != null) inputBalloon.root.gameObject.SetActive(false);
            DesktopInput.SetIme(false);
            SoundFX.Play(Sfx.Close, 0.5f);
        }

        // ------------------------------------------------------------------ every frame

        void Update()
        {
            var avatar = DesktopAvatar.Instance;
            bool hasAvatar = avatar != null && avatar.HasAvatar;
            if (!hasAvatar)
            {
                if (open) Close();
                if (streaming) { stream?.Cancel(); streaming = false; }
                HideReply();
            }

            ReadEvents(avatar);
            if (!built) return;

            if (open)
            {
                bool overCamera = !PauseMenu.IsOpen && HitsCamera();
                if (cameraFill != null)
                {
                    var c = capturing || overCamera ? CameraHover : CameraColor;
                    if (cameraFill.HasProperty("_BaseColor")) cameraFill.SetColor("_BaseColor", c);
                    if (cameraFill.HasProperty("_Color")) cameraFill.SetColor("_Color", c);
                }
                if (DesktopInput.LeftPressedThisFrame && overCamera)
                {
                    // Ticks or unticks the box; the keyboard stays in the balloon.
                    focused = true;
                    inputDirty = true;
                    SendScreen = !SendScreen;
                    if (checkMark != null) checkMark.gameObject.SetActive(SendScreen);
                    SoundFX.Play(Sfx.Click, 0.6f);
                }
                else if (DesktopInput.LeftPressedThisFrame && !PauseMenu.IsOpen)
                {
                    bool onBalloon = Hits(inputBalloon);
                    if (onBalloon != focused) { focused = onBalloon; inputDirty = true; if (!focused) DesktopInput.SetIme(false); }
                }
                if (HasKeyboard) HandleKeyboard();
            }

            if (replyHideAt > 0f && Time.time >= replyHideAt && !streaming) HideReply();
            if (avatar != null) avatar.IsTalking = streaming && reply.Length > 0 && !replyIsError;

            if (hasAvatar) Layout(avatar);
        }

        void ReadEvents(DesktopAvatar avatar)
        {
            while (events.TryDequeue(out var e))
            {
                switch (e.kind)
                {
                    case ChatEventKind.Models:
                        installed = e.models;
                        if (!waitingForModels) break;
                        waitingForModels = false;
                        useModel = PickModel();
                        if (useModel == null) Fail("Ollama is running, but no models are installed. Run 'ollama pull llama3.2' in a terminal, then try again.");
                        else
                        {
                            try { StartReply(); }
                            catch (Exception ex) { Debug.LogException(ex); Fail("Couldn't send the message: " + (ex.InnerException ?? ex).Message); }
                        }
                        break;
                    case ChatEventKind.Token:
                        if (e.request != request) break;
                        reply += e.text;
                        replyDirty = true;
                        break;
                    case ChatEventKind.Done:
                        if (e.request != request) break;
                        streaming = false;
                        string answer = Visible(reply).Trim();
                        if (answer.Length > 0)
                        {
                            history.Add(new ChatMessage { role = "assistant", content = answer });
                            SoundFX.Play(Sfx.Notify, 0.5f);
                        }
                        replyHideAt = Time.time + replySeconds + answer.Length * 0.05f;
                        replyDirty = true;
                        break;
                    case ChatEventKind.Error:
                        if (waitingForModels) { waitingForModels = false; Fail(e.text); break; }
                        if (e.request != request || !streaming) break;
                        string why = e.text ?? "";
                        if (lastSentImage && why.IndexOf("image", StringComparison.OrdinalIgnoreCase) >= 0)
                            why += "\n(This model can't look at pictures. Pick a vision model such as qwen2.5vl, gemma3 or llava.)";
                        Fail(why);
                        break;
                }
            }
        }

        // ------------------------------------------------------------------ typing

        void HandleKeyboard()
        {
            string typed = DesktopInput.ConsumeTypedText();
            DesktopInput.SetIme(true);
            string composing = DesktopInput.CompositionString;
            if (composing != lastComposition) { lastComposition = composing; inputDirty = true; }

            if (DesktopInput.EscapePressedThisFrame)
            {
                escapeFrame = Time.frameCount;
                Close();
                return;
            }
            if (DesktopInput.CtrlHeld)
            {
                if (DesktopInput.KeyDown(DesktopInput.Key3D.V))
                {
                    input += (GUIUtility.systemCopyBuffer ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
                    inputDirty = true;
                }
                return;
            }
            if (string.IsNullOrEmpty(typed)) return;
            foreach (char c in typed)
            {
                if (c == '\b') { if (input.Length > 0) input = input.Substring(0, input.Length - 1); }
                else if (c == '\r' || c == '\n') { if (capturing) { } else if (SendScreen) SendWithScreenshot(); else Send(); }
                else if (c == '\t') input += " ";
                else if (c >= ' ') input += c;
            }
            if (input.Length > 1000) input = input.Substring(0, 1000);
            inputDirty = true;
        }

        /// <summary>Enter with the screen box ticked: takes a picture of the screen (without the avatar), then sends
        /// it with whatever is typed, or with "(Look at my screen.)" when nothing is.</summary>
        void SendWithScreenshot()
        {
            if (capturing) return;
            if (streaming || waitingForModels) { SoundFX.Play(Sfx.Error); return; } // she's still answering
            capturing = true;
            SoundFX.Play(Sfx.Click);
            // The text goes with this picture: take it now, so what's typed while the picture is taken waits
            // for the next message.
            string text = input.Trim();
            input = "";
            inputDirty = true;
            int chat = request;   // EndChat moves this on: then the picture is dropped
            StartCoroutine(OverlayScreenshot.Capture((jpeg, error) =>
            {
                capturing = false;
                if (!open || chat != request) return;  // the chat was ended meanwhile
                if (jpeg == null) { Fail(error, takeBackQuestion: false); return; }
                Send(text, Convert.ToBase64String(jpeg));
            }));
        }

        void Send() => Send(input.Trim(), null);

        void Send(string text, string imageBase64)
        {
            bool hasImage = !string.IsNullOrEmpty(imageBase64);
            if (text.Length == 0 && !hasImage) return;
            if (streaming || waitingForModels) { SoundFX.Play(Sfx.Error); return; } // she's still answering
            input = "";
            inputDirty = true;
            if (!hasImage) SoundFX.Play(Sfx.Click);  // with a picture, the click played when Enter was pressed

            var message = new ChatMessage { role = "user", content = text.Length > 0 ? text : "(Look at my screen.)" };
            if (hasImage)
            {
                // Only the newest picture is kept in the conversation: each one is a few hundred KB to resend.
                foreach (var m in history) m.images?.Clear();
                message.images.Add(imageBase64);
            }
            lastSentImage = hasImage;
            history.Add(message);
            int extra = history.Count - Mathf.Max(2, historyMessages);
            if (extra > 0) history.RemoveRange(0, extra);

            reply = "";
            replyIsError = false;
            replyHideAt = -1f;
            streaming = true;
            ShowReply();

            // Any failure starting the request shows in the balloon, instead of "thinking..." forever.
            try
            {
                if (useModel == null || installed == null)
                {
                    waitingForModels = true;
                    OllamaClient.ListModels(events); // then StartReply
                }
                else StartReply();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                waitingForModels = false;
                Fail("Couldn't send the message: " + (e.InnerException ?? e).Message);
            }
        }

        string PickModel()
        {
            if (installed == null || installed.Count == 0) return null;
            if (!string.IsNullOrWhiteSpace(model))
            {
                foreach (var m in installed) if (string.Equals(m, model.Trim(), StringComparison.OrdinalIgnoreCase)) return m;
                foreach (var m in installed) if (m.StartsWith(model.Trim() + ":", StringComparison.OrdinalIgnoreCase)) return m;
            }
            string saved = DesktopSettings.ChatModel;
            if (!string.IsNullOrEmpty(saved) && installed.Contains(saved)) return saved;
            return installed[0];
        }

        void StartReply()
        {
            var messages = new List<ChatMessage>();
            if (!string.IsNullOrWhiteSpace(systemPrompt)) messages.Add(new ChatMessage { role = "system", content = systemPrompt });
            messages.AddRange(history);
            // Your newest message goes out with " (reply as <personality.txt>)" after it. Only in what's sent:
            // the history keeps your words as you typed them, so earlier messages don't repeat it.
            string personality = ReadPersonality();
            if (personality.Length > 0)
            {
                int last = messages.FindLastIndex(m => m.role == "user");
                if (last >= 0)
                    messages[last] = new ChatMessage { role = "user", content = messages[last].content + " (reply as " + personality + ")", images = messages[last].images };
            }
            request++;
            stream?.Cancel();
            // Thinking on: leave it to the model (asking a model that can't think to think is an error).
            bool thinking = DesktopSettings.AvatarThinking;
            var options = new ChatOptions
            {
                think = thinking ? (bool?)null : false,
                maxTokens = thinking ? maxThinkingTokens : maxReplyTokens,
                temperature = temperature,
                topP = topP
            };
            stream = OllamaClient.StreamChat(useModel, messages, request, events, options);
        }

        /// <summary>The text of personality.txt in the program's folder (next to the .exe; the project folder in
        /// the editor), read for every message so edits apply at once. "" if there's no such file or it's empty.
        /// Line breaks become spaces, so it reads as one phrase inside the brackets.</summary>
        static string ReadPersonality()
        {
            try
            {
                string folder = System.IO.Path.GetDirectoryName(Application.dataPath) ?? ".";
                string path = System.IO.Path.Combine(folder, "personality.txt");
                if (!System.IO.File.Exists(path)) return "";
                string text = System.IO.File.ReadAllText(path); // UTF-8 (with or without a BOM), or UTF-16 with a BOM
                return Regex.Replace(text, @"\s*[\r\n]+\s*", " ").Trim();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Chat] Couldn't read personality.txt: " + e.Message);
                return "";
            }
        }

        void Fail(string message, bool takeBackQuestion = true)
        {
            streaming = false;
            reply = message;
            replyIsError = true;
            replyDirty = true;
            ShowReply();
            replyHideAt = Time.time + 10f;
            // A failed question is taken back, so it isn't sent again with the next one.
            if (takeBackQuestion && history.Count > 0 && history[history.Count - 1].role == "user") history.RemoveAt(history.Count - 1);
            SoundFX.Play(Sfx.Error);
            if (message.StartsWith("Can't reach")) { useModel = null; installed = null; } // look again next time
        }

        // Reasoning models think out loud between <think> tags first: that isn't shown.
        static readonly Regex Think = new Regex(@"<think>.*?(</think>|$)", RegexOptions.Singleline);
        // Also drops the invisible joiners and "show as emoji/text" selectors some emoji carry: no font has a
        // shape for them, so each would show as its own little box next to the emoji.
        static readonly Regex Invisible = new Regex("[\uFE0E\uFE0F\u200D]");
        static string Visible(string s) => Invisible.Replace(Think.Replace(s ?? "", ""), "").TrimStart();

        // ------------------------------------------------------------------ balloons

        void Build()
        {
            if (built) return;
            built = true;
            inputBalloon = NewBalloon("Chat Input", InputColor, tail: false);
            inputBalloon.inset = CameraSize + 0.12f;
            BuildCameraButton(inputBalloon.root);
            inputBalloon.root.gameObject.SetActive(false);
            replyBalloon = NewBalloon("Chat Reply", BalloonColor, tail: true);
            replyBalloon.root.gameObject.SetActive(false);
        }

        // A small rounded button with a monitor and a checkbox on it, at the input balloon's right end (placed in
        // SetText). The tick shows while pictures of the screen are sent along.
        void BuildCameraButton(Transform parent)
        {
            cameraButton = RuntimeModels.Group("Screen Button", parent);
            cameraFill = new Material(RuntimeModels.Mat(CameraColor, 0.4f, 0.3f)); // its own copy: it changes colour on hover
            RuntimeModels.RoundedBox("Back", cameraButton, Vector3.zero, CameraSize, CameraSize, 0.04f, 0.1f, cameraFill);
            var dark = RuntimeModels.Mat(new Color(0.30f, 0.36f, 0.55f), 0.5f, 0.1f);
            var glass = RuntimeModels.Mat(new Color(0.62f, 0.80f, 0.98f), 0.7f, 0.25f);
            var white = RuntimeModels.Mat(Color.white, 0.5f, 0.3f);
            var green = RuntimeModels.Mat(new Color(0.20f, 0.62f, 0.32f), 0.5f, 0.15f);

            // The monitor: a frame, its screen, a neck and a foot.
            var monitor = RuntimeModels.Group("Monitor", cameraButton, new Vector3(-0.035f, 0.035f, -0.04f));
            RuntimeModels.RoundedBox("Frame", monitor, Vector3.zero, 0.30f, 0.21f, 0.03f, 0.03f, dark);
            RuntimeModels.RoundedBox("Screen", monitor, new Vector3(0f, 0.005f, -0.02f), 0.25f, 0.155f, 0.01f, 0.015f, glass);
            RuntimeModels.Box("Neck", monitor, new Vector3(0f, -0.13f, 0f), new Vector3(0.04f, 0.05f, 0.03f), dark);
            RuntimeModels.Box("Foot", monitor, new Vector3(0f, -0.16f, 0f), new Vector3(0.15f, 0.025f, 0.03f), dark);

            // The checkbox, overlapping the monitor's lower right corner.
            var box = RuntimeModels.Group("Checkbox", cameraButton, new Vector3(0.115f, -0.1f, -0.08f));
            RuntimeModels.RoundedBox("Rim", box, Vector3.zero, 0.17f, 0.17f, 0.02f, 0.03f, dark);
            RuntimeModels.RoundedBox("Fill", box, new Vector3(0f, 0f, -0.015f), 0.13f, 0.13f, 0.01f, 0.02f, white);
            checkMark = RuntimeModels.Group("Tick", box, new Vector3(0f, 0f, -0.03f));
            RuntimeModels.Box("Short", checkMark, new Vector3(-0.03f, -0.005f, 0f), new Vector3(0.03f, 0.07f, 0.02f), green, new Vector3(0f, 0f, 45f));
            RuntimeModels.Box("Long", checkMark, new Vector3(0.035f, 0.015f, 0f), new Vector3(0.03f, 0.13f, 0.02f), green, new Vector3(0f, 0f, -40f));
            checkMark.gameObject.SetActive(SendScreen);

            cameraCollider = cameraButton.gameObject.AddComponent<BoxCollider>();
            cameraCollider.size = new Vector3(CameraSize, CameraSize, 0.12f);
        }

        bool HitsCamera()
        {
            var cam = Camera.main;
            if (cam == null || cameraCollider == null || !cameraButton.gameObject.activeInHierarchy) return false;
            return cameraCollider.Raycast(cam.ScreenPointToRay(DesktopInput.MousePosition), out _, 500f);
        }

        Balloon NewBalloon(string name, Color color, bool tail)
        {
            var b = new Balloon { tail = tail };
            b.root = RuntimeModels.Group(name, transform);
            b.fill = RuntimeModels.Mat(color, 0.35f, 0.3f);   // not too bright, or the bloom would make it glow
            b.rim = RuntimeModels.Mat(Outline, 0.4f, 0.35f);
            b.text = RuntimeModels.Text("Text", b.root, new Vector3(0f, 0f, -0.07f), "", textSize, TextDark, TextAlignmentOptions.TopLeft, balloonWidth - 2f * Pad, 2);
            b.text.textWrappingMode = TextWrappingModes.Normal;
            b.text.overflowMode = TextOverflowModes.Overflow;
            b.text.richText = false;
            b.col = b.root.gameObject.AddComponent<BoxCollider>();
            return b;
        }

        void ShowReply()
        {
            if (!built) Build();
            replyBalloon.root.gameObject.SetActive(true);
            replyDirty = true;
        }

        void HideReply()
        {
            replyHideAt = -1f;
            if (built && replyBalloon.root.gameObject.activeSelf) replyBalloon.root.gameObject.SetActive(false);
        }

        // Sets a balloon's text and resizes it to fit (at most maxLines; longer text shows its end).
        void SetText(Balloon b, string text, Color color, int maxLines)
        {
            float textW = balloonWidth - 2f * Pad - b.inset;
            float lineH = textSize * 1.3f;
            float maxTextH = lineH * Mathf.Max(1, maxLines);
            string shown = text;
            float prefH = b.text.GetPreferredValues(shown, textW, 0f).y;
            if (prefH > maxTextH + 0.01f)
            {
                // Keep the end: drop text from the start until it fits.
                int lo = 0, hi = text.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (b.text.GetPreferredValues("..." + text.Substring(mid), textW, 0f).y <= maxTextH + 0.01f) hi = mid;
                    else lo = mid + 1;
                }
                shown = "..." + text.Substring(lo);
                prefH = Mathf.Min(maxTextH, b.text.GetPreferredValues(shown, textW, 0f).y);
            }
            b.text.text = shown;
            b.text.color = color;
            float textH = Mathf.Max(lineH, prefH);
            ((RectTransform)b.text.transform).sizeDelta = new Vector2(textW, textH);

            float h = textH + 2f * Pad * 0.8f;
            float w = balloonWidth;
            if (b.bg == null || Mathf.Abs(h - b.h) > 0.02f || Mathf.Abs(w - b.w) > 0.02f)
            {
                if (b.bg != null) Destroy(b.bg.gameObject);
                b.bg = RuntimeModels.Group("Shape", b.root);
                RuntimeModels.RoundedBox("Rim", b.bg, new Vector3(0f, 0f, 0.015f), w + 0.06f, h + 0.06f, 0.04f, 0.24f, b.rim);
                RuntimeModels.RoundedBox("Fill", b.bg, new Vector3(0f, 0f, -0.01f), w, h, 0.06f, 0.21f, b.fill);
                if (b.tail)
                {
                    // A small pointer under the balloon, toward the avatar's head.
                    RuntimeModels.Box("Tail Rim", b.bg, new Vector3(0f, -h * 0.5f - 0.05f, 0.015f), new Vector3(0.3f, 0.3f, 0.04f), b.rim, new Vector3(0f, 0f, 45f));
                    RuntimeModels.Box("Tail", b.bg, new Vector3(0f, -h * 0.5f - 0.03f, -0.01f), new Vector3(0.24f, 0.24f, 0.06f), b.fill, new Vector3(0f, 0f, 45f));
                }
                b.w = w;
                b.h = h;
                b.col.center = Vector3.zero;
                b.col.size = new Vector3(w, h, 0.1f);
            }
            b.text.transform.localPosition = new Vector3(-b.inset * 0.5f, 0f, -0.07f);
            if (b == inputBalloon && cameraButton != null)
                cameraButton.localPosition = new Vector3(b.w * 0.5f - Pad * 0.6f - CameraSize * 0.5f, 0f, -0.05f);
        }

        void Layout(DesktopAvatar avatar)
        {
            if (!built) return;
            avatar.TryGetChatAnchor(out var headTop, out float left, out float right, out float frontZ);
            float z = frontZ - 0.45f;                       // in front of the avatar
            ScreenBounds(out float sx0, out float sx1, out float sy0, out float sy1);

            if (replyBalloon.root.gameObject.activeSelf)
            {
                if (replyDirty)
                {
                    replyDirty = false;
                    string shown = replyIsError ? reply : Visible(reply);
                    // Nothing to show yet: the model is loading or reasoning (its <think> part is hidden).
                    bool thinking = shown.Length == 0 && streaming;
                    if (thinking) shown = "thinking...";
                    SetText(replyBalloon, shown, replyIsError ? ErrorColor : thinking ? TextGray : TextDark, maxReplyLines);
                }
                var b = replyBalloon;
                // Above the head; if it doesn't fit under the top of the screen, beside the head instead.
                float x = Mathf.Clamp(headTop.x, sx0 + b.w * 0.5f, sx1 - b.w * 0.5f);
                float y = headTop.y + 0.35f + b.h * 0.5f;
                bool beside = y + b.h * 0.5f > sy1;
                if (beside)
                {
                    bool roomRight = sx1 - right > left - sx0;
                    x = roomRight ? right + 0.3f + b.w * 0.5f : left - 0.3f - b.w * 0.5f;
                    y = Mathf.Min(headTop.y, sy1 - b.h * 0.5f);
                }
                b.root.position = Vector3.Lerp(b.root.position, new Vector3(x, y, z), b.root.position == Vector3.zero ? 1f : 1f - Mathf.Exp(-12f * Time.deltaTime));
                var tail = b.bg != null ? b.bg.Find("Tail") : null;
                if (tail != null) tail.gameObject.SetActive(!beside);
                var tailRim = b.bg != null ? b.bg.Find("Tail Rim") : null;
                if (tailRim != null) tailRim.gameObject.SetActive(!beside);
            }

            if (open)
            {
                if (inputDirty)
                {
                    inputDirty = false;
                    bool caret = focused && Mathf.FloorToInt(Time.unscaledTime / 0.53f) % 2 == 0;
                    string composing = focused ? DesktopInput.CompositionString : "";
                    bool empty = input.Length == 0 && composing.Length == 0;
                    string text = empty ? (focused ? (caret ? "|" : " ") + "Talk to me!" : "Talk to me!  (click to type)")
                                        : input + composing + (caret ? "|" : " ");
                    SetText(inputBalloon, text, empty ? TextGray : TextDark, 4);
                }
                // Keep the caret blinking.
                if (focused && Mathf.FloorToInt(Time.unscaledTime / 0.53f) != lastBlink) { lastBlink = Mathf.FloorToInt(Time.unscaledTime / 0.53f); inputDirty = true; }

                var b = inputBalloon;
                // Beside the body at chest height, on the side with more room.
                bool roomRight = sx1 - right > left - sx0;
                float x = roomRight ? right + 0.25f + b.w * 0.5f : left - 0.25f - b.w * 0.5f;
                x = Mathf.Clamp(x, sx0 + b.w * 0.5f, sx1 - b.w * 0.5f);
                float bodyH = headTop.y - avatar.transform.position.y;
                float y = Mathf.Clamp(avatar.transform.position.y + bodyH * 0.55f, sy0 + b.h * 0.5f, sy1 - b.h * 0.5f);
                b.root.position = Vector3.Lerp(b.root.position, new Vector3(x, y, z), b.root.position == Vector3.zero ? 1f : 1f - Mathf.Exp(-12f * Time.deltaTime));
            }
        }
        int lastBlink;

        /// <summary>Where balloons may go. The desktop scene's screen is about 19 units wide; the overlay's
        /// orthographic camera covers the whole monitor, so use its real edges there.</summary>
        static void ScreenBounds(out float x0, out float x1, out float y0, out float y1)
        {
            x0 = -9.5f; x1 = 9.5f; y0 = -4.4f; y1 = 5.3f;
            var cam = Camera.main;
            if (cam == null || !cam.orthographic) return;
            const float margin = 0.2f;
            float h = cam.orthographicSize, w = h * cam.aspect;
            Vector3 c = cam.transform.position;
            x0 = c.x - w + margin; x1 = c.x + w - margin;
            y0 = c.y - h + margin; y1 = c.y + h - margin;
        }

        bool Hits(Balloon b)
        {
            var cam = Camera.main;
            if (cam == null || b == null || !b.root.gameObject.activeInHierarchy) return false;
            var ray = cam.ScreenPointToRay(DesktopInput.MousePosition);
            return b.col.Raycast(ray, out _, 500f);
        }
    }
}
