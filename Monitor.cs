using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
#if CROSS
using System.Text.Json;
#else
using System.Web.Script.Serialization;
#endif

namespace Kepit
{
    public enum Mood { Idle, Sleep, Thinking, Typing, Hammer, Search, NeedsYou, Done, Drag, Poke, Walk }

    /// Read-only watcher over Claude Code's local session logs. Only the event kind,
    /// tool name and time are used; nothing is stored or sent anywhere.
    public class Monitor
    {
        class Track { public long Length = -1; public Mood Mood = Mood.Idle; public DateTime At = DateTime.MinValue, Cheer = DateTime.MinValue; public bool Side; }

        readonly string root;
        readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>();
        readonly object gate = new object();
        Mood mood = Mood.Idle;
        DateTime lastActivity = DateTime.UtcNow;
        Thread thread;

        public Monitor(string root) { this.root = root; }

        public static string DefaultRoot()
        {
            string cfg = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrEmpty(cfg))
                cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Path.Combine(cfg, "projects");
        }

        public Mood Current { get { lock (gate) return mood; } }

        public void Start()
        {
            thread = new Thread(delegate()
            {
                while (true)
                {
                    try { Scan(DateTime.UtcNow); } catch (Exception) { /* a log vanished or is locked: retry next pass */ }
                    Thread.Sleep(1000);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        public Mood Scan(DateTime now)
        {
            HashSet<string> seen = new HashSet<string>();
            if (Directory.Exists(root))
            {
                List<FileInfo> logs = new List<FileInfo>(); FindLogs(new DirectoryInfo(root), logs);
                foreach (FileInfo fi in logs)
                {
                    if (now - fi.LastWriteTimeUtc > TimeSpan.FromMinutes(40)) continue;
                    seen.Add(fi.FullName);
                    Track t;
                    if (!tracks.TryGetValue(fi.FullName, out t)) { t = new Track(); tracks[fi.FullName] = t; }
                    try
                    {
                        if (t.Length == fi.Length) continue;
                        DateTime before = t.At;
                        ReadTail(fi, t); t.Length = fi.Length;
                        if (t.Mood == Mood.Done && !t.Side && t.At != before && (now - t.At).TotalSeconds < 10) t.Cheer = now;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            // Forget logs that are old or deleted, so they can't hold a mood.
            foreach (string gone in new List<string>(tracks.Keys)) if (!seen.Contains(gone)) tracks.Remove(gone);

            Mood best = Mood.Idle; int bestRank = 0; DateTime bestAt = DateTime.MinValue, newest = DateTime.MinValue;
            foreach (Track t in tracks.Values)
            {
                if (t.At > newest) newest = t.At;
                Mood m = Effective(t, now);
                int rank = m == Mood.NeedsYou ? 3 : m == Mood.Idle ? 0 : m == Mood.Done ? 1 : 2;
                if (rank > bestRank || (rank == bestRank && t.At > bestAt)) { best = m; bestRank = rank; bestAt = t.At; }
            }
            // One session finished while another works: celebrate for 3 seconds, then back to work.
            if (bestRank == 2)
                foreach (Track t in tracks.Values)
                    if (t.Mood == Mood.Done && (now - t.Cheer).TotalSeconds < 3) best = Mood.Done;
            lock (gate)
            {
                if (newest > lastActivity) lastActivity = newest;
                if (best != Mood.Idle) lastActivity = now;
                mood = best == Mood.Idle && now - lastActivity > TimeSpan.FromMinutes(5) ? Mood.Sleep : best;
                return mood;
            }
        }

        /// Collects logs one folder at a time, so a folder that can't be opened doesn't hide the rest.
        static void FindLogs(DirectoryInfo dir, List<FileInfo> found)
        {
            try
            {
                found.AddRange(dir.GetFiles("*.jsonl"));
                foreach (DirectoryInfo d in dir.GetDirectories()) FindLogs(d, found);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static Mood Effective(Track t, DateTime now)
        {
            double age = (now - t.At).TotalSeconds;
            switch (t.Mood)
            {
                case Mood.Done: return !t.Side && age < 10 ? Mood.Done : Mood.Idle;
                case Mood.NeedsYou: return age < 1800 ? Mood.NeedsYou : Mood.Idle;
                case Mood.Thinking: return age < 300 ? Mood.Thinking : Mood.Idle;
                // File edits are near-instant, so a long-pending one is most likely an approval prompt.
                case Mood.Typing: return age < 25 ? Mood.Typing : age < 1800 ? Mood.NeedsYou : Mood.Idle;
                case Mood.Hammer:
                case Mood.Search: return age < 900 ? t.Mood : Mood.Idle;
            }
            return Mood.Idle;
        }

        static void ReadTail(FileInfo fi, Track t)
        {
            foreach (int size in new int[] { 128 * 1024, 4 * 1024 * 1024 })
            {
                string text; bool whole;
                using (FileStream fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - size);
                    whole = start == 0;
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] buf = new byte[fs.Length - start];
                    int n = 0, r;
                    while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                    text = Encoding.UTF8.GetString(buf, 0, n);
                }
                string[] lines = text.Split('\n');
                for (int i = lines.Length - 1; i >= (whole ? 0 : 1); i--)
                    if (Classify(lines[i], t)) { if (fi.FullName.Contains(Path.DirectorySeparatorChar + "subagents" + Path.DirectorySeparatorChar)) t.Side = true; return; }
                if (whole) return;
            }
        }

        static object Get(IDictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }

#if CROSS
        static object Parse(string line) { using (JsonDocument d = JsonDocument.Parse(line)) return Plain(d.RootElement); }
        static object Plain(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    foreach (JsonProperty p in e.EnumerateObject()) d[p.Name] = Plain(p.Value);
                    return d;
                case JsonValueKind.Array:
                    List<object> l = new List<object>(); foreach (JsonElement x in e.EnumerateArray()) l.Add(Plain(x));
                    return l.ToArray();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
            }
            return null; // numbers are never used
        }
#else
        static object Parse(string line)
        {
            JavaScriptSerializer js = new JavaScriptSerializer(); js.MaxJsonLength = int.MaxValue;
            return js.DeserializeObject(line);
        }
#endif

        static bool Classify(string line, Track t)
        {
            if (line.IndexOf("\"type\":\"assistant\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) < 0) return false;
            IDictionary<string, object> o;
            try
            {
                o = Parse(line) as IDictionary<string, object>;
            }
            catch (Exception) { return false; } // half-written line
            string type = Get(o, "type") as string;
            if (type != "assistant" && type != "user") return false;
            if (true.Equals(Get(o, "isMeta"))) return false;
            DateTime at;
            if (!DateTime.TryParse(Get(o, "timestamp") as string, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out at)) return false;

            IDictionary<string, object> msg = Get(o, "message") as IDictionary<string, object>;
            object content = Get(msg, "content");
            string kind = "text", name = "", body = content as string ?? "";
            IEnumerable blocks = content as object[];
            if (blocks != null)
                foreach (object b in blocks)
                {
                    IDictionary<string, object> d = b as IDictionary<string, object>;
                    kind = Get(d, "type") as string ?? "";
                    if (kind == "tool_use") name = Get(d, "name") as string ?? "";
                    if (kind == "text") body = Get(d, "text") as string ?? "";
                }

            Mood m;
            if (type == "user")
                m = body.StartsWith("[Request interrupted") || body.StartsWith("<local-command") || body.StartsWith("<command-") ? Mood.Idle : Mood.Thinking;
            else if (kind == "tool_use") m = ForTool(name);
            else if (kind == "text")
            {
                string stop = Get(msg, "stop_reason") as string;
                m = stop == null || stop == "tool_use" ? Mood.Thinking : Mood.Done;
            }
            else m = Mood.Thinking;
            t.Mood = m; t.At = at; t.Side = true.Equals(Get(o, "isSidechain"));
            return true;
        }

        static Mood ForTool(string n)
        {
            switch (n)
            {
                case "AskUserQuestion": case "ExitPlanMode": return Mood.NeedsYou;
                case "Edit": case "Write": case "NotebookEdit": case "MultiEdit": return Mood.Typing;
                case "Read": case "Grep": case "Glob": case "WebSearch": case "WebFetch": case "ToolSearch": return Mood.Search;
            }
            string l = n.ToLowerInvariant();
            if (l.Contains("search") || l.Contains("read") || l.Contains("list") || l.Contains("fetch")) return Mood.Search;
            return Mood.Hammer;
        }
    }
}
