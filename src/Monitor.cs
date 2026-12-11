using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace LeigodGuardian
{
    [DataContract]
    internal sealed class Game
    {
        [DataMember] public string Name;
        [DataMember] public string Image;

        public override string ToString()
        {
            return String.IsNullOrEmpty(Image) ? Name + ".exe" : Name + ".exe  ·  " + Path.GetDirectoryName(Image);
        }
    }

    [DataContract]
    internal sealed class Settings
    {
        [DataMember] public bool Automatic;
        [DataMember] public bool StartWithWindows;
        [DataMember] public bool UseOcr = true;
        [DataMember] public bool UseOfficialWebsite;
        [DataMember] public int DelaySeconds = 30;
        [DataMember] public List<Game> Games = new List<Game>();

        [OnDeserializing]
        void SetDefaults(StreamingContext context)
        {
            UseOcr = true;
            DelaySeconds = 30;
        }

        internal static Settings Load(string file)
        {
            if (!File.Exists(file)) return new Settings();
            using (var input = new StreamReader(file, Encoding.UTF8, true))
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(input.ReadToEnd())))
            {
                var settings = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(stream);
                if (settings == null) throw new SerializationException();
                settings.DelaySeconds = Math.Max(1, Math.Min(600, settings.DelaySeconds == 0 ? 30 : settings.DelaySeconds));
                settings.Games = (settings.Games ?? new List<Game>())
                    .Where(game => game != null && !String.IsNullOrWhiteSpace(game.Name)
                        && game.Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0).ToList();
                return settings;
            }
        }

        internal void Write(string file)
        {
            string pending = file + ".tmp";
            using (var output = File.Create(pending))
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(output, new UTF8Encoding(false), false, true, "  "))
                {
                    new DataContractJsonSerializer(typeof(Settings)).WriteObject(writer, this);
                    writer.Flush();
                    output.Flush(true);
                }
            }
            if (File.Exists(file)) File.Replace(pending, file, null);
            else File.Move(pending, file);
        }
    }

    internal sealed class ProcessSnapshot
    {
        internal sealed class Entry
        {
            internal readonly int Id;
            internal readonly string Name;
            internal Entry(int id, string name) { Id = id; Name = name; }
        }

        internal static readonly int Session = Process.GetCurrentProcess().SessionId;

        internal static List<Entry> Capture()
        {
            var entries = new List<Entry>();
            foreach (Process p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        if (p.SessionId == Session) entries.Add(new Entry(p.Id, p.ProcessName));
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            return entries;
        }

        internal static string[] Active(IEnumerable<Game> games, List<Entry> processes)
        {
            var found = new List<string>();
            foreach (Game game in games)
            {
                foreach (Entry process in processes)
                {
                    if (!String.Equals(process.Name, game.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    string path = String.IsNullOrEmpty(game.Image) ? "" : Native.ImagePath(process.Id);
                    // If Windows will not disclose the image path, an exact name is enough to defer pausing.
                    if (path.Length == 0 || path.Equals(game.Image, StringComparison.OrdinalIgnoreCase))
                    {
                        found.Add(game.Name);
                        break;
                    }
                }
            }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        static readonly HashSet<string> KnownGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "cs2", "dota2", "hl2", "pubg", "tslgame", "League of Legends", "VALORANT-Win64-Shipping",
            "FortniteClient-Win64-Shipping", "Overwatch", "r5apex", "GTA5", "GTA5_Enhanced", "RDR2",
            "eldenring", "BlackMythWukong", "b1-Win64-Shipping", "Minecraft.Windows",
            "YuanShen", "GenshinImpact", "StarRail", "ZenlessZoneZero", "Wuthering Waves",
            "Client-Win64-Shipping", "MonsterHunterWilds", "MonsterHunterWorld", "Warframe.x64",
            "ffxiv_dx11", "Wow", "DeltaForceClient-Win64-Shipping", "RainbowSix", "cod", "EscapeFromTarkov"
        };

        internal static bool GameCandidate(string name, string path)
        {
            if (name.IndexOf("launcher", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("crash", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("anticheat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("webhelper", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.Equals("UnityCrashHandler64", StringComparison.OrdinalIgnoreCase)) return false;
            return KnownGames.Contains(name) || path.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf(@"\XboxGames\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf(@"\Epic Games\", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal enum MonitorEvent { None, Armed, Countdown, Cancelled, Due, Expired }

    internal sealed class GameMonitor
    {
        bool armed;
        TimeSpan? due;
        internal TimeSpan? Deadline { get { return due; } }
        internal bool HasGameSession { get { return armed; } }

        internal void Reset() { armed = false; due = null; }

        internal MonitorEvent Tick(TimeSpan now, bool anyGame, bool enabled, int delay, bool canDispatch = true)
        {
            if (!enabled) { Reset(); return MonitorEvent.None; }
            if (anyGame)
            {
                bool cancelled = due.HasValue;
                bool started = !armed;
                armed = true;
                due = null;
                return cancelled ? MonitorEvent.Cancelled : (started ? MonitorEvent.Armed : MonitorEvent.None);
            }
            if (!armed) return MonitorEvent.None;
            if (!due.HasValue)
            {
                due = now.Add(TimeSpan.FromSeconds(delay));
                return MonitorEvent.Countdown;
            }
            TimeSpan overdue = now - due.Value;
            if (overdue >= TimeSpan.FromSeconds(30))
            {
                Reset();
                return MonitorEvent.Expired;
            }
            if (overdue < TimeSpan.Zero || !canDispatch) return MonitorEvent.None;
            Reset();
            return MonitorEvent.Due;
        }
    }

    internal sealed class ActivityLog
    {
        readonly string path;
        internal ActivityLog(string directory) { path = Path.Combine(directory, "guardian.log"); }

        internal string Add(string message)
        {
            string line = DateTime.Now.ToString("MM-dd HH:mm:ss") + "  " + message;
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length >= 512 * 1024)
                {
                    string old = path + ".1";
                    if (File.Exists(old)) File.Replace(path, old, null);
                    else File.Move(path, old);
                }
                File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return line;
        }

        internal IEnumerable<string> Recent()
        {
            if (!File.Exists(path)) return new string[0];
            try { return File.ReadAllLines(path).Reverse().Take(120).Reverse().ToArray(); }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
    }

    internal enum DurationState { NotRunning, Hidden, LoggedOut, Running, Paused, Unknown, CloseDialog, PauseDialog, WebsiteOffscreen }

    internal sealed class DurationReading
    {
        internal readonly DurationState State;
        internal readonly string Detail;
        internal readonly bool Verified;
        internal readonly IntPtr Handle;
        internal readonly int Pid;
        internal readonly System.Windows.Automation.AutomationElement Action;
        internal readonly System.Windows.Automation.AutomationElement Document;
        internal readonly int[] DocumentRuntimeId;

        internal DurationReading(DurationState state, string detail, bool verified = false, IntPtr handle = default(IntPtr),
            int pid = 0, System.Windows.Automation.AutomationElement action = null,
            System.Windows.Automation.AutomationElement document = null, int[] documentRuntimeId = null)
        {
            State = state; Detail = detail; Verified = verified; Handle = handle; Pid = pid; Action = action; Document = document;
            DocumentRuntimeId = document != null ? document.GetRuntimeId() : documentRuntimeId;
        }

        internal bool SameWindow(DurationReading other)
        {
            if (other == null || Handle == IntPtr.Zero || Handle != other.Handle || Pid != other.Pid) return false;
            if (DocumentRuntimeId != null || other.DocumentRuntimeId != null)
                return DocumentRuntimeId != null && DocumentRuntimeId.Length > 0 &&
                    other.DocumentRuntimeId != null && DocumentRuntimeId.SequenceEqual(other.DocumentRuntimeId);
            return Document == null && other.Document == null;
        }
    }

    internal enum InvokeResult { Sent, Refused, Retryable, Uncertain }
    internal enum PauseResultCode { Success, AlreadyPaused, Cancelled, Unsafe, Unverified, Failed }

    internal sealed class PauseResult
    {
        internal readonly PauseResultCode Code;
        internal readonly string Message;
        internal readonly DurationReading Reading;
        internal PauseResult(PauseResultCode code, string message, DurationReading reading)
        { Code = code; Message = message; Reading = reading; }
    }

    internal interface IDurationClient
    {
        DurationReading Read(bool allowOcr);
        InvokeResult Invoke(DurationReading expected, Func<bool> permitted);
    }

    internal sealed class PauseOperation
    {
        readonly IDurationClient client;
        readonly Action<int> wait;
        internal PauseOperation(IDurationClient client, Action<int> wait = null)
        { this.client = client; this.wait = wait ?? Thread.Sleep; }

        internal PauseResult Run(Func<bool> permitted, bool ocr, bool recheckHiddenWindow = false,
            DurationReading expectedWindow = null)
        {
            if (!permitted()) return new PauseResult(PauseResultCode.Cancelled, "暂停已取消", null);
            var before = client.Read(ocr);
            if (expectedWindow != null && !expectedWindow.SameWindow(before))
                return new PauseResult(PauseResultCode.Unsafe, expectedWindow.DocumentRuntimeId == null ?
                    "等待期间雷神窗口已变化，本次暂停取消" : "等待期间雷神窗口或会员页已变化，本次暂停取消", before);
            if (recheckHiddenWindow && before.State == DurationState.Hidden && before.Handle != IntPtr.Zero && before.Pid > 0)
            {
                var hidden = before;
                for (int attempt = 0; attempt < 2 && before.State == DurationState.Hidden; attempt++)
                {
                    wait(4000);
                    if (!permitted())
                        return new PauseResult(PauseResultCode.Cancelled, "等待雷神窗口期间检测到游戏或设置变化", null);
                    before = client.Read(ocr);
                    if (!hidden.SameWindow(before))
                        return new PauseResult(PauseResultCode.Unsafe, "等待期间雷神窗口已变化，本次暂停取消", before);
                }
            }
            if (before.State == DurationState.Paused && before.Verified)
            {
                wait(250);
                var confirm = client.Read(false);
                if (confirm.State == DurationState.Paused && confirm.Verified && before.SameWindow(confirm))
                    return new PauseResult(PauseResultCode.AlreadyPaused, "确认雷神已暂停", confirm);
                return new PauseResult(PauseResultCode.Unsafe, "已暂停状态复读不一致，暂停操作已停止", confirm);
            }
            if (before.State != DurationState.Running || !before.Verified)
                return new PauseResult(PauseResultCode.Unsafe, before.Detail, before);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                wait(250);
                var fresh = client.Read(false);
                if (fresh.State != DurationState.Running || !fresh.Verified || !before.SameWindow(fresh))
                    return new PauseResult(PauseResultCode.Unsafe, "暂停前状态变化，暂停操作已停止", fresh);
                if (!permitted()) return new PauseResult(PauseResultCode.Cancelled, "暂停等待期间检测到游戏或设置变化", fresh);
                InvokeResult invocation = client.Invoke(fresh, permitted);
                if (invocation == InvokeResult.Retryable) continue;
                if (invocation == InvokeResult.Refused)
                    return new PauseResult(PauseResultCode.Unsafe, "暂停按钮身份变化或当前无法调用", fresh);
                // Once an invocation may have reached the client, never send the header action again.
                DurationReading last = fresh;
                int pausedReadings = 0;
                bool confirmedDialog = false;
                for (int poll = 0; poll < 7; poll++)
                {
                    wait(poll == 0 ? 450 : 850);
                    last = client.Read(false);
                    if (!before.SameWindow(last)) break;
                    if (!confirmedDialog && last.State == DurationState.PauseDialog && last.Verified && permitted())
                    {
                        confirmedDialog = true;
                        client.Invoke(last, permitted);
                    }
                    pausedReadings = last.State == DurationState.Paused && last.Verified ? pausedReadings + 1 : 0;
                    if (pausedReadings >= 2)
                        return new PauseResult(PauseResultCode.Success, "暂停成功，雷神显示已暂停", last);
                }
                return new PauseResult(PauseResultCode.Unverified, "已尝试暂停，雷神未连续确认已暂停，请在客户端核对", last);
            }
            return new PauseResult(PauseResultCode.Failed, "暂停控件暂不可用，两次检查均未发送操作", before);
        }
    }
}
