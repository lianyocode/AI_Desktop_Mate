using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// A 3D Windows PowerShell window. Runs a hidden powershell.exe with redirected input/output and
    /// draws its text on 3D rows. Type when the window is in front; Enter runs the line.
    ///
    /// Keys: Enter run, Backspace, Up/Down history, Ctrl+V paste, Ctrl+L clear, Ctrl+C stop (restarts
    /// PowerShell in the same folder), PageUp/PageDown or mouse wheel scroll.
    /// Limits: not a full console, so full-screen programs (vim, interactive REPLs) and colour output
    /// aren't supported; normal commands, scripts and command-line tools work.
    /// </summary>
    public class TerminalWindow : DesktopWindow
    {
        const float StartWidth = 11.6f, StartHeight = 7.2f;
        float W => BuiltWidth;  // the size the visuals were built at (see DesktopWindow)
        float H => BuiltHeight;
        protected override Vector2 MinSize => new Vector2(5f, 3f);
        const float Em = 0.2f;              // font size (world units)
        const float RowH = Em * 1.22f;      // distance between rows
        const int MaxLines = 3000;          // scrollback
        const string Marker = "\u0001WDS:"; // our "command finished" line (followed by the current folder)

        static readonly Color FrameColor = new Color(0.87f, 0.89f, 0.93f);
        static readonly Color ScreenColor = new Color(0.004f, 0.14f, 0.34f); // classic Windows PowerShell blue
        static readonly Color TextColor = new Color(0.93f, 0.94f, 0.96f);
        static readonly Color ErrorColor = new Color(1f, 0.50f, 0.50f);
        static readonly Color TitleColor = new Color(0.13f, 0.14f, 0.17f);
        static readonly Regex AnsiEscape = new Regex(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07]*\x07|[@-Z\\-_])", RegexOptions.Compiled);

        struct Line
        {
            public string text;
            public bool error;
            public Line(string t, bool e) { text = t; error = e; }
        }

        // ------------------------------------------------------------------ process state
        Process process;
        StreamWriter stdin;
        int generation;                    // ignores output from a process we already replaced
        readonly ConcurrentQueue<(int gen, string text, bool error)> incoming = new ConcurrentQueue<(int, string, bool)>();
        readonly StringBuilder partialOut = new StringBuilder();
        readonly StringBuilder partialErr = new StringBuilder();
        string cwd;
        int pendingCommands;
        bool busy, exited;

        // ------------------------------------------------------------------ screen state
        readonly List<Line> lines = new List<Line>();
        readonly List<string> history = new List<string>();
        int historyIndex;
        string input = "";
        int scroll;                        // rows scrolled back from the bottom
        int totalRows;                     // all rows (scrollback + input), wrapped: for the scroll bar
        bool dirty = true, caretOn;
        string lastComposition = "";

        TextMeshPro titleText;
        TextMeshPro[] rows;
        Transform caret;
        int cols, visibleRows;
        float charW, left, top;

        static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // ================================================================== lifecycle

        public override string TaskbarGroup => "Terminal";

        /// <summary>Remembers the current folder so the terminal reopens there.</summary>
        public override string SaveData() => cwd ?? "";

        public void Init(FileBrowser browser, string startFolder = null)
        {
            InitWindow(browser, ShortcutTarget.Terminal.ToString(), StartWidth, StartHeight);
            AddLine("Windows PowerShell (3D)", false);
            AddLine("Enter runs a command. Up/Down: history. Ctrl+V: paste. Ctrl+L: clear. Ctrl+C: stop. Wheel/PageUp: scroll.", false);
            AddLine("", false);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            StartShell(!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder) ? startFolder : Home);
#else
            AddLine("The 3D terminal runs Windows PowerShell and only works on Windows.", true);
            exited = true;
#endif
        }

        public override void Close()
        {
            StopShell();
            base.Close();
        }

        void OnDestroy() { StopShell(); }
        void OnApplicationQuit() { StopShell(); }

        // ================================================================== screen

        // Called on open and after every resize: rebuild the screen at the current size. The PowerShell
        // session and scrollback are untouched; lines simply re-wrap to the new width.
        protected override void BuildVisual()
        {
            titleText = BuildFrame(FrameColor, TitleColor);
            titleText.text = "Windows PowerShell";

            float screenTop = H * 0.5f - TitleH - 0.08f, screenBottom = -H * 0.5f + 0.16f;
            RuntimeModels.Box("Screen", Visual, new Vector3(0, (screenTop + screenBottom) * 0.5f, -0.08f),
                new Vector3(W - 0.24f, screenTop - screenBottom, 0.02f), RuntimeModels.Mat(ScreenColor, 0.55f, 0.35f));

            var font = FontLibrary.Mono(null);
            left = -W * 0.5f + 0.3f;
            top = screenTop - 0.14f;
            visibleRows = Mathf.FloorToInt((top - screenBottom - 0.08f) / RowH);
            rows = new TextMeshPro[visibleRows];
            for (int i = 0; i < visibleRows; i++)
            {
                var row = RuntimeModels.Text("Row " + i, Visual, new Vector3(left, top - RowH * (i + 0.5f), -0.1f), "", Em, TextColor, TextAlignmentOptions.Left);
                if (font != null) row.font = font;
                row.richText = false; // show output exactly as written
                rows[i] = row;
            }

            // Measure one character so we know how many columns fit (monospaced font).
            charW = rows[0].GetPreferredValues("MMMMMMMMMM").x / 10f;
            if (charW <= 0.001f || float.IsNaN(charW)) charW = Em * 0.55f;
            cols = Mathf.Max(20, Mathf.FloorToInt((W - 0.6f) / charW));

            var caretGo = RuntimeModels.Box("Caret", Visual, Vector3.zero, new Vector3(charW * 0.9f, RowH * 0.8f, 0.01f), RuntimeModels.Mat(new Color(0.85f, 0.88f, 0.95f), 0.5f, 0.6f));
            caretGo.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            BuildScrollBar(screenTop - 0.06f, screenBottom + 0.06f);
            caret = caretGo.transform;
            caretOn = false;
            dirty = true;
        }

        protected override void Update()
        {
            base.Update();
            DrainOutput();
            HandleKeyboard();

            bool blink = Mathf.FloorToInt(Time.unscaledTime / 0.53f) % 2 == 0;
            bool wantCaret = blink && IsFront && !PauseMenu.IsOpen;
            if (wantCaret != caretOn) { caretOn = wantCaret; dirty = true; }

            titleText.text = exited ? "Windows PowerShell (stopped)" : busy ? "Windows PowerShell (running...)" : "Windows PowerShell";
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

            // Logical lines to show: scrollback + whatever is being typed.
            var tail = new List<Line>();
            if (partialErr.Length > 0) tail.Add(new Line(partialErr.ToString(), true));
            if (exited) tail.Add(new Line("[PowerShell has stopped. Press Enter to start it again.]", true));
            else if (busy) tail.Add(new Line(partialOut.ToString() + input + lastComposition, false)); // typing into a running program
            else tail.Add(new Line(partialOut.ToString() + Prompt() + input + lastComposition, false));

            // Wrap from the bottom up, only as far as needed.
            int need = visibleRows + scroll;
            var visual = new List<Line>(need + 4);
            int caretLineEnd = -1;
            for (int i = tail.Count - 1; i >= 0 && visual.Count < need; i--)
            {
                bool isInputLine = i == tail.Count - 1 && !exited;
                int before = visual.Count;
                AddWrapped(visual, tail[i], need);
                if (isInputLine) caretLineEnd = before; // index (from bottom) of the input line's last row
            }
            for (int i = lines.Count - 1; i >= 0 && visual.Count < need; i--) AddWrapped(visual, lines[i], need);
            // All rows there are (counted, not built), for the scroll bar.
            totalRows = 0;
            foreach (var t in tail) totalRows += RowsOf(t.text);
            foreach (var l in lines) totalRows += RowsOf(l.text);
            // 'visual' is bottom-up; clamp scrolling to what exists.
            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, visual.Count - visibleRows));

            int count = Mathf.Min(visibleRows, visual.Count - scroll);
            int topIndex = scroll + count - 1; // bottom-up index of the first displayed row
            for (int r = 0; r < visibleRows; r++)
            {
                if (r < count)
                {
                    var line = visual[topIndex - r];
                    rows[r].text = line.text;
                    rows[r].color = line.error ? ErrorColor : TextColor;
                }
                else rows[r].text = "";
            }

            // Caret after the last character of the input line, when it's on screen.
            bool showCaret = caretOn && caretLineEnd >= 0 && scroll == 0;
            if (showCaret)
            {
                int row = topIndex - caretLineEnd;
                string last = visual[caretLineEnd].text;
                int col = Mathf.Min(last.Length, cols - 1);
                if (row < 0 || row >= visibleRows) showCaret = false;
                else caret.localPosition = new Vector3(left + charW * (col + 0.5f), top - RowH * (row + 0.5f), -0.095f);
            }
            caret.gameObject.SetActive(showCaret);
        }

        int RowsOf(string t) => t.Length <= cols ? 1 : (t.Length + cols - 1) / cols;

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

        // Adds a logical line to the bottom-up list as wrapped rows (last row first).
        void AddWrapped(List<Line> visual, Line line, int need)
        {
            string t = line.text;
            if (t.Length <= cols) { visual.Add(line); return; }
            int segments = (t.Length + cols - 1) / cols;
            for (int s = segments - 1; s >= 0 && visual.Count < need; s--)
            {
                int start = s * cols;
                visual.Add(new Line(t.Substring(start, Mathf.Min(cols, t.Length - start)), line.error));
            }
        }

        string Prompt() => "PS " + (cwd ?? Home) + "> ";

        void AddLine(string text, bool error)
        {
            lines.Add(new Line(text, error));
            if (lines.Count > MaxLines) lines.RemoveRange(0, lines.Count - MaxLines);
            dirty = true;
        }

        // ================================================================== keyboard

        void HandleKeyboard()
        {
            string typed = DesktopInput.ConsumeTypedText(); // always consume, so text doesn't pile up
            if (!IsFront || PauseMenu.IsOpen) return;
            DesktopInput.SetIme(true); // Chinese/Japanese input while the terminal has focus
            string composing = DesktopInput.CompositionString;
            if (composing != lastComposition) { lastComposition = composing; dirty = true; }

            if (DesktopInput.CtrlHeld)
            {
                if (DesktopInput.KeyDown(DesktopInput.Key3D.C)) Interrupt();
                else if (DesktopInput.KeyDown(DesktopInput.Key3D.V)) Paste();
                else if (DesktopInput.KeyDown(DesktopInput.Key3D.L)) { lines.Clear(); scroll = 0; dirty = true; }
                return; // ignore control characters typed with Ctrl
            }

            if (DesktopInput.KeyDown(DesktopInput.Key3D.Up)) RecallHistory(-1);
            if (DesktopInput.KeyDown(DesktopInput.Key3D.Down)) RecallHistory(1);
            if (DesktopInput.KeyDown(DesktopInput.Key3D.PageUp)) { scroll += visibleRows - 1; dirty = true; }
            if (DesktopInput.KeyDown(DesktopInput.Key3D.PageDown)) { scroll = Mathf.Max(0, scroll - (visibleRows - 1)); dirty = true; }

            if (string.IsNullOrEmpty(typed)) return;
            foreach (char c in typed)
            {
                if (c == '\b') { if (input.Length > 0) input = input.Substring(0, input.Length - 1); }
                else if (c == '\r' || c == '\n') Submit();
                else if (c == '\t') input += "    ";
                else if (c >= ' ') input += c;
            }
            scroll = 0;
            dirty = true;
        }

        void RecallHistory(int direction)
        {
            if (history.Count == 0) return;
            historyIndex = Mathf.Clamp(historyIndex + direction, 0, history.Count);
            input = historyIndex < history.Count ? history[historyIndex] : "";
            dirty = true;
        }

        void Paste()
        {
            string text = GUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(text)) return;
            var parts = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                input += parts[i];
                if (i < parts.Length - 1) Submit(); // each pasted line runs, like a console
            }
            scroll = 0;
            dirty = true;
        }

        void Submit()
        {
            string command = input;
            input = "";
            scroll = 0;

            if (exited)
            {
                AddLine("", false);
                StartShell(cwd ?? Home);
                return;
            }

            if (busy)
            {
                // A program is running: pass the line to it (e.g. answering Read-Host).
                AddLine(partialOut.ToString() + command, false);
                partialOut.Clear();
                Send(command);
                return;
            }

            AddLine(partialOut.ToString() + Prompt() + command, false);
            partialOut.Clear();
            if (command.Trim().Length > 0)
            {
                if (history.Count == 0 || history[history.Count - 1] != command) history.Add(command);
            }
            historyIndex = history.Count;

            string t = command.Trim();
            if (t.Equals("cls", StringComparison.OrdinalIgnoreCase) || t.Equals("clear", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("Clear-Host", StringComparison.OrdinalIgnoreCase))
            {
                lines.Clear(); // the hidden console can't clear our 3D screen, so do it here
                dirty = true;
                return;
            }

            Send(command);
            SendDoneMarker();
        }

        // ================================================================== PowerShell process

        void StartShell(string folder)
        {
            StopShell();
            generation++;
            partialOut.Clear();
            partialErr.Clear();
            exited = false;
            pendingCommands = 0;
            cwd = Directory.Exists(folder) ? folder : Home;

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoLogo -NoProfile -ExecutionPolicy Bypass -Command -",
                WorkingDirectory = cwd,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            try
            {
                process = Process.Start(psi);
            }
            catch (Exception e)
            {
                AddLine("Couldn't start PowerShell: " + e.Message, true);
                exited = true;
                busy = false;
                return;
            }

            stdin = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            StartReader(process.StandardOutput, false, generation);
            StartReader(process.StandardError, true, generation);

            // UTF-8 both ways (non-English text), and no progress bars (they need a real console).
            Send("[Console]::InputEncoding = [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false; " +
                 "$OutputEncoding = [Console]::OutputEncoding; $ProgressPreference = 'SilentlyContinue'");
            SendDoneMarker();
        }

        void StartReader(StreamReader reader, bool error, int gen)
        {
            var thread = new Thread(() =>
            {
                var buffer = new char[4096];
                try
                {
                    int n;
                    while ((n = reader.Read(buffer, 0, buffer.Length)) > 0)
                        incoming.Enqueue((gen, new string(buffer, 0, n), error));
                }
                catch (Exception) { /* pipe closed */ }
                incoming.Enqueue((gen, null, error)); // end of stream
            })
            {
                IsBackground = true,
                Name = error ? "PowerShell stderr" : "PowerShell stdout"
            };
            thread.Start();
        }

        // After each command, PowerShell prints our marker and the current folder: that's how we know
        // the command finished and what the prompt should say.
        void SendDoneMarker()
        {
            pendingCommands++;
            busy = true;
            Send("Write-Host ([char]1 + 'WDS:' + (Get-Location).ProviderPath)");
        }

        void Send(string line)
        {
            if (stdin == null || exited) return;
            try { stdin.WriteLine(line); }
            catch (Exception e)
            {
                AddLine("Couldn't send to PowerShell: " + e.Message, true);
            }
        }

        void DrainOutput()
        {
            while (incoming.TryDequeue(out var chunk))
            {
                if (chunk.gen != generation) continue;
                if (chunk.text == null)
                {
                    if (!chunk.error) OnShellExited();
                    continue;
                }
                Feed(chunk.text, chunk.error);
            }
        }

        void Feed(string text, bool error)
        {
            var partial = error ? partialErr : partialOut;
            foreach (char c in text)
            {
                if (c == '\n') CompleteLine(partial, error);
                else if (c == '\r') { }
                else if (c == '\t') partial.Append("    ");
                else partial.Append(c);
            }
            dirty = true;
        }

        void CompleteLine(StringBuilder partial, bool error)
        {
            string line = AnsiEscape.Replace(partial.ToString(), "");
            partial.Clear();

            int marker = error ? -1 : line.IndexOf(Marker, StringComparison.Ordinal);
            if (marker >= 0)
            {
                if (marker > 0) AddLine(line.Substring(0, marker), false); // output that didn't end with a newline
                cwd = line.Substring(marker + Marker.Length);
                pendingCommands = Mathf.Max(0, pendingCommands - 1);
                busy = pendingCommands > 0;
                return;
            }
            AddLine(line, error);
        }

        void OnShellExited()
        {
            if (exited) return;
            if (partialOut.Length > 0) CompleteLine(partialOut, false);
            if (partialErr.Length > 0) CompleteLine(partialErr, true);
            exited = true;
            busy = false;
            stdin = null;
            dirty = true;
        }

        // Ctrl+C: a redirected console can't receive a real Ctrl+C, so stop PowerShell (and anything it
        // started) and start a fresh one in the same folder.
        void Interrupt()
        {
            AddLine(partialOut.ToString() + (busy ? input : Prompt() + input) + "^C", false);
            partialOut.Clear();
            input = "";
            StartShell(cwd ?? Home);
        }

        void StopShell()
        {
            var p = process;
            process = null;
            stdin = null;
            if (p == null) return;
            try
            {
                if (!p.HasExited)
                {
                    // Kill the whole tree so commands like 'ping -t' stop too.
                    var kill = Process.Start(new ProcessStartInfo("taskkill.exe", "/PID " + p.Id + " /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    if (kill != null) kill.WaitForExit(2000);
                    if (!p.HasExited) p.Kill();
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Terminal] Couldn't stop PowerShell: " + e.Message);
            }
            finally
            {
                p.Dispose();
            }
        }
    }
}
