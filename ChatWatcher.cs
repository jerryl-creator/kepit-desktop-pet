using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace Kepit
{
    /// Notices when Claude chat is replying by looking for its Stop button through Windows accessibility.
    /// Looks only at the Claude app and browser windows titled "Claude", and only at button names and the
    /// page address. Message text is never read, and nothing is stored or sent.
    public class ChatWatcher
    {
        static readonly Regex Stop = new Regex(@"^stop( (response|responding|generating|streaming|claude))?$", RegexOptions.IgnoreCase);
        static readonly Regex Page = new Regex(@"^(https://)?claude\.ai(/|$)", RegexOptions.IgnoreCase);
        static readonly Regex CodeTab = new Regex(@"claude\.ai/(epitaxy|code)", RegexOptions.IgnoreCase); // covered by Monitor

        readonly object gate = new object();
        bool replying; int misses; string url = ""; DateTime doneAt = DateTime.MinValue;
        public volatile bool Enabled = true;

        public Mood Current(DateTime now)
        {
            lock (gate)
            {
                if (!Enabled) return Mood.Idle;
                return replying ? Mood.Thinking : (now - doneAt).TotalSeconds < 10 ? Mood.Done : Mood.Idle;
            }
        }

        public void Start()
        {
            Thread t = new Thread(delegate()
            {
                while (true)
                {
                    string page = ""; bool seen = false;
                    if (Enabled) try { seen = Look(false, out page); } catch (Exception) { /* window closed mid-look: try again next pass */ }
                    Update(seen, page, DateTime.UtcNow);
                    Thread.Sleep(1000);
                }
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
        }

        /// Two misses in a row end a reply. It counts as finished only if the same chat is still
        /// showing; switching to another chat or closing the window is not "done".
        public void Update(bool seen, string page, DateTime now)
        {
            lock (gate)
            {
                if (seen) { replying = true; misses = 0; url = page; return; }
                if (!replying || ++misses < 2) return;
                replying = false; misses = 0;
                if (page != "" && page == url) doneAt = now;
            }
        }

        /// True if a Stop button is showing on a Claude page; page is that page's address.
        public static bool Look(bool includeCodeTab, out string page)
        {
            page = "";
            Condition docs = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
            Condition buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1")))
            {
                string name;
                try { using (Process p = Process.GetProcessById(w.Current.ProcessId)) name = p.ProcessName.ToLowerInvariant(); } catch (Exception) { continue; }
                bool browser = name == "chrome" || name == "msedge" || name == "brave";
                if (name != "claude" && !(browser && w.Current.Name.IndexOf("Claude", StringComparison.Ordinal) >= 0)) continue;
                foreach (AutomationElement d in w.FindAll(TreeScope.Descendants, docs))
                {
                    object v; if (!d.TryGetCurrentPattern(ValuePattern.Pattern, out v)) continue;
                    string u = ((ValuePattern)v).Current.Value ?? "";
                    if (!Page.IsMatch(u) || (!includeCodeTab && CodeTab.IsMatch(u))) continue;
                    if (page == "") page = u;
                    foreach (AutomationElement b in d.FindAll(TreeScope.Descendants, buttons))
                        if (Stop.IsMatch(b.Current.Name ?? "")) { page = u; return true; }
                }
            }
            return false;
        }

        /// Rule checks for --chattest, plus one real look (Code tab included) at whatever is open now.
        public static string SelfTest()
        {
            DateTime t = DateTime.UtcNow; string r = "";
            ChatWatcher c = new ChatWatcher(); r += Check("nothing open", c, t, Mood.Idle);
            c.Update(true, "new", t); r += Check("reply starts", c, t, Mood.Thinking);
            c.Update(true, "chat/a", t); c.Update(false, "chat/a", t); r += Check("one missed look", c, t, Mood.Thinking);
            c.Update(false, "chat/a", t); r += Check("reply finished", c, t, Mood.Done); r += Check("11s later", c, t.AddSeconds(11), Mood.Idle);
            c = new ChatWatcher(); c.Update(true, "chat/a", t); c.Update(false, "chat/b", t); c.Update(false, "chat/b", t); r += Check("switched chat", c, t, Mood.Idle);
            c = new ChatWatcher(); c.Update(true, "chat/a", t); c.Update(false, "", t); c.Update(false, "", t); r += Check("window closed", c, t, Mood.Idle);
            c = new ChatWatcher(); c.Update(true, "chat/a", t); c.Enabled = false; r += Check("turned off", c, t, Mood.Idle);
            string p; bool seen = Look(true, out p); if (!seen) { Thread.Sleep(1500); seen = Look(true, out p); }
            Stopwatch s = Stopwatch.StartNew(); string q; bool chat = Look(false, out q);
            return r + "real look: Stop button seen=" + seen + ", with Code tab skipped=" + chat + ", " + s.ElapsedMilliseconds + "ms";
        }
        static string Check(string n, ChatWatcher c, DateTime t, Mood want) { Mood got = c.Current(t); return (got == want ? "ok   " : "FAIL ") + n + ": " + got + "\r\n"; }
    }
}