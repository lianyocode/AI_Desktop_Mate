using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    [Serializable]
    public class ChatMessage
    {
        public string role;    // "user" or "assistant"
        public string content;
        /// <summary>Pictures for vision models, as base64 (JPEG or PNG). Empty for plain text.</summary>
        public List<string> images = new List<string>();
    }

    public enum ChatEventKind { Models, Token, Done, Error }

    /// <summary>Optional settings for one chat request. Leave a field at its default to use the model's own.</summary>
    public class ChatOptions
    {
        /// <summary>null = the model's default; false = answer without reasoning first; true = reason first.</summary>
        public bool? think;
        /// <summary>Most tokens to generate (reasoning included); 0 = no limit.</summary>
        public int maxTokens;
        /// <summary>Sampling temperature; negative = the model's default.</summary>
        public float temperature = -1f;
        /// <summary>Top-p (nucleus) sampling; negative = the model's default.</summary>
        public float topP = -1f;
    }

    public struct ChatEvent
    {
        public ChatEventKind kind;
        public int request;
        public string text;
        public List<string> models;
    }

    /// <summary>
    /// Talks to a local Ollama server (http://127.0.0.1:11434) with .NET's HttpClient on background
    /// threads: lists installed models and streams chat replies token by token. Results are put in a
    /// queue that the chat window reads on the main thread.
    /// </summary>
    public static class OllamaClient
    {
        public static string BaseUrl = "http://127.0.0.1:11434";

        // Ollama is on this computer, so connect to it directly: never through a system proxy (e.g. Clash's
        // "System Proxy"), which Unity's .NET may otherwise use even for 127.0.0.1 and which can stall streaming.
        // (UseProxy = false is enough. Don't also set Proxy: Unity's Mono throws if Proxy is set while UseProxy is off.)
        static readonly HttpClient http = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        [Serializable] class ChatRequest { public string model; public List<ChatMessage> messages; public bool stream = true; }
        [Serializable] class ChatChunk { public ChatMessage message; public bool done; public string error; }
        [Serializable] class TagsResponse { public List<ModelInfo> models; }
        [Serializable] class ModelInfo { public string name; }

        /// <summary>Fetches the installed models (GET /api/tags).</summary>
        public static void ListModels(ConcurrentQueue<ChatEvent> output)
        {
            Task.Run(async () =>
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6)))
                    using (var response = await http.GetAsync(BaseUrl + "/api/tags", cts.Token))
                    {
                        string json = await response.Content.ReadAsStringAsync();
                        var tags = JsonUtility.FromJson<TagsResponse>(json);
                        var names = new List<string>();
                        if (tags != null && tags.models != null)
                            foreach (var m in tags.models) if (!string.IsNullOrEmpty(m.name)) names.Add(m.name);
                        names.Sort(StringComparer.OrdinalIgnoreCase);
                        output.Enqueue(new ChatEvent { kind = ChatEventKind.Models, models = names });
                    }
                }
                catch (Exception e)
                {
                    output.Enqueue(new ChatEvent { kind = ChatEventKind.Error, text = Unreachable(e) });
                }
            });
        }

        /// <summary>Starts streaming a reply (POST /api/chat). Cancel the returned token to stop.</summary>
        public static CancellationTokenSource StreamChat(string model, List<ChatMessage> history, int request, ConcurrentQueue<ChatEvent> output,
            ChatOptions options = null)
        {
            var cts = new CancellationTokenSource();
            string body = AddOptions(JsonUtility.ToJson(new ChatRequest { model = model, messages = history, stream = true }), options);

            Task.Run(async () =>
            {
                try
                {
                    using (var message = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/chat"))
                    {
                        message.Content = new StringContent(body, Encoding.UTF8, "application/json");
                        using (var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                        {
                            if (!response.IsSuccessStatusCode)
                            {
                                string err = await response.Content.ReadAsStringAsync();
                                output.Enqueue(new ChatEvent { kind = ChatEventKind.Error, request = request, text = ErrorText(err, (int)response.StatusCode) });
                                return;
                            }

                            using (var stream = await response.Content.ReadAsStreamAsync())
                            using (var reader = new StreamReader(stream, Encoding.UTF8))
                            using (cts.Token.Register(() => { try { stream.Dispose(); } catch (Exception) { } }))
                            {
                                string line;
                                while ((line = await reader.ReadLineAsync()) != null)
                                {
                                    if (cts.IsCancellationRequested) break;
                                    if (line.Length == 0) continue;
                                    var chunk = JsonUtility.FromJson<ChatChunk>(line);
                                    if (chunk == null) continue;
                                    if (!string.IsNullOrEmpty(chunk.error))
                                    {
                                        output.Enqueue(new ChatEvent { kind = ChatEventKind.Error, request = request, text = chunk.error });
                                        return;
                                    }
                                    if (chunk.message != null && !string.IsNullOrEmpty(chunk.message.content))
                                        output.Enqueue(new ChatEvent { kind = ChatEventKind.Token, request = request, text = chunk.message.content });
                                    if (chunk.done) break;
                                }
                            }
                        }
                    }
                    output.Enqueue(new ChatEvent { kind = ChatEventKind.Done, request = request, text = cts.IsCancellationRequested ? "stopped" : null });
                }
                catch (Exception e)
                {
                    if (cts.IsCancellationRequested) output.Enqueue(new ChatEvent { kind = ChatEventKind.Done, request = request, text = "stopped" });
                    else output.Enqueue(new ChatEvent { kind = ChatEventKind.Error, request = request, text = Unreachable(e) });
                }
            });
            return cts;
        }

        // Adds "think" and "options" to the request JSON, only for the fields that are set (JsonUtility can't
        // leave fields out, and sending them unset would override the model's own settings).
        static string AddOptions(string json, ChatOptions o)
        {
            if (o == null) return json;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var extra = new List<string>();
            if (o.think.HasValue) extra.Add("\"think\":" + (o.think.Value ? "true" : "false"));
            var opts = new List<string>();
            if (o.maxTokens > 0) opts.Add("\"num_predict\":" + o.maxTokens.ToString(inv));
            if (o.temperature >= 0f) opts.Add("\"temperature\":" + o.temperature.ToString("0.###", inv));
            if (o.topP >= 0f) opts.Add("\"top_p\":" + o.topP.ToString("0.###", inv));
            if (opts.Count > 0) extra.Add("\"options\":{" + string.Join(",", opts) + "}");
            if (extra.Count == 0) return json;
            int close = json.LastIndexOf('}');
            return json.Substring(0, close) + "," + string.Join(",", extra) + json.Substring(close);
        }

        static string ErrorText(string body, int status)
        {
            try
            {
                var chunk = JsonUtility.FromJson<ChatChunk>(body);
                if (chunk != null && !string.IsNullOrEmpty(chunk.error)) return chunk.error;
            }
            catch (Exception) { }
            return "Ollama returned HTTP " + status + ".";
        }

        static string Unreachable(Exception e)
        {
            var inner = e;
            while (inner.InnerException != null) inner = inner.InnerException;
            if (e is HttpRequestException || inner is System.Net.Sockets.SocketException || e is TaskCanceledException)
                return "Can't reach Ollama at " + BaseUrl + ". Start Ollama (or run 'ollama serve' in the terminal) and try again.";
            return "Ollama error: " + inner.Message;
        }
    }
}
