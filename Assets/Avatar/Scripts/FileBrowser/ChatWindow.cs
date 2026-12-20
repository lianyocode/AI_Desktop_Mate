using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// A 3D chat window talking to your local Ollama. Replies stream in word by word.
    ///
    /// Keys (when the window is in front): type, Enter to send, Backspace, Ctrl+V paste,
    /// Up recall your last message (in an empty box), Ctrl+L new chat, Up/Down, PageUp/PageDown or the scroll bar to scroll.
    /// Buttons: New chat, change model (>), Stop.
    /// </summary>
    public class ChatWindow : DesktopWindow
    {
        const float StartWidth = 11.5f, StartHeight = 7.6f;
        const float Em = 0.19f;
        const float RowH = Em * 1.3f;
        float W => BuiltWidth;  // the size the visuals were built at (see DesktopWindow)
        float H => BuiltHeight;
        protected override Vector2 MinSize => new Vector2(6.5f, 4.5f);

        static readonly Color FrameColor = new Color(0.87f, 0.89f, 0.93f);
        static readonly Color PanelColor = new Color(0.985f, 0.987f, 0.99f);
        static readonly Color TextDark = new Color(0.13f, 0.14f, 0.17f);
        static readonly Color TextGray = new Color(0.45f, 0.47f, 0.52f);
        static readonly Color UserColor = new Color(0.10f, 0.42f, 0.85f);
        static readonly Color ModelColor = new Color(0.45f, 0.25f, 0.80f);
        static readonly Color ErrorColor = new Color(0.82f, 0.20f, 0.20f);
        static readonly Color KeyColor = new Color(0.78f, 0.81f, 0.87f);

        enum Kind { User, Assistant, Error, Info }

        class Message
        {
            public Kind kind;
            public string text;
            public string model;
        }

        struct Row
        {
            public string text;
            public Color color;
            public Row(string t, Color c) { text = t; color = c; }
        }

        public override string TaskbarGroup => "AIChat";
        public override string SaveData() => model ?? "";

        // ------------------------------------------------------------------ chat state
        readonly List<Message> transcript = new List<Message>();
        readonly ConcurrentQueue<ChatEvent> events = new ConcurrentQueue<ChatEvent>();
        List<string> models = new List<string>();
        string model, preferredModel;
        bool streaming, modelsLoaded, connectFailed;
        int request;
        CancellationTokenSource stream;
        string input = "", lastSent = "", lastComposition = "";
        int scroll;
        int totalRows;     // all transcript rows, wrapped: for the scroll bar
        bool dirty = true, caretOn;

        // ------------------------------------------------------------------ visuals
        TextMeshPro titleText, modelText, inputText, stopGlyph;
        TextMeshPro[] rows;
        int cols, visibleRows, inputCols;
        float charW, left, top;

        public void Init(FileBrowser browser, string savedModel = null)
        {
            preferredModel = !string.IsNullOrEmpty(savedModel) ? savedModel : DesktopSettings.ChatModel;
            InitWindow(browser, ShortcutTarget.AIChat.ToString(), StartWidth, StartHeight);
            AddInfo("Chat with your local Ollama models. Type a message and press Enter.");
            OllamaClient.ListModels(events);
        }

        public override void Close()
        {
            StopStreaming();
            base.Close();
        }

        void OnDestroy() { StopStreaming(); }

        // ================================================================== visuals

        protected override void BuildVisual()
        {
            titleText = BuildFrame(FrameColor, TextDark);

            float barY = H * 0.5f - TitleH - 0.34f;
            MakeKey("New Chat", new Vector3(-W * 0.5f + 0.95f, barY, -0.12f), new Vector2(1.4f, 0.44f), KeyColor, "New chat", TextDark, NewChat, 0.17f);

            float pillLeft = -W * 0.5f + 1.85f, pillRight = W * 0.5f - 2.3f;
            RuntimeModels.RoundedBox("Model Pill", Visual, new Vector3((pillLeft + pillRight) * 0.5f, barY, -0.1f), pillRight - pillLeft, 0.44f, 0.05f, 0.1f, RuntimeModels.Mat(Color.white, 0.5f));
            modelText = RuntimeModels.Text("Model", Visual, new Vector3(pillLeft + 0.18f, barY, -0.13f), "", 0.17f, TextDark, TextAlignmentOptions.Left, pillRight - pillLeft - 0.36f);
            modelText.rectTransform.pivot = new Vector2(0f, 0.5f);
            MakeKey("Next Model", new Vector3(pillRight + 0.36f, barY, -0.12f), new Vector2(0.5f, 0.44f), KeyColor, ">", TextDark, NextModel);
            stopGlyph = MakeKey("Stop", new Vector3(W * 0.5f - 0.75f, barY, -0.12f), new Vector2(1.0f, 0.44f), new Color(0.93f, 0.80f, 0.80f), "Stop", ErrorColor, StopStreaming, 0.17f);

            // Transcript panel
            float panelTop = barY - 0.32f, panelBottom = -H * 0.5f + 1.0f;
            RuntimeModels.Box("Transcript Panel", Visual, new Vector3(0, (panelTop + panelBottom) * 0.5f, -0.08f), new Vector3(W - 0.24f, panelTop - panelBottom, 0.02f), RuntimeModels.Mat(PanelColor, 0.4f));

            var font = FontLibrary.Mono(null);
            left = -W * 0.5f + 0.32f;
            top = panelTop - 0.12f;
            visibleRows = Mathf.Max(1, Mathf.FloorToInt((top - panelBottom - 0.06f) / RowH));
            rows = new TextMeshPro[visibleRows];
            for (int i = 0; i < visibleRows; i++)
            {
                var row = RuntimeModels.Text("Row " + i, Visual, new Vector3(left, top - RowH * (i + 0.5f), -0.1f), "", Em, TextDark, TextAlignmentOptions.Left);
                if (font != null) row.font = font;
                row.richText = false;
                rows[i] = row;
            }
            charW = rows[0].GetPreferredValues("MMMMMMMMMM").x / 10f;
            if (charW <= 0.001f || float.IsNaN(charW)) charW = Em * 0.55f;
            cols = Mathf.Max(20, Mathf.FloorToInt((W - 0.64f) / charW));

            // Input box
            float inputY = -H * 0.5f + 0.52f;
            RuntimeModels.RoundedBox("Input Box", Visual, new Vector3(0, inputY, -0.1f), W - 0.5f, 0.56f, 0.06f, 0.14f, RuntimeModels.Mat(Color.white, 0.6f));
            inputText = RuntimeModels.Text("Input", Visual, new Vector3(-W * 0.5f + 0.45f, inputY, -0.14f), "", Em, TextDark, TextAlignmentOptions.Left);
            if (font != null) inputText.font = font;
            inputText.richText = false;
            inputCols = Mathf.Max(10, Mathf.FloorToInt((W - 0.9f) / charW));
            BuildScrollBar(panelTop - 0.06f, panelBottom + 0.06f);

            caretOn = false;
            dirty = true;
        }

        protected override void Update()
        {
            base.Update();
            DrainEvents();
            HandleKeyboard();

            bool blink = Mathf.FloorToInt(Time.unscaledTime / 0.53f) % 2 == 0;
            bool wantCaret = blink && IsFront && !PauseMenu.IsOpen;
            if (wantCaret != caretOn) { caretOn = wantCaret; dirty = true; }
            if (dirty) Render();
        }

        public override void OnScroll(float delta)
        {
            scroll = Mathf.Max(0, scroll + Mathf.RoundToInt(delta * 3f));
            dirty = true;
        }

        void Render()
        {
            dirty = false;
            if (rows == null) return;

            string state = streaming ? "  (replying...)" : "";
            titleText.text = "AI Chat" + (model != null ? "  -  " + model : "") + state;
            modelText.text = model != null ? "Model:  " + model + (models.Count > 1 ? "   (" + (models.IndexOf(model) + 1) + " of " + models.Count + ")" : "")
                : connectFailed ? "Ollama isn't reachable  (click > to retry)" : modelsLoaded ? "No models installed  (click > to check again)" : "Connecting to Ollama...";
            stopGlyph.alpha = streaming ? 1f : 0.3f;

            // Input line: show the end of long input.
            string shown = input + lastComposition;
            string placeholder = model != null ? "Message " + model + "...  (Enter to send)" : "Waiting for a model...";
            if (shown.Length == 0)
            {
                inputText.text = (caretOn ? "|" : " ") + placeholder;
                inputText.color = TextGray;
            }
            else
            {
                string tail = TailThatFits(shown, inputCols - 1);
                inputText.text = tail + (caretOn ? "|" : "");
                inputText.color = TextDark;
            }

            // Transcript rows, wrapped from the bottom up as far as needed.
            int need = visibleRows + scroll;
            var visual = new List<Row>(need + 8);
            var wrapped = new List<string>();
            for (int m = transcript.Count - 1; m >= 0 && visual.Count < need; m--)
            {
                var msg = transcript[m];
                var color = msg.kind == Kind.Error ? ErrorColor : msg.kind == Kind.Info ? TextGray : TextDark;
                string body = msg.kind == Kind.Assistant && msg.text.Length == 0 && streaming && m == transcript.Count - 1 ? "..." : msg.text;
                var paragraphs = body.Replace("\r", "").Split('\n');
                visual.Add(new Row("", TextDark)); // blank line after each message
                for (int p = paragraphs.Length - 1; p >= 0 && visual.Count < need; p--)
                {
                    wrapped.Clear();
                    Wrap(paragraphs[p].Replace("\t", "    "), cols, wrapped);
                    for (int w = wrapped.Count - 1; w >= 0 && visual.Count < need; w--) visual.Add(new Row(wrapped[w], color));
                }
                if (msg.kind == Kind.User) visual.Add(new Row("You", UserColor));
                else if (msg.kind == Kind.Assistant) visual.Add(new Row(msg.model ?? "Assistant", ModelColor));
            }
            if (visual.Count > 0 && visual[0].text.Length == 0) visual.RemoveAt(0); // no blank row at the very bottom
            totalRows = CountRows(wrapped);
            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, visual.Count - visibleRows));

            int count = Mathf.Min(visibleRows, visual.Count - scroll);
            int topIndex = scroll + count - 1;
            for (int r = 0; r < visibleRows; r++)
            {
                if (r < count)
                {
                    var row = visual[topIndex - r];
                    rows[r].text = row.text;
                    rows[r].color = row.color;
                }
                else rows[r].text = "";
            }
        }

        // ================================================================== keyboard

        void HandleKeyboard()
        {
            string typed = DesktopInput.ConsumeTypedText();
            if (!IsFront || PauseMenu.IsOpen) return;
            DesktopInput.SetIme(true);
            string composing = DesktopInput.CompositionString;
            if (composing != lastComposition) { lastComposition = composing; dirty = true; }

            if (DesktopInput.CtrlHeld)
            {
                if (DesktopInput.KeyDown(DesktopInput.Key3D.V))
                {
                    input += (GUIUtility.systemCopyBuffer ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", " ");
                    dirty = true;
                }
                else if (DesktopInput.KeyDown(DesktopInput.Key3D.L)) NewChat();
                return;
            }

            // Up: in an empty input box, bring back your last message; otherwise scroll up. Down scrolls down.
            if (DesktopInput.KeyDown(DesktopInput.Key3D.Up))
            {
                if (input.Length == 0 && lastSent.Length > 0) input = lastSent;
                else scroll += 3;
                dirty = true;
            }
            if (DesktopInput.KeyDown(DesktopInput.Key3D.Down)) { scroll = Mathf.Max(0, scroll - 3); dirty = true; }
            if (DesktopInput.KeyDown(DesktopInput.Key3D.PageUp)) { scroll += visibleRows - 1; dirty = true; }
            if (DesktopInput.KeyDown(DesktopInput.Key3D.PageDown)) { scroll = Mathf.Max(0, scroll - (visibleRows - 1)); dirty = true; }

            if (string.IsNullOrEmpty(typed)) return;
            foreach (char c in typed)
            {
                if (c == '\b') { if (input.Length > 0) input = input.Substring(0, input.Length - 1); }
                else if (c == '\r' || c == '\n') Send();
                else if (c == '\t') input += "    ";
                else if (c >= ' ') input += c;
            }
            dirty = true;
        }

        // ================================================================== chat

        void Send()
        {
            string text = input.Trim();
            if (text.Length == 0) return;
            if (streaming) { SoundFX.Play(Sfx.Error); return; } // wait for the current reply
            if (model == null)
            {
                SoundFX.Play(Sfx.Error);
                if (modelsLoaded) AddError("No model to chat with. Install one first, e.g. run 'ollama pull llama3.2' in the terminal.");
                else
                {
                    AddInfo("Connecting to Ollama...");
                    connectFailed = false;
                    OllamaClient.ListModels(events);
                }
                return;
            }

            input = "";
            lastSent = text;
            scroll = 0;
            transcript.Add(new Message { kind = Kind.User, text = text });

            var history = new List<ChatMessage>();
            foreach (var m in transcript)
            {
                if (m.kind == Kind.User) history.Add(new ChatMessage { role = "user", content = m.text });
                else if (m.kind == Kind.Assistant && m.text.Length > 0) history.Add(new ChatMessage { role = "assistant", content = m.text });
            }

            transcript.Add(new Message { kind = Kind.Assistant, text = "", model = model });
            streaming = true;
            request++;
            stream = OllamaClient.StreamChat(model, history, request, events);
            dirty = true;
        }

        void DrainEvents()
        {
            while (events.TryDequeue(out var e))
            {
                switch (e.kind)
                {
                    case ChatEventKind.Models:
                        modelsLoaded = true;
                        connectFailed = false;
                        models = e.models ?? new List<string>();
                        if (models.Count == 0) { model = null; AddInfo("Ollama is running, but no models are installed. Run 'ollama pull llama3.2' in the terminal, then click New chat."); }
                        else if (model == null || !models.Contains(model)) // keep the model in use if it's still installed
                            model = models.Contains(preferredModel) ? preferredModel : models[0];
                        break;

                    case ChatEventKind.Token:
                        if (e.request != request) break;
                        var last = transcript.Count > 0 ? transcript[transcript.Count - 1] : null;
                        if (last != null && last.kind == Kind.Assistant) last.text += e.text;
                        break;

                    case ChatEventKind.Done:
                        if (e.request != request) break;
                        streaming = false;
                        stream = null;
                        if (e.text == "stopped") AddInfo("(stopped)");
                        else SoundFX.Play(Sfx.Notify);
                        break;

                    case ChatEventKind.Error:
                        if (e.request != 0 && e.request != request) break;
                        if (e.request != 0)
                        {
                            streaming = false;
                            stream = null;
                            RemoveEmptyReply(); // only for a failed reply (a model-list error can come mid-reply)
                        }
                        else connectFailed = true; // couldn't list models: Ollama not running?
                        AddError(e.text);
                        SoundFX.Play(Sfx.Error);
                        break;
                }
                dirty = true;
            }
        }

        void NewChat()
        {
            StopStreaming();
            request++;          // ignore anything still arriving from the old reply
            streaming = false;
            transcript.Clear();
            scroll = 0;
            AddInfo("New chat" + (model != null ? " with " + model : "") + ".");
            if (model == null) { connectFailed = false; OllamaClient.ListModels(events); } // try again (e.g. Ollama started since)
            dirty = true;
        }

        void NextModel()
        {
            if (models.Count <= 1) { connectFailed = false; OllamaClient.ListModels(events); } // refresh the list
            if (models.Count == 0) return;
            int i = models.IndexOf(model);
            model = models[(i + 1) % models.Count];
            preferredModel = model;
            DesktopSettings.ChatModel = model;
            DesktopSettings.Save();
            dirty = true;
        }

        void StopStreaming()
        {
            if (stream != null)
            {
                stream.Cancel();
                stream = null;
            }
        }

        void RemoveEmptyReply()
        {
            if (transcript.Count > 0)
            {
                var last = transcript[transcript.Count - 1];
                if (last.kind == Kind.Assistant && last.text.Length == 0) transcript.RemoveAt(transcript.Count - 1);
            }
        }

        void AddInfo(string text) { transcript.Add(new Message { kind = Kind.Info, text = text }); dirty = true; }
        void AddError(string text) { transcript.Add(new Message { kind = Kind.Error, text = text }); dirty = true; }

        // ================================================================== text layout (monospace, CJK = 2 columns)

        static bool IsWide(char c) =>
            c >= 0x1100 && (c <= 0x115F || (c >= 0x2E80 && c <= 0xA4CF && c != 0x303F) || (c >= 0xAC00 && c <= 0xD7A3) ||
                            (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFE30 && c <= 0xFE4F) || (c >= 0xFF00 && c <= 0xFF60) || (c >= 0xFFE0 && c <= 0xFFE6));

        static int CharWidth(char c) => IsWide(c) ? 2 : 1;

        /// <summary>Word-wraps one paragraph into lines of at most 'cols' columns (CJK text can break anywhere).</summary>
        // How many rows the whole transcript takes (as Render lays it out), for the scroll bar.
        int CountRows(List<string> scratch)
        {
            int n = 0;
            for (int m = 0; m < transcript.Count; m++)
            {
                var msg = transcript[m];
                string body = msg.kind == Kind.Assistant && msg.text.Length == 0 && streaming && m == transcript.Count - 1 ? "..." : msg.text;
                n += 1;                                                    // blank line after the message
                if (msg.kind == Kind.User || msg.kind == Kind.Assistant) n += 1; // "You" / model name
                foreach (var p in body.Replace("\r", "").Split('\n'))
                {
                    scratch.Clear();
                    Wrap(p.Replace("\t", "    "), cols, scratch);
                    n += scratch.Count;
                }
            }
            return Mathf.Max(0, n - 1);                                    // no blank row at the very bottom
        }

        protected override bool ScrollInfo(out float visible, out float position)
        {
            int extra = Mathf.Max(0, totalRows - visibleRows);
            visible = totalRows > 0 ? Mathf.Clamp01(visibleRows / (float)totalRows) : 1f;
            position = extra > 0 ? 1f - scroll / (float)extra : 1f;
            return extra > 0;
        }

        protected override void ScrollTo(float position)
        {
            int extra = Mathf.Max(0, totalRows - visibleRows);
            int s = Mathf.RoundToInt((1f - position) * extra);
            if (s != scroll) { scroll = s; dirty = true; }
        }

        static void Wrap(string text, int cols, List<string> output)
        {
            if (text.Length == 0) { output.Add(""); return; }
            int start = 0;
            while (start < text.Length)
            {
                int width = 0, i = start, breakAt = -1;
                while (i < text.Length)
                {
                    int w = CharWidth(text[i]);
                    if (width + w > cols) break;
                    width += w;
                    if (text[i] == ' ' || IsWide(text[i])) breakAt = i + 1;
                    i++;
                }
                if (i >= text.Length) { output.Add(text.Substring(start)); return; }
                int next = breakAt > start ? breakAt : Math.Max(i, start + 1);
                output.Add(text.Substring(start, next - start).TrimEnd());
                start = next;
                while (start < text.Length && text[start] == ' ') start++;
            }
        }

        static string TailThatFits(string text, int cols)
        {
            int width = 0, i = text.Length;
            while (i > 0)
            {
                int w = CharWidth(text[i - 1]);
                if (width + w > cols) break;
                width += w;
                i--;
            }
            return i > 0 ? text.Substring(i) : text;
        }
    }
}
