using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// Searches file and folder names under your personal folders on a background thread.
    /// Every word in the query must appear in the name; a word like "*.pdf" matches the ending.
    /// Results are collected in a queue that the window drains on the main thread.
    /// </summary>
    public sealed class FileSearch
    {
        public const int MaxResults = 500;
        const int MaxDepth = 14;

        static readonly HashSet<string> SkipFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node_modules", ".git", ".svn", ".hg", "AppData", "$RECYCLE.BIN", "__pycache__", ".vs", ".idea",
            "Library", "Temp", "obj", ".gradle", ".m2", ".nuget", ".cache", "site-packages", "venv", ".venv"
        };

        public string Query { get; }
        public bool Done => done;
        public int Found => found;
        public int Scanned => scanned;
        public bool HitLimit => found >= MaxResults;

        readonly string[] terms;
        readonly ConcurrentQueue<string> results = new ConcurrentQueue<string>();
        volatile bool done, cancelled;
        int found, scanned;

        public FileSearch(string query)
        {
            Query = query;
            terms = query.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var thread = new Thread(Run) { IsBackground = true, Name = "File search", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        public void Cancel() { cancelled = true; }

        public bool TryTake(out string path) => results.TryDequeue(out path);

        /// <summary>The folders searched: Desktop, Documents, Downloads, Pictures, Music, Videos and OneDrive.</summary>
        public static List<string> Roots()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidates = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.Combine(home, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Environment.GetEnvironmentVariable("OneDrive")
            };
            var roots = new List<string>();
            foreach (var c in candidates)
            {
                if (string.IsNullOrEmpty(c) || !Directory.Exists(c)) continue;
                string full = Path.GetFullPath(c).TrimEnd('\\', '/');
                if (!roots.Exists(r => string.Equals(r, full, StringComparison.OrdinalIgnoreCase))) roots.Add(full);
            }
            return roots;
        }

        void Run()
        {
            try
            {
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var queue = new Queue<(string dir, int depth)>();
                foreach (var root in Roots()) queue.Enqueue((root, 0));

                while (queue.Count > 0 && !cancelled && found < MaxResults)
                {
                    var (dir, depth) = queue.Dequeue();
                    if (!visited.Add(dir)) continue; // e.g. Documents inside OneDrive

                    IEnumerable<FileSystemInfo> items;
                    try { items = new DirectoryInfo(dir).EnumerateFileSystemInfos(); }
                    catch (Exception) { continue; }

                    try
                    {
                        foreach (var info in items)
                        {
                            if (cancelled || found >= MaxResults) break;
                            Interlocked.Increment(ref scanned);
                            var attrs = info.Attributes;
                            if ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;

                            if (Matches(info.Name))
                            {
                                results.Enqueue(info.FullName);
                                Interlocked.Increment(ref found);
                            }

                            bool isDir = (attrs & FileAttributes.Directory) != 0;
                            bool isLink = (attrs & FileAttributes.ReparsePoint) != 0;
                            if (isDir && !isLink && depth < MaxDepth && !SkipFolders.Contains(info.Name))
                                queue.Enqueue((info.FullName, depth + 1));
                        }
                    }
                    catch (Exception) { /* folder became unreadable while listing */ }
                }
            }
            finally
            {
                done = true;
            }
        }

        bool Matches(string name)
        {
            if (terms.Length == 0) return false;
            string lower = name.ToLowerInvariant();
            foreach (var t in terms)
            {
                if (t.StartsWith("*.") && t.Length > 2)
                {
                    if (!lower.EndsWith(t.Substring(1), StringComparison.Ordinal)) return false;
                }
                else if (lower.IndexOf(t.Replace("*", ""), StringComparison.Ordinal) < 0) return false;
            }
            return true;
        }
    }
}
