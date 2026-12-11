using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Automation;

namespace LeigodGuardian
{
    internal static class ChromiumTest
    {
        internal static void Run(string browser, bool forceAccessibility, bool confirmation, bool concurrentPause)
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-data", "chromium-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string fixture = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "tests", "ChromiumFixture.html"));
            var url = new UriBuilder(new Uri(fixture)) { Query = confirmation ? "mode=confirm" : "mode=direct" };
            string args = "--no-first-run --no-default-browser-check --disable-background-networking --disable-sync " +
                "--disable-component-update --disable-background-mode --disable-extensions --disable-default-apps --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --window-size=960,650 --user-data-dir=\"" + folder +
                "\" --app=\"" + url.Uri.AbsoluteUri + "\"";
            if (forceAccessibility) args += " --force-renderer-accessibility=complete";

            Console.WriteLine("browser=" + Path.GetFileName(browser) +
                " version=" + FileVersionInfo.GetVersionInfo(browser).FileVersion +
                " explicitRendererAccessibility=" + forceAccessibility +
                " confirmDialog=" + confirmation + " concurrentPause=" + concurrentPause);
            using (var process = Process.Start(new ProcessStartInfo(browser, args) { UseShellExecute = false, WorkingDirectory = folder }))
            {
                try
                {
                    var client = new LeigodClient(browser);
                    IntPtr handle = IntPtr.Zero;
                    var timer = Stopwatch.StartNew();
                    DurationReading value = null;
                    while (timer.Elapsed.TotalSeconds < 15 && !process.HasExited)
                    {
                        var target = client.Locate();
                        if (target.Item2 == process.Id && target.Item1 != IntPtr.Zero)
                        {
                            handle = target.Item1;
                            value = client.Probe(false, null);
                            if (value.State == DurationState.Running && value.Verified) break;
                        }
                        Thread.Sleep(250);
                    }
                    Require(handle != IntPtr.Zero, "isolated Chromium window unavailable; title=" + process.MainWindowTitle);
                    value = client.Probe(false, message => Console.WriteLine("   " + message));
                    Require(value.Pid == process.Id && value.Handle == handle && value.State == DurationState.Running && value.Verified,
                        "running Chromium fixture not verified: " + value.State + " / " + value.Detail);

                    if (concurrentPause)
                    {
                        CheckConcurrentPause(client, handle, value);
                        return;
                    }

                    var operation = new PauseOperation(client);
                    var result = operation.Run(() => true, false);
                    Require(result.Code == PauseResultCode.Success, "Chromium pause did not verify: " + result.Code + " / " + result.Message);
                    Require(operation.Run(() => true, false).Code == PauseResultCode.AlreadyPaused, "second action was not suppressed");

                    var root = AutomationElement.FromHandle(handle);
                    var counter = root.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.NameProperty, "暂停动作次数 1"));
                    Require(counter != null, "isolated page did not report exactly one action");
                    Console.WriteLine("PASS Chromium UI Automation invoked and independently verified one simulated pause");
                }
                finally
                {
                    if (!process.HasExited && (!process.CloseMainWindow() || !process.WaitForExit(4000)))
                    {
                        process.Kill();
                        process.WaitForExit();
                    }
                }
            }
        }

        static void CheckConcurrentPause(LeigodClient client, IntPtr handle, DurationReading running)
        {
            var root = AutomationElement.FromHandle(handle);
            var simulatedPause = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "模拟另一会话暂停"));
            Require(simulatedPause != null, "isolated state-change control missing");
            var trigger = (InvokePattern)simulatedPause.GetCurrentPattern(InvokePattern.Pattern);
            var result = client.Invoke(running, () =>
            {
                trigger.Invoke();
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed.TotalSeconds < 5)
                {
                    var state = client.Read(false);
                    if (state.State == DurationState.Paused && state.Verified) return true;
                    Thread.Sleep(40);
                }
                throw new InvalidOperationException("simulated concurrent pause was not visible over UI Automation");
            });
            Require(result == InvokeResult.Refused, "stale Chromium action was accepted: " + result);
            var counter = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "暂停动作次数 0"));
            Require(counter != null, "the changed control must not receive an action");
            Console.WriteLine("PASS Chromium control changed to resume during the final process check and was not invoked");
        }

        static void Require(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
    }
}