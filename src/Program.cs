using Microsoft.Win32;
using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyTitle("LeigodGuardian")]
[assembly: System.Reflection.AssemblyProduct("雷神时长守护")]
[assembly: System.Reflection.AssemblyVersion("1.0.14.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.14.0")]

namespace LeigodGuardian
{
    internal static class Program
    {
        internal const string MutexName = @"Local\LeigodGuardian.4C956505";
        internal static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;

        [STAThread]
        static int Main(string[] args)
        {
            if (args.SequenceEqual(new[] { PauseWorker.Command }))
                return PauseWorker.RunWorker();

            if (StatusReader.IsWorker(args))
                return StatusReader.RunWorker(args.Contains(StatusReader.OcrArgument), args.Contains(StatusReader.WebsiteArgument));

            if (args.SequenceEqual(new[] { "--probe-client" }))
            {
                var directory = Path.Combine(Home, "reports");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "client-probe.txt");
                using (var output = new StreamWriter(path, true))
                {
                    output.AutoFlush = true;
                    output.WriteLine(DateTimeOffset.Now.ToString("o"));
                    var timer = Stopwatch.StartNew();
                    var gate = new object();
                    bool expired = false;
                    int exitCode = 0;
                    Action<string> trace = line =>
                    {
                        lock (gate)
                            if (!expired) output.WriteLine("ms=" + timer.ElapsedMilliseconds + " " + line);
                    };
                    var worker = new Thread(() =>
                    {
                        try
                        {
                            var client = new LeigodClient();
                            trace("package=" + client.PackageVersion);
                            var reading = client.Probe(true, trace);
                            trace("state=" + reading.State + " verified=" + reading.Verified + " detail=" + reading.Detail);
                        }
                        catch (Exception error)
                        {
                            exitCode = 1;
                            trace("probeError=" + error.GetType().Name);
                        }
                    }) { IsBackground = true };
                    worker.SetApartmentState(ApartmentState.MTA);
                    worker.Start();
                    if (worker.Join(52000)) return exitCode;
                    lock (gate)
                    {
                        output.WriteLine("probeTimeoutSeconds=52");
                        expired = true;
                    }
                    return 2;
                }
            }

            bool primary;
            Mutex mutex;
            try { mutex = new Mutex(true, MutexName, out primary); }
            catch (UnauthorizedAccessException) { return 3; }
            using (mutex)
            {
                if (!primary) return 3;
                AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures", false);
                AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures.2", false);
                AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures.3", false);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string data = Path.Combine(Home, "data");
                try
                {
                    Directory.CreateDirectory(data);
                    Application.Run(new GuardianForm(data, args.Contains("--tray"), new LeigodClient()));
                    return 0;
                }
                catch (Exception error)
                {
                    try { new ActivityLog(data).Add("启动或窗口异常 " + error.GetType().Name); } catch (IOException) { }
                    MessageBox.Show("雷神时长守护遇到异常。请检查项目目录写入权限和 data 中的日志。\n" + error.GetType().Name,
                        "雷神时长守护", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
        }
    }

    internal static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "LeigodGuardian";

        internal static bool Enabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
                return key != null && String.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }

        static string Command { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        internal static void Set(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (enabled) key.SetValue(Name, Command, RegistryValueKind.String);
                else if (String.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase)) key.DeleteValue(Name, false);
            }
        }
    }
}
