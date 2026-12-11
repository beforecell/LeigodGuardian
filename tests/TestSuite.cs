using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LeigodGuardian
{
    internal static class TestSuite
    {
        static string output;
        static string fixture;
        static int failed, passed;
        static Action<string> trace;
        static readonly Stopwatch Clock = Stopwatch.StartNew();

        [MTAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            if (args.SequenceEqual(new[] { PauseWorker.Command }))
            {
                var mode = Environment.GetEnvironmentVariable(VipPageTest.PauseWorkerFixtureVariable);
                return PauseWorker.RunWorker(request => String.IsNullOrEmpty(mode) ? (IDurationClient)new WorkerFixture(request) :
                    VipPageTest.CreateWorkerFixture(request, mode));
            }
            if (StatusReader.IsWorker(args))
            {
                if (args.Length == 2) Thread.Sleep(30000);
                Console.WriteLine(StatusReader.Encode(new DurationReading(DurationState.Running, "模拟界面恢复", true, new IntPtr(42), 43)));
                return 0;
            }
            if (args.SequenceEqual(new[] { "--vip-probe-readonly" }))
                return StatusReader.RunWorker(false, true);
            if (args.SequenceEqual(new[] { "--vip-already-paused-readonly" }))
            {
                Check("live member page already-paused verification without invoking controls", VipPageTest.VerifyLiveAlreadyPaused);
                return failed == 0 ? 0 : 1;
            }
            if (args.Length >= 2 && args[0] == "--chromium")
            {
                Check("isolated Chromium UI Automation", () =>
                    ChromiumTest.Run(Path.GetFullPath(args[1]), args.Contains("--force-accessibility"), args.Contains("--confirm"), args.Contains("--race")));
                return failed == 0 ? 0 : 1;
            }
            output = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-data");
            Directory.CreateDirectory(output);
            fixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GuardianFixture.exe");
            trace = message => Console.WriteLine("   " + message);
            if (args.Length == 2 && args[0] == "--vip-fixture")
            {
                Check("Chrome website pause, verify, and refusal rules", () => VipPageTest.Run(Path.GetFullPath(args[1])));
                return failed == 0 ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--vip-read-recovery")
            {
                Check("website automatic pause recovers after its scheduled read times out",
                    () => VipPageTest.RunReadRecovery(Path.GetFullPath(args[1])));
                return failed == 0 ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--vip-viewport-recovery")
            {
                Check("Chrome offscreen status bar refuses dispatch and recovers the same page",
                    () => VipPageTest.RunViewportRecovery(Path.GetFullPath(args[1])));
                return failed == 0 ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--vip-minimized-recovery")
            {
                Check("a minimized Chrome window retains only its original page's automatic pause",
                    () => VipPageTest.RunMinimizedRecovery(Path.GetFullPath(args[1])));
                return failed == 0 ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--vip-network-disconnect")
            {
                Check("Chromium website reports unverified and sends one action when its test HTTP service disconnects",
                    () => VipPageTest.RunNetworkDisconnect(Path.GetFullPath(args[1])));
                return failed == 0 ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--vip-worker-ui")
            {
                Check("real Chromium UI Automation through the bounded pause worker",
                    () => VipPageTest.RunPauseWorker(Path.GetFullPath(args[1])));
                return failed == 0 ? 0 : 1;
            }
            if (args.SequenceEqual(new[] { "--overlapping-exits" }))
            {
                TestOverlappingExits();
                Console.WriteLine("RESULT pass={0} fail={1}", passed, failed);
                return failed == 0 ? 0 : 1;
            }
            if (args.SequenceEqual(new[] { "--close-protection" }))
            {
                TestCloseProtection();
                Console.WriteLine("RESULT pass={0} fail={1}", passed, failed);
                return failed == 0 ? 0 : 1;
            }
            if (args.SequenceEqual(new[] { "--pause-worker-tests" }))
            {
                TestPauseWorker();
                Console.WriteLine("RESULT pass={0} fail={1}", passed, failed);
                return failed == 0 ? 0 : 1;
            }
            Check("real OS processes: normal exit", () => GameExit(false));
            Check("real OS processes: abnormal exit", () => GameExit(true));
            Check("real OS processes: restart cancels countdown", Restart);
            Check("real OS processes: multiple games and delay", MultipleGames);
            Check("process discovery names and Steam installation path", Discovery);
            Check("configuration round-trip, default and restart safety", Config);
            Check("mock adapter: bounded pre-delivery retry", Retry);
            Check("mock adapter: ambiguous delivery never repeats", Uncertain);
            Check("mock adapter: game resumes immediately before action", LateGame);
            Check("mock adapter: paused state must persist across reads", Transient);
            Check("actual UI Automation on Windows fixture: running to paused", () => Ui("Running", DurationState.Running, PauseResultCode.Success, "pause"));
            Check("actual UI Automation on Windows fixture: confirmation dialog", () => Ui("Confirm", DurationState.Running, PauseResultCode.Success, "pause", "confirm"));
            Check("actual UI Automation on Windows fixture: already paused", () => Ui("Paused", DurationState.Paused, PauseResultCode.AlreadyPaused));
            Check("actual UI Automation on Windows fixture: logged out", () => Ui("LoggedOut", DurationState.LoggedOut, PauseResultCode.Unsafe));
            Check("actual UI Automation on Windows fixture: network failure", () => Ui("Network", DurationState.Running, PauseResultCode.Unverified, "pause"));
            Check("actual UI Automation on Windows fixture: ignored action", () => Ui("Ignore", DurationState.Running, PauseResultCode.Unverified, "pause"));
            Check("actual UI Automation on Windows fixture: conflict", () => Ui("Conflict", DurationState.Unknown, PauseResultCode.Unsafe));
            Check("actual UI Automation on Windows fixture: duplicate", () => Ui("Duplicate", DurationState.Unknown, PauseResultCode.Unsafe));
            Check("actual UI Automation on Windows fixture: minimized", () => Ui("Minimized", DurationState.Hidden, PauseResultCode.Unsafe));
            Check("actual UI Automation on Windows fixture: tray-like hidden", () => Ui("Hidden", DurationState.Hidden, PauseResultCode.Unsafe));
            Check("automatic pause: minimized window restored within the retry window", () => RecheckRestoredWindow("Minimized"));
            Check("automatic pause: hidden window restored within the retry window", () => RecheckRestoredWindow("Hidden"));
            Check("automatic pause: hidden window retry stops at its limit or when a game starts", HiddenRetryGuard);
            Check("automatic pause: replacement window cannot receive a deferred action", HiddenReplacement);
            Check("actual UI Automation on Windows fixture: smaller window", () => Ui("Small", DurationState.Running, PauseResultCode.Success, "pause"));
            Check("actual UI Automation on Windows fixture: 96 DPI surface", () => Ui("Dpi96", DurationState.Running, PauseResultCode.Success, "pause"));
            Check("actual UI Automation on Windows fixture: close dialog safe refusal", () => Ui("CloseDialog", DurationState.CloseDialog, PauseResultCode.Unsafe));
            Check("local Windows OCR: in-memory Chinese image and OCR-only action refusal", Ocr);
            Check("actual OS processes -> state machine -> real UIA fixture -> verified pause", EndToEnd);
            Check("read-only helper times out and accepts a fresh process response", StatusReadRecovery);
            Check("production WinForms timer: auto pause and verified log with a fixture and real game process", () => DashboardAuto(false));
            Check("production WinForms timer: stalled status read recovers the same exit once", () => DashboardAuto(true));
            Check("production WinForms timer: game restart cancels a waiting status retry", () => DashboardAuto(true, restartDuringRecovery: true));
            Check("deferred automatic pause refuses a replaced window before any invocation", DeferredReplacement);
            TestOverlappingExits();
            TestCloseProtection();
            TestPauseWorker();
            Console.WriteLine("RESULT pass={0} fail={1}", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        static void Check(string name, Action action)
        {
            try { action(); Console.WriteLine("PASS " + name); passed++; }
            catch (Exception error) { Console.WriteLine("FAIL " + name + " :: " + error.Message); failed++; }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void Until(Func<bool> condition, string message, int milliseconds = 5000)
        {
            var until = Stopwatch.StartNew();
            while (!condition())
            {
                if (until.ElapsedMilliseconds > milliseconds) throw new Exception(message);
                Thread.Sleep(45);
            }
        }

        static Process Launch(string image, string args)
        {
            return Process.Start(new ProcessStartInfo(image, args) { WorkingDirectory = output, UseShellExecute = false });
        }

        static Process GameProcess(string name, int ms, out Game game, bool crash = false)
        {
            string path = Path.Combine(output, name + ".exe");
            if (!File.Exists(path)) File.Copy(fixture, path);
            game = new Game { Name = name, Image = path };
            return Launch(path, (crash ? "--crash " : "--game ") + ms);
        }

        static bool Any(params Game[] games) { return ProcessSnapshot.Active(games, ProcessSnapshot.Capture()).Length > 0; }

        static MonitorEvent Tick(GameMonitor monitor, params Game[] games)
        { return monitor.Tick(Clock.Elapsed, Any(games), true, 1); }

        static void GameExit(bool crash)
        {
            Game game;
            using (var process = GameProcess(crash ? "LGCrash" : "LGNormal", 850, out game, crash))
            {
                var monitor = new GameMonitor();
                Require(Tick(monitor, game) == MonitorEvent.Armed, "game did not arm");
                Require(process.WaitForExit(3000) && process.ExitCode == (crash ? 73 : 0), "unexpected exit code");
                Require(Tick(monitor, game) == MonitorEvent.Countdown, "exit did not schedule");
                Until(() => Tick(monitor, game) == MonitorEvent.Due, "pause was not due");
                Require(Tick(monitor, game) == MonitorEvent.None, "duplicate trigger");
            }
        }

        static void Restart()
        {
            Game game, restarted;
            var monitor = new GameMonitor();
            using (var first = GameProcess("LGRestart", 620, out game))
            {
                Require(Tick(monitor, game) == MonitorEvent.Armed, "first game did not arm");
                first.WaitForExit();
                Require(Tick(monitor, game) == MonitorEvent.Countdown, "exit did not schedule");
                using (var second = GameProcess("LGRestart", 650, out restarted))
                {
                    Require(Tick(monitor, game) == MonitorEvent.Cancelled, "restart did not cancel");
                    second.WaitForExit();
                    Require(Tick(monitor, game) == MonitorEvent.Countdown, "second exit did not reschedule");
                }
            }
        }

        static void MultipleGames()
        {
            Game a, b;
            var monitor = new GameMonitor();
            using (var first = GameProcess("LGFirst", 450, out a))
            using (var second = GameProcess("LGSecond", 1600, out b))
            {
                Require(Tick(monitor, a, b) == MonitorEvent.Armed, "missing first observation");
                first.WaitForExit();
                Require(Tick(monitor, a, b) == MonitorEvent.None, "other game is still running");
                second.WaitForExit();
                Require(Tick(monitor, a, b) == MonitorEvent.Countdown, "last game did not schedule");
                Require(Tick(monitor, a, b) == MonitorEvent.None, "countdown ignored");
                Until(() => Tick(monitor, a, b) == MonitorEvent.Due, "countdown did not finish");
            }
        }

        static void Discovery()
        {
            Require(ProcessSnapshot.GameCandidate("cs2", ""), "known title absent");
            Require(ProcessSnapshot.GameCandidate("unlisted", @"C:\Games\steamapps\common\Demo\unlisted.exe"), "Steam path missed");
            Require(!ProcessSnapshot.GameCandidate("crash-reporter", @"C:\Games\steamapps\common\Demo\crash-reporter.exe"), "helper mistrigger");
        }

        static void Config()
        {
            string file = Path.Combine(output, "settings.json");
            var defaults = new Settings();
            Require(defaults.DelaySeconds == 30 && !defaults.Automatic && !defaults.StartWithWindows && defaults.UseOcr, "bad defaults");
            defaults.Games.Add(new Game { Name = "游戏 A's" });
            defaults.Automatic = true;
            defaults.Write(file);
            defaults.DelaySeconds = 57;
            defaults.Write(file);
            var restored = Settings.Load(file);
            Require(restored.Automatic && restored.DelaySeconds == 57 && restored.Games.Single().Name == "游戏 A's", "settings changed");
            var monitor = new GameMonitor();
            Require(monitor.Tick(TimeSpan.Zero, false, restored.Automatic, 57) == MonitorEvent.None, "new guardian armed without game");
        }

        sealed class Fake : IDurationClient
        {
            internal int Attempts;
            internal InvokeResult Sent = InvokeResult.Sent;
            internal DurationState After = DurationState.Paused;
            internal bool RetryFirst;
            internal Queue<DurationState> States = new Queue<DurationState>();
            internal Queue<IntPtr> Handles = new Queue<IntPtr>();
            public DurationReading Read(bool ocr)
            {
                return new DurationReading(States.Count > 0 ? States.Dequeue() :
                                        Attempts == 0 || (RetryFirst && Attempts == 1) ? DurationState.Running : After, "test", true,
                    Handles.Count > 0 ? Handles.Dequeue() : new IntPtr(127), 1);
            }
            public InvokeResult Invoke(DurationReading reading, Func<bool> permitted)
            {
                if (!permitted()) return InvokeResult.Refused;
                Attempts++;
                return RetryFirst && Attempts == 1 ? InvokeResult.Retryable : Sent;
            }
        }

        sealed class WorkerFixture : IDurationClient
        {
            readonly PauseRequest request;
            readonly Fake client = new Fake();
            internal WorkerFixture(PauseRequest request) { this.request = request; }

            public DurationReading Read(bool ocr)
            {
                if (ocr)
                {
                    File.WriteAllText(WorkerMarker("read"), "read");
                    Thread.Sleep(900);
                }
                var reading = client.Read(ocr);
                if (request.ExpectedDocumentRuntimeId == null) return reading;
                return new DurationReading(reading.State, reading.Detail, reading.Verified, reading.Handle, reading.Pid,
                    documentRuntimeId: new[] { 24, 42 });
            }

            public InvokeResult Invoke(DurationReading expected, Func<bool> permitted)
            {
                if (!permitted()) return InvokeResult.Refused;
                File.AppendAllLines(WorkerMarker("invoke"), new[] { "invoke" });
                if (request.Website) Thread.Sleep(30000);
                return client.Invoke(expected, permitted);
            }
        }

        static string WorkerMarker(string step)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-data", "pause-worker-" + step + ".txt");
        }

        static void TestPauseWorker()
        {
            var worker = new PauseWorker(Application.ExecutablePath, 5000);
            Check("pause helper returns independently verified state through its bounded process", () =>
            {
                File.Delete(WorkerMarker("invoke"));
                var result = worker.Run(new PauseRequest(), CancellationToken.None);
                Require(result.Code == PauseResultCode.Success && result.Reading != null &&
                    result.Reading.State == DurationState.Paused && result.Reading.Verified &&
                    File.ReadAllLines(WorkerMarker("invoke")).Length == 1, "the helper did not return one verified pause");
            });
            Check("pause helper stops after an in-flight invocation hangs and does not reissue it", () =>
            {
                File.Delete(WorkerMarker("invoke"));
                var shortWorker = new PauseWorker(Application.ExecutablePath, 1800);
                var clock = Stopwatch.StartNew();
                var result = shortWorker.Run(new PauseRequest { Website = true }, CancellationToken.None);
                Require(result.Code == PauseResultCode.Unverified && result.Message.Contains("超时") &&
                    clock.ElapsedMilliseconds < 5000 && File.ReadAllLines(WorkerMarker("invoke")).Length == 1,
                    "the timed-out action was repeated, not isolated, or claimed successful");
            });
            Check("pause helper receives a cancellation during a blocked state read", () =>
            {
                File.Delete(WorkerMarker("read"));
                File.Delete(WorkerMarker("invoke"));
                using (var cancel = new CancellationTokenSource())
                {
                    var job = System.Threading.Tasks.Task.Run(() => worker.Run(new PauseRequest { Ocr = true }, cancel.Token));
                    Until(() => File.Exists(WorkerMarker("read")), "the helper did not reach its first read");
                    cancel.Cancel();
                    Require(job.GetAwaiter().GetResult().Code == PauseResultCode.Cancelled &&
                        !File.Exists(WorkerMarker("invoke")), "the helper invoked a control after cancellation");
                }
            });
            Check("pause helper independently checks a live monitored process", () =>
            {
                File.Delete(WorkerMarker("invoke"));
                Game game;
                using (var process = GameProcess("LGWorkerGame", 3200, out game))
                {
                    var result = worker.Run(new PauseRequest { GamesThatMustBeStopped = new[] { game } }, CancellationToken.None);
                    Require(result.Code == PauseResultCode.Cancelled && !File.Exists(WorkerMarker("invoke")),
                        "the helper invoked pause while a monitored process was active");
                }
            });
            Check("pause helper retains the expected webpage identity across process boundaries", () =>
            {
                File.Delete(WorkerMarker("invoke"));
                var changed = worker.Run(new PauseRequest
                {
                    ExpectedHandle = 127, ExpectedPid = 1, ExpectedDocumentRuntimeId = new[] { 24, 41 }
                }, CancellationToken.None);
                Require(changed.Code == PauseResultCode.Unsafe && changed.Reading != null &&
                    changed.Reading.DocumentRuntimeId.SequenceEqual(new[] { 24, 42 }) &&
                    !File.Exists(WorkerMarker("invoke")), "a replacement document was accepted by the helper");

                var unchanged = worker.Run(new PauseRequest
                {
                    ExpectedHandle = 127, ExpectedPid = 1, ExpectedDocumentRuntimeId = new[] { 24, 42 }
                }, CancellationToken.None);
                Require(unchanged.Code == PauseResultCode.Success && File.ReadAllLines(WorkerMarker("invoke")).Length == 1,
                    "the original document was not allowed exactly once");
            });
        }

        static void Retry()
        {
            var client = new Fake { RetryFirst = true };
            var result = new PauseOperation(client, _ => { }).Run(() => true, false);
            Require(client.Attempts == 2 && result.Code == PauseResultCode.Success, "missing bounded retry");
            client = new Fake { Sent = InvokeResult.Retryable, After = DurationState.Running };
            result = new PauseOperation(client, _ => { }).Run(() => true, false);
            Require(client.Attempts == 2 && result.Code == PauseResultCode.Failed, "retry limit violated");
        }

        static void Uncertain()
        {
            var client = new Fake { Sent = InvokeResult.Uncertain, After = DurationState.Running };
            var result = new PauseOperation(client, _ => { }).Run(() => true, false);
            Require(client.Attempts == 1 && result.Code == PauseResultCode.Unverified, "unsafe resubmission");
        }

        static void LateGame()
        {
            var client = new Fake();
            bool running = false;
            var result = new PauseOperation(client, _ => running = true).Run(() => !running, false);
            Require(client.Attempts == 0 && result.Code == PauseResultCode.Cancelled, "running game was not respected");
        }

        static void Transient()
        {
            var client = new Fake { After = DurationState.Running, States = new Queue<DurationState>(new[] {
                DurationState.Running, DurationState.Running, DurationState.Paused, DurationState.Running }) };
            var result = new PauseOperation(client, _ => { }).Run(() => true, false);
            Require(result.Code == PauseResultCode.Unverified, "transient paused reading accepted");
        }

        static void WithFixture(string mode, Action<LeigodClient, string, IntPtr> test)
        {
            string path = Path.Combine(output, mode + ".events");
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".ready")) File.Delete(path + ".ready");
            using (var process = Launch(fixture, mode + " \"" + path + "\""))
            {
                try
                {
                    Until(() => File.Exists(path + ".ready") && new FileInfo(path + ".ready").Length > 0, "fixture failed to launch");
                    var handle = new IntPtr(Int64.Parse(File.ReadAllText(path + ".ready")));
                    test(new LeigodClient(fixture), path, handle);
                }
                finally
                {
                    if (!process.HasExited && (!process.CloseMainWindow() || !process.WaitForExit(1200)))
                    { process.Kill(); process.WaitForExit(); }
                }
            }
        }

        static string[] Events(string path)
        {
            return File.Exists(path) ? ReadShared(path).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
        }

        static void Ui(string mode, DurationState before, PauseResultCode outcome, params string[] expected)
        {
            WithFixture(mode, (client, path, handle) =>
            {
                if (mode == "Dpi96") Require(Native.GetDpiForWindow(handle) == 96, "fixture did not declare a 96 DPI surface");
                var initial = client.Probe(false, trace);
                Require(initial.State == before, "initial " + initial.State + " / expected " + before + " / " + initial.Detail);
                var result = new PauseOperation(client, _ => Thread.Sleep(120)).Run(() => true, false);
                Require(result.Code == outcome, "result " + result.Code + " / expected " + outcome + " / " + result.Message);
                Require(Events(path).SequenceEqual(expected), "actions " + String.Join(",", Events(path)));
                if (outcome == PauseResultCode.Success)
                {
                    var again = new PauseOperation(client, _ => Thread.Sleep(80)).Run(() => true, false);
                    Require(again.Code == PauseResultCode.AlreadyPaused && Events(path).SequenceEqual(expected), "repeated action after verified pause");
                }
            });
        }

        static void RecheckRestoredWindow(string mode)
        {
            WithFixture(mode, (client, path, handle) =>
            {
                var initial = client.Read(false);
                Require(initial.State == DurationState.Hidden && initial.Handle == handle, "fixture did not hide");
                int retries = 0;
                var operation = new PauseOperation(client, delay =>
                {
                    if (delay != 4000) { Thread.Sleep(120); return; }
                    retries++;
                    Require(Native.PostMessage(handle, 0x8001, IntPtr.Zero, IntPtr.Zero), "fixture could not be restored");
                    Until(() => Native.IsWindowVisible(handle) && !Native.IsIconic(handle), "fixture stayed hidden");
                });
                var result = operation.Run(() => true, false, recheckHiddenWindow: true);
                Require(retries >= 1 && retries <= 2 && result.Code == PauseResultCode.Success, "automatic pause failed after restore");
                Require(Events(path).SequenceEqual(new[] { "pause" }), "restored fixture must receive exactly one pause");
            });
        }

        static void HiddenRetryGuard()
        {
            var client = new Fake { States = new Queue<DurationState>(Enumerable.Repeat(DurationState.Hidden, 5)) };
            var delays = new List<int>();
            var result = new PauseOperation(client, delays.Add).Run(() => true, false, recheckHiddenWindow: true);
            Require(delays.SequenceEqual(new[] { 4000, 4000 }) && client.Attempts == 0 && result.Code == PauseResultCode.Unsafe,
                "the hidden-window check must stop after two read-only retries");

            client = new Fake { States = new Queue<DurationState>(new[] { DurationState.Hidden, DurationState.Running }) };
            bool gameStarted = false;
            result = new PauseOperation(client, _ => gameStarted = true).Run(() => !gameStarted, false, recheckHiddenWindow: true);
            Require(result.Code == PauseResultCode.Cancelled && client.States.Count == 1 && client.Attempts == 0,
                "the hidden-window check must cancel before rereading if a game starts");
        }

        static void HiddenReplacement()
        {
            var client = new Fake {
                States = new Queue<DurationState>(new[] { DurationState.Hidden, DurationState.Running }),
                Handles = new Queue<IntPtr>(new[] { new IntPtr(127), new IntPtr(128) })
            };
            var result = new PauseOperation(client, _ => { }).Run(() => true, false, recheckHiddenWindow: true);
            Require(result.Code == PauseResultCode.Unsafe && client.Attempts == 0, "another window must not inherit the pause");
        }

        static void Ocr()
        {
            WithFixture("Ocr", (client, path, handle) =>
            {
                using (var image = new Bitmap(390, 120))
                using (var graphics = Graphics.FromImage(image))
                using (var font = new Font("Microsoft YaHei UI", 29))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawString("暂停时长", font, Brushes.Black, 20, 20);
                    string text = new DesktopOcr().Recognize(image);
                    Require(System.Text.RegularExpressions.Regex.Replace(text, @"\s", "").Contains("暂停时长"), "Windows OCR could not read the fixture image");
                }
                var result = client.Probe(true, trace);
                if (Native.GetForegroundWindow() == handle)
                    Require(result.State == DurationState.Running && !result.Verified, "OCR did not produce a read-only hint: " + result.Detail);
                else
                    Require(result.State == DurationState.Unknown, "background OCR must not yield a screenshot read");
                Require(new PauseOperation(client).Run(() => true, true).Code == PauseResultCode.Unsafe, "OCR-only action was not rejected");
                Require(Events(path).Length == 0, "OCR-only path caused an action");
            });
        }

        static string ReadShared(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }

        static void StatusReadRecovery()
        {
            var reader = new StatusReader(Application.ExecutablePath, 700);
            var time = Stopwatch.StartNew();
            bool timedOut = false;
            try { reader.Read(true); }
            catch (TimeoutException) { timedOut = true; }
            Require(timedOut && time.ElapsedMilliseconds < 4000, "the read-only helper deadline was not enforced");
            var fresh = reader.Read(false);
            Require(fresh.State == DurationState.Running && fresh.Verified && fresh.Detail == "模拟界面恢复" &&
                fresh.Handle == new IntPtr(42) && fresh.Pid == 43, "new helper did not recover the exact status");
            Console.WriteLine("   Timed-out reader killed; a new reader returned the expected status in " + time.ElapsedMilliseconds + " ms");
        }

        static void DeferredReplacement()
        {
            var client = new Fake { Handles = new Queue<IntPtr>(new[] { new IntPtr(128) }) };
            var original = new DurationReading(DurationState.Unknown, "", handle: new IntPtr(127), pid: 1);
            var result = new PauseOperation(client, _ => { }).Run(() => true, false, expectedWindow: original);
            Require(result.Code == PauseResultCode.Unsafe && client.Attempts == 0, "a different window inherited the deferred action");
        }

        static void TestOverlappingExits()
        {
            Check("production dashboard retains a new game exit while the previous pause verifies", () => DashboardAuto(false, overlap: true));
            Check("a blocked countdown cancels again on restart and expires if the client never frees up", AwaitDispatchExpiry);
        }

        static void AwaitDispatchExpiry()
        {
            var monitor = new GameMonitor();
            Require(monitor.Tick(TimeSpan.Zero, true, true, 1) == MonitorEvent.Armed, "monitor did not arm");
            Require(monitor.Tick(TimeSpan.FromSeconds(1), false, true, 1, false) == MonitorEvent.Countdown, "missing countdown");
            Require(monitor.Tick(TimeSpan.FromSeconds(3), false, true, 1, false) == MonitorEvent.None && monitor.Deadline.HasValue,
                "busy worker consumed the countdown");
            Require(monitor.Tick(TimeSpan.FromSeconds(4), true, true, 1, false) == MonitorEvent.Cancelled, "restart did not cancel the queued pause");
            Require(monitor.Tick(TimeSpan.FromSeconds(5), false, true, 1, false) == MonitorEvent.Countdown, "next countdown was not scheduled");
            Require(monitor.Tick(TimeSpan.FromSeconds(36), false, true, 1) == MonitorEvent.Expired && !monitor.Deadline.HasValue,
                "late worker recovery must not send a stale pause");
        }

        internal static void VerifyWebsiteDashboard(IDurationClient website, Func<bool> expectedActions,
            Action replacePage = null, bool timeoutBeforePause = false, Action restoreWebsite = null,
            Action minimizeAfterCountdown = null)
        {
            string directory = replacePage == null ? "dashboard-website" : "dashboard-website-replacement";
            if (timeoutBeforePause) directory += "-timeout";
            if (restoreWebsite != null) directory += minimizeAfterCountdown == null ? "-viewport" : "-minimized";
            string data = Path.Combine(output, directory);
            Directory.CreateDirectory(data);
            string journal = Path.Combine(data, "guardian.log");
            File.WriteAllText(journal, "");
            Game game;
            using (var process = GameProcess("LGWebsite", 2800, out game))
            using (var ready = new ManualResetEventSlim())
            {
                var settings = new Settings
                {
                    Automatic = true, DelaySeconds = timeoutBeforePause ? 14 : replacePage == null && minimizeAfterCountdown == null ? 1 : 6,
                    UseOfficialWebsite = true
                };
                settings.Games.Add(game);
                settings.Write(Path.Combine(data, "settings.json"));
                GuardianForm form = null;
                Exception failure = null;
                var thread = new Thread(() =>
                {
                    try
                    {
                        Application.EnableVisualStyles();
                        using (form = new GuardianForm(data, true, new LeigodClient(fixture), vipClient: website))
                        {
                            form.Shown += (sender, args) => ready.Set();
                            Application.Run(form);
                        }
                    }
                    catch (Exception error) { failure = error; ready.Set(); }
                }) { IsBackground = true };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                try
                {
                    Require(ready.Wait(5000) && failure == null, "website-mode dashboard did not start");
                    Require(process.WaitForExit(6500), "the controlled website-mode game did not exit");
                    const string success = "自动暂停 · 暂停成功";
                    if (timeoutBeforePause)
                        Until(() => ReadShared(journal).Contains("雷神界面读取超时，暂停未发送"),
                            "the expected read failure did not happen before dispatch", 22000);
                    if (minimizeAfterCountdown != null)
                    {
                        Until(() => ReadShared(journal).Contains("监控游戏全部退出，开始等待"),
                            "website countdown did not start before Chrome was minimized");
                        minimizeAfterCountdown();
                    }
                    if (restoreWebsite != null)
                    {
                        string deferred = minimizeAfterCountdown == null ? "官网状态栏在视口外，暂停未发送" :
                            "官网浏览器已最小化，暂停未发送";
                        const string targetChanged = "自动暂停 · 等待期间雷神窗口或会员页已变化，本次暂停取消";
                        Until(() => ReadShared(journal).Contains(deferred) || ReadShared(journal).Contains(targetChanged) ||
                            ReadShared(journal).Contains("未核实本轮官网会员页"), "the hidden website action did not reach a decision", 12000);
                        Require(ReadShared(journal).Contains(deferred), "the hidden original member page lost its automatic pause");
                        restoreWebsite();
                    }
                    if (replacePage == null)
                    {
                        Until(() => ReadShared(journal).Contains(success) && expectedActions(),
                            "dashboard did not pause the website fixture exactly once", 18000);
                    }
                    else
                    {
                        Until(() => ReadShared(journal).Contains("监控游戏全部退出，开始等待"),
                            "website countdown did not start");
                        replacePage();
                        const string canceled = "等待期间雷神窗口或会员页已变化，本次暂停取消";
                        Until(() => ReadShared(journal).Contains(canceled) || ReadShared(journal).Contains(success),
                            "website replacement case never reached a terminal result", 18000);
                        Require(ReadShared(journal).Contains(canceled) && expectedActions(),
                            "the replacement webpage received the previous document's pause");
                    }
                }
                finally
                {
                    if (form != null && !form.IsDisposed) form.BeginInvoke((Action)(() => Application.ExitThread()));
                    thread.Join(2500);
                }
            }
        }

        static void DashboardAuto(bool stalledStatus, bool restartDuringRecovery = false, bool overlap = false)
        {
            WithFixture(overlap ? "IgnoreOnce" : "Running", (client, path, handle) =>
            {
                string directory = overlap ? "dashboard-overlapping-exits" :
                    restartDuringRecovery ? "dashboard-recovery-restart" :
                    stalledStatus ? "dashboard-read-recovery" : "dashboard-auto";
                string data = Path.Combine(output, directory);
                Directory.CreateDirectory(data);
                string journal = Path.Combine(data, "guardian.log");
                if (File.Exists(journal)) File.Delete(journal);
                Game game;
                using (var child = GameProcess("LGDashboard", 2100, out game))
                {
                    var settings = new Settings { Automatic = true, DelaySeconds = 1, UseOcr = false };
                    settings.Games.Add(game);
                    settings.Write(Path.Combine(data, "settings.json"));
                    GuardianForm form = null;
                    Exception failure = null;
                    var ready = new ManualResetEventSlim();
                    int scans = 0;
                    var reader = new StatusReader(Application.ExecutablePath, 700);
                    Func<bool, DurationReading> read = allowOcr =>
                    {
                        if (stalledStatus)
                        {
                            if (Interlocked.Increment(ref scans) == 1) return reader.Read(true);
                            if (Native.IsIconic(handle))
                            {
                                Require(Native.PostMessage(handle, 0x8001, IntPtr.Zero, IntPtr.Zero), "could not restore owned test fixture");
                                Until(() => !Native.IsIconic(handle), "owned test fixture stayed minimized");
                            }
                        }
                        return client.Read(allowOcr);
                    };
                    var thread = new Thread(() =>
                    {
                        try
                        {
                            Application.EnableVisualStyles();
                            using (form = new GuardianForm(data, true, client, read))
                            {
                                form.Shown += (sender, args) => ready.Set();
                                Application.Run(form);
                            }
                        }
                        catch (Exception error) { failure = error; ready.Set(); }
                    }) { IsBackground = true };
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    try
                    {
                        Require(ready.Wait(5000) && failure == null, "dashboard did not open " + failure);
                        if (overlap)
                        {
                            Until(() => Events(path).Length == 1, "the first game exit did not dispatch", 14000);
                            Game resumed;
                            using (var nextGame = GameProcess("LGDashboard", 1600, out resumed))
                            {
                                Require(nextGame.WaitForExit(5000), "the next game did not exit");
                                Until(() => ReadShared(journal).Split(new[] { "监控游戏全部退出" },
                                    StringSplitOptions.None).Length == 3, "the second exit was not observed", 5000);
                            }
                        }
                        if (stalledStatus)
                        {
                            Until(() => File.Exists(journal) && ReadShared(journal).Contains("雷神界面读取超时，暂停未发送"),
                                "the timed-out request was not rejected and logged", 10000);
                            Require(Events(path).Length == 0, "a status timeout must not send a pause");
                            if (restartDuringRecovery)
                            {
                                Game resumed;
                                using (var nextGame = GameProcess("LGDashboard", 20000, out resumed))
                                {
                                    Until(() => ReadShared(journal).Contains("取消待核实的暂停"),
                                        "the next game did not cancel the deferred action", 5000);
                                    Until(() => ReadShared(journal).Contains("计时中") && Volatile.Read(ref scans) >= 2,
                                        "status polling did not recover while the next game was active", 16000);
                                    Require(!nextGame.HasExited && Events(path).Length == 0,
                                        "pausing while the next game is open is unsafe");
                                    Require(nextGame.WaitForExit(20000) && nextGame.ExitCode == 0, "the next game did not exit");
                                }
                            }
                        }
                        Until(() =>
                        {
                            try
                            {
                                return File.Exists(journal) &&
                                    ReadShared(journal).Contains("自动暂停 · 暂停成功") &&
                                    Events(path).SequenceEqual(overlap ? new[] { "pause", "pause" } : new[] { "pause" });
                            }
                            catch (IOException) { return false; }
                        }, "production timer did not log exactly one verified pause", 25000);
                    }
                    finally
                    {
                        if (form != null && !form.IsDisposed)
                            form.BeginInvoke((Action)(() => Application.ExitThread()));
                        thread.Join(2500);
                        ready.Dispose();
                    }
                }
            });
        }

        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr handle, uint command);
        [DllImport("user32")] static extern IntPtr GetDlgItem(IntPtr dialog, int controlId);

        static void TestCloseProtection()
        {
            Check("dashboard close button requests normal close after verified pause", () => DashboardClose("Running", true, "pause", "closed"));
            Check("dashboard close button closes an already paused client without sending pause", () => DashboardClose("Paused", true, "closed"));
            Check("dashboard close button keeps the client open when pause cannot verify", () => DashboardClose("Ignore", true, "pause"));
            Check("dashboard close prompt cancellation sends neither pause nor close", () => DashboardClose("Running", false));
        }

        static Button FindCloseButton(Control container)
        {
            foreach (Control child in container.Controls)
            {
                var button = child as Button;
                if (button != null && button.Text == "暂停后关闭雷神") return button;
                button = FindCloseButton(child);
                if (button != null) return button;
            }
            return null;
        }

        static IntPtr OwnedClosePrompt(IntPtr owner)
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows((handle, _) =>
            {
                if (GetWindow(handle, 4) != owner || !Native.IsWindowVisible(handle) ||
                    Native.Pid(handle) != Native.Pid(owner) || Native.ClassName(handle) != "#32770" ||
                    Native.Title(handle) != "雷神时长守护") return true;
                found = handle;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        static void DashboardClose(string mode, bool accept, params string[] expected)
        {
            WithFixture(mode, (client, eventPath, clientHandle) =>
            {
                string data = Path.Combine(output, "dashboard-close-" + mode + (accept ? "" : "-cancel"));
                Directory.CreateDirectory(data);
                string journal = Path.Combine(data, "guardian.log");
                File.WriteAllText(journal, "");
                new Settings { Automatic = false, UseOcr = false }.Write(Path.Combine(data, "settings.json"));
                GuardianForm form = null;
                var owner = IntPtr.Zero;
                using (var ready = new ManualResetEventSlim())
                {
                    Exception failure = null;
                    var thread = new Thread(() =>
                    {
                        try
                        {
                            Application.EnableVisualStyles();
                            using (form = new GuardianForm(data, false, client, client.Read))
                            {
                                form.Shown += (sender, args) =>
                                {
                                    owner = form.Handle;
                                    ready.Set();
                                };
                                Application.Run(form);
                            }
                        }
                        catch (Exception error) { failure = error; ready.Set(); }
                    }) { IsBackground = true };
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    try
                    {
                        Require(ready.Wait(5000) && failure == null, "dashboard did not open " + failure);
                        if (Native.IsIconic(clientHandle))
                        {
                            Require(Native.PostMessage(clientHandle, 0x8001, IntPtr.Zero, IntPtr.Zero), "could not restore owned fixture");
                            Until(() => !Native.IsIconic(clientHandle), "fixture stayed minimized");
                        }
                        form.BeginInvoke((Action)(() => FindCloseButton(form).PerformClick()));
                        IntPtr prompt = IntPtr.Zero;
                        Until(() => (prompt = OwnedClosePrompt(owner)) != IntPtr.Zero, "close-protection dialog did not open", 5000);
                        Require(Events(eventPath).Length == 0, "an operation was sent before confirmation");
                        int button = accept ? 1 : 2;
                        Require(GetDlgItem(prompt, button) != IntPtr.Zero, "expected confirmation control is absent");
                        Require(Native.PostMessage(prompt, 0x0111, new IntPtr(button), GetDlgItem(prompt, button)),
                            "could not address the test dashboard confirmation");
                        Until(() => OwnedClosePrompt(owner) == IntPtr.Zero, "confirmation did not finish");

                        bool expectedClose = expected.Contains("closed");
                        if (accept)
                        {
                            string terminal = expectedClose ? "已向雷神发送普通关闭请求" : "雷神未连续确认已暂停";
                            Until(() => ReadShared(journal).Contains(terminal), "missing production close-protection result", 22000);
                        }
                        if (expectedClose) Until(() => Events(eventPath).Contains("closed"), "fixture did not receive a close request");
                        else Require(Native.IsWindowVisible(clientHandle), "fixture unexpectedly closed");
                        Require(Events(eventPath).SequenceEqual(expected), "wrong order or count: " + String.Join(",", Events(eventPath)));
                        if (!accept) Require(!ReadShared(journal).Contains("关闭保护开始"), "canceled close was started");
                        Console.WriteLine("   " + mode + ", accepted=" + accept + ", events=" + String.Join(",", expected) +
                            ", fixtureVisible=" + Native.IsWindowVisible(clientHandle));
                    }
                    finally
                    {
                        var pending = OwnedClosePrompt(owner);
                        if (pending != IntPtr.Zero && owner != IntPtr.Zero) Native.PostMessage(pending, 0x0010, IntPtr.Zero, IntPtr.Zero);
                        if (form != null && !form.IsDisposed) form.BeginInvoke((Action)(() => Application.ExitThread()));
                        thread.Join(2500);
                    }
                }
            });
        }

        static void EndToEnd()
        {
            WithFixture("Running", (client, path, handle) =>
            {
                Game game;
                var monitor = new GameMonitor();
                using (var process = GameProcess("LGEndToEnd", 550, out game))
                {
                    Require(Tick(monitor, game) == MonitorEvent.Armed, "process not armed");
                    process.WaitForExit();
                    Require(Tick(monitor, game) == MonitorEvent.Countdown, "countdown absent");
                    Until(() => Tick(monitor, game) == MonitorEvent.Due, "automatic operation not due");
                    var result = new PauseOperation(client).Run(() => !Any(game), false);
                    Require(result.Code == PauseResultCode.Success && Events(path).SequenceEqual(new[] { "pause" }), "automatic action did not reach verified state");
                    // This sends the same benign close request as the application's explicit close protection.
                    Require(Native.PostMessage(handle, 0x0010, IntPtr.Zero, IntPtr.Zero), "close request not posted");
                    Until(() => Events(path).Contains("closed"), "close receipt absent");
                    Require(Events(path).SequenceEqual(new[] { "pause", "closed" }), "window closed before pause");
                }
            });
        }
    }
}
