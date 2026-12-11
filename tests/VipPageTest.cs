using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace LeigodGuardian
{
    internal static class VipPageTest
    {
        internal const string PauseWorkerFixtureVariable = "LEIGOD_GUARDIAN_TEST_WORKER_FIXTURE";

        internal static void VerifyLiveAlreadyPaused()
        {
            var client = new ReadOnlyVipPage();
            var before = client.Read(false);
            Assert(before.Verified && before.State == DurationState.Paused && before.DocumentRuntimeId != null,
                "the real member page did not provide a verifiable already-paused state");

            var result = new PauseOperation(client).Run(() => true, false, expectedWindow: before);
            Assert(result.Code == PauseResultCode.AlreadyPaused && result.Reading != null &&
                result.Reading.Verified && before.SameWindow(result.Reading) && client.InvokeAttempts == 0,
                "the real page changed or the state machine did not finish in its already-paused branch");
            Console.WriteLine("Existing real VIP page: verified paused before and after check; same document; result=AlreadyPaused; invoke attempts=0.");
        }

        sealed class ReadOnlyVipPage : IDurationClient
        {
            readonly VipPageClient page = new VipPageClient();
            internal int InvokeAttempts { get; private set; }

            public DurationReading Read(bool allowOcr) { return page.Read(false); }

            public InvokeResult Invoke(DurationReading expected, Func<bool> permitted)
            {
                InvokeAttempts++;
                return InvokeResult.Refused;
            }
        }

        internal static void Run(string browser)
        {
            Assert(VipPageClient.IsVipUri(new Uri("https://vip.leigod.com/user.html")), "official URL refused");
            foreach (var foreign in new[] { "http://vip.leigod.com/user.html", "https://vip.leigod.com.example.com/user.html",
                "https://vip.leigod.com:8080/user.html", "https://someone@vip.leigod.com/user.html", "https://vip.leigod.com/login.html" })
                Assert(!VipPageClient.IsVipUri(new Uri(foreign)), "unexpected URL allowed");

            RunPage(browser, "direct", (client, root) =>
            {
                Assert(new PauseOperation(client).Run(() => true, false).Code == PauseResultCode.Success, "direct pause not verified");
                Assert(new PauseOperation(client).Run(() => true, false).Code == PauseResultCode.AlreadyPaused, "fresh pause state not verified");
                Assert(Has(root, "暂停请求 1") && Has(root, "恢复请求 0"), "incorrect number or direction of actions");
            });
            RunPage(browser, "confirm", (client, root) =>
            {
                var result = new PauseOperation(client).Run(() => true, false);
                Assert(result.Code == PauseResultCode.Success, "confirmation not verified (" + result.Code + ", " + result.Message + ")");
                Assert(Has(root, "暂停请求 1") && Has(root, "恢复请求 0"), "website confirmation did not preserve action guards");
            });
            RunPage(browser, "paused", (client, root) =>
            {
                Assert(new PauseOperation(client).Run(() => true, false).Code == PauseResultCode.AlreadyPaused, "paused not recognized");
                Assert(Has(root, "暂停请求 0") && Has(root, "恢复请求 0"), "already-paused page unexpectedly invoked");
            });
            RunPage(browser, "conflict", (client, root) =>
            {
                Assert(new PauseOperation(client).Run(() => true, false).Code == PauseResultCode.Unsafe, "ambiguous pause was accepted");
                Assert(Has(root, "暂停请求 0") && Has(root, "恢复请求 0"), "ambiguous page unexpectedly invoked");
            });
            RunPage(browser, "status-conflict", (client, root) =>
            {
                Assert(new PauseOperation(client).Run(() => true, false).Code == PauseResultCode.Unsafe,
                    "conflicting official status labels were accepted");
                Assert(Has(root, "暂停请求 0") && Has(root, "恢复请求 0"), "conflicting status unexpectedly invoked");
            });
            RunPage(browser, "race", (client, root) =>
            {
                var expected = client.Read(false);
                Assert(expected.State == DurationState.Running && expected.Action != null, "fixture pause action missing");
                var other = (InvokePattern)Find(root, "模拟另一会话暂停").GetCurrentPattern(InvokePattern.Pattern);
                int checks = 0;
                var result = client.Invoke(expected, () =>
                {
                    if (++checks == 2)
                    {
                        other.Invoke();
                        Until(() => client.Read(false).State == DurationState.Paused);
                    }
                    return true;
                });
                Assert(result == InvokeResult.Refused && Has(root, "暂停请求 0") && Has(root, "恢复请求 0"),
                    "an action raced with a change to paused");
            });
            RunPage(browser, "automatic", (client, root) =>
            {
                TestSuite.VerifyWebsiteDashboard(client, () => Has(root, "暂停请求 1") && Has(root, "恢复请求 0"));
            });
            RunPage(browser, "replacement", (client, root) =>
            {
                TestSuite.VerifyWebsiteDashboard(client, () => Has(root, "暂停请求 0") && Has(root, "恢复请求 0"),
                    () => ReplaceDocument(client, root));
            });
        }

        internal static void RunReadRecovery(string browser)
        {
            RunPage(browser, "read-recovery", (client, root) =>
            {
                TestSuite.VerifyWebsiteDashboard(new TimeoutAfterFirstRead(client),
                    () => Has(root, "暂停请求 1") && Has(root, "恢复请求 0"), timeoutBeforePause: true);
            });
            RunPage(browser, "read-recovery-replacement", (client, root) =>
            {
                TestSuite.VerifyWebsiteDashboard(new TimeoutAfterFirstRead(client),
                    () => Has(root, "暂停请求 0") && Has(root, "恢复请求 0"),
                    () => ReplaceDocument(client, root), timeoutBeforePause: true);
            });
        }

        internal static void RunViewportRecovery(string browser)
        {
            RunPage(browser, "scrolled", (client, root) =>
            {
                var original = client.Read(false);
                Assert(original.Verified && original.State == DurationState.Running && original.Document != null,
                    "the fixture status bar was not verified before scrolling");
                var scroll = (ScrollPattern)original.Document.GetCurrentPattern(ScrollPattern.Pattern);
                Assert(scroll.Current.VerticallyScrollable, "the fixture document could not be scrolled");
                scroll.SetScrollPercent(ScrollPattern.NoScroll, 100);
                Until(() =>
                {
                    var read = client.Read(false);
                    return read.SameWindow(original) && !read.Verified;
                });
                TestSuite.VerifyWebsiteDashboard(client,
                    () => Has(root, "暂停请求 1") && Has(root, "恢复请求 0"), restoreWebsite: () =>
                    {
                        Assert(Has(root, "暂停请求 0") && Has(root, "恢复请求 0"),
                            "an operation was sent before the status bar returned to the viewport");
                        scroll.SetScrollPercent(ScrollPattern.NoScroll, 0);
                    });
                Console.WriteLine("No action while the status bar was offscreen; one verified pause after scrolling back.");
            });
        }

        internal static void RunMinimizedRecovery(string browser)
        {
            const int MinimizeWithoutActivation = 7;
            const int RestoreWithoutActivation = 4;
            foreach (string mode in new[] { "minimized-recovery", "minimized-replacement" })
            {
                bool replacement = mode == "minimized-replacement";
                RunPage(browser, mode, (client, root) =>
                {
                    var original = client.Read(false);
                    Assert(original.Verified && original.State == DurationState.Running && original.Document != null,
                        "the original website was not verified before minimizing Chrome");
                    Func<AutomationElement> window = () => AutomationElement.FromHandle(original.Handle);
                    Action replacePage = replacement ? (Action)(() => ReplaceDocument(client, window())) : null;
                    TestSuite.VerifyWebsiteDashboard(client,
                        () => Has(window(), replacement ? "暂停请求 0" : "暂停请求 1") && Has(window(), "恢复请求 0"),
                        replacePage: replacePage,
                        restoreWebsite: () =>
                        {
                            Assert(ShowWindowAsync(original.Handle, RestoreWithoutActivation), "the test Chrome window could not be restored");
                            Until(() => !Native.IsIconic(original.Handle) && original.SameWindow(client.Read(false)));
                            Assert(Has(window(), "暂停请求 0") && Has(window(), "恢复请求 0"),
                                "an action was sent while the test Chrome window was minimized");
                        },
                        minimizeAfterCountdown: () =>
                        {
                            Assert(ShowWindowAsync(original.Handle, MinimizeWithoutActivation), "the test Chrome window could not be minimized");
                            Until(() => Native.IsIconic(original.Handle) && client.Read(false).DocumentRuntimeId == null);
                        });
                    Console.WriteLine(replacement ? "A reloaded document received no action." :
                        "No action while Chrome was minimized; one verified pause after the original page returned.");
                });
            }
        }

        [DllImport("user32.dll")]
        static extern bool ShowWindowAsync(IntPtr handle, int command);

        internal static void RunNetworkDisconnect(string browser)
        {
            using (var server = new LoopbackFixture(File.ReadAllBytes(FixtureFile())))
            {
                RunPage(browser, "offline", (client, root) =>
                {
                    Until(() => Has(root, "测试 HTTP 服务可达"));
                    Assert(client.Read(false).State == DurationState.Running, "the online fixture did not show a running session");
                    var result = new PauseOperation(client).Run(() => true, false);
                    Assert(server.PauseRequests == 1, "the fixture did not receive exactly one HTTP pause request");
                    Until(() => Has(root, "测试暂停网络连接失败"));
                    string reading = result.Reading == null ? "none" : result.Reading.State.ToString();
                    Console.WriteLine("Result after reset: " + result.Code + ", last state: " + reading + ".");
                    Assert(result.Code == PauseResultCode.Unverified,
                        "the disconnected request did not return Unverified: " + result.Code);
                    Assert(result.Reading != null && result.Reading.State == DurationState.Running,
                        "the last UI read after disconnect did not report Running: " + reading);
                    Assert(Has(root, "暂停请求 1") && Has(root, "恢复请求 0"),
                        "the disconnected operation was repeated or resumed");
                    Console.WriteLine("Loopback HTTP reachable before dispatch; connection reset during POST; Chromium fetch rejected.");
                    Console.WriteLine("Unverified result; 1 pause request; 0 resume requests; state remained running.");
                }, server.Page);
            }
        }

        internal static IDurationClient CreateWorkerFixture(PauseRequest request, string mode)
        {
            Assert((mode == "direct" || mode == "confirm" || mode == "replacement") && request.Website &&
                request.ExpectedPid > 0 && request.ExpectedHandle != 0 && request.ExpectedDocumentRuntimeId != null,
                "invalid test-only worker target");
            var image = Native.ImagePath(request.ExpectedPid);
            Assert(String.Equals(Path.GetFileName(image), "chrome.exe", StringComparison.OrdinalIgnoreCase),
                "the test-only target was not its Chromium fixture");
            var url = new UriBuilder(new Uri(FixtureFile())) { Query = "mode=" + mode }.Uri;
            return new VipPageClient(image, request.ExpectedPid, url);
        }

        internal static void RunPauseWorker(string browser)
        {
            foreach (var mode in new[] { "direct", "confirm", "replacement" })
            {
                RunPage(browser, mode, (client, root) =>
                {
                    DurationReading target = StatusReader.Decode(StatusReader.Encode(client.Read(false)));
                    Assert(target.Verified && target.State == DurationState.Running &&
                        target.DocumentRuntimeId != null, "the fixture did not produce a verified serialized identity");
                    var request = new PauseRequest
                    {
                        Website = true,
                        ExpectedHandle = target.Handle.ToInt64(),
                        ExpectedPid = target.Pid,
                        ExpectedDocumentRuntimeId = target.DocumentRuntimeId
                    };
                    var worker = new PauseWorker(System.Windows.Forms.Application.ExecutablePath);
                    var previous = Environment.GetEnvironmentVariable(PauseWorkerFixtureVariable);
                    Environment.SetEnvironmentVariable(PauseWorkerFixtureVariable, mode);
                    try
                    {
                        if (mode == "replacement") ReplaceDocument(client, root);
                        var result = worker.Run(request, CancellationToken.None);
                        if (mode == "replacement")
                        {
                            Assert(result.Code == PauseResultCode.Unsafe && result.Reading != null &&
                                Has(root, "暂停请求 0") && Has(root, "恢复请求 0"),
                                "the worker did not reject the replaced document: " + result.Code);
                            Console.WriteLine("Reloaded document in the same window: rejected, pause requests=0, resume requests=0.");
                            return;
                        }

                        Assert(result.Code == PauseResultCode.Success && result.Reading != null &&
                            result.Reading.State == DurationState.Paused && result.Reading.Verified &&
                            target.SameWindow(result.Reading) && Has(root, "暂停请求 1") && Has(root, "恢复请求 0"),
                            "worker pause was not independently verified: " + result.Code + " / " + result.Message);
                        var repeated = worker.Run(request, CancellationToken.None);
                        Assert(repeated.Code == PauseResultCode.AlreadyPaused && Has(root, "暂停请求 1") && Has(root, "恢复请求 0"),
                            "the worker sent another action to an already-paused document");
                        Console.WriteLine("Pause verified through worker pipe; repeat reported AlreadyPaused; pause requests=1, resume requests=0.");
                    }
                    finally
                    {
                        Environment.SetEnvironmentVariable(PauseWorkerFixtureVariable, previous);
                    }
                });
            }
        }

        sealed class LoopbackFixture : IDisposable
        {
            readonly TcpListener listener;
            readonly Thread thread;
            readonly byte[] html;
            readonly object gate = new object();
            TcpClient activeClient;
            bool disconnected;
            int pauseRequests;
            internal readonly Uri Page;
            internal int PauseRequests { get { return Volatile.Read(ref pauseRequests); } }

            internal LoopbackFixture(byte[] html)
            {
                this.html = html;
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Page = new Uri("http://127.0.0.1:" + port + "/VipFixture.html");
                thread = new Thread(Serve) { IsBackground = true };
                thread.Start();
            }

            public void Dispose()
            {
                lock (gate)
                {
                    if (!disconnected)
                    {
                        disconnected = true;
                        listener.Stop();
                        if (activeClient != null) activeClient.Close();
                    }
                }
                Assert(thread.Join(5000), "the owned loopback HTTP server did not stop");
            }

            void Serve()
            {
                while (true)
                {
                    TcpClient client = null;
                    lock (gate)
                    {
                        if (disconnected) return;
                        if (listener.Pending()) client = activeClient = listener.AcceptTcpClient();
                    }
                    if (client == null)
                    {
                        Thread.Sleep(20);
                        continue;
                    }
                    using (client)
                    {
                        try
                        {
                            client.ReceiveTimeout = 2000;
                            client.SendTimeout = 2000;
                            ServeRequest(client);
                        }
                        catch (IOException) { }
                        catch (ObjectDisposedException) { }
                        catch (SocketException) { }
                        finally { lock (gate) activeClient = null; }
                    }
                }
            }

            void ServeRequest(TcpClient client)
            {
                var stream = client.GetStream();
                using (var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true))
                {
                    string request = reader.ReadLine();
                    if (request == null) return;
                    string[] parts = request.Split(' ');
                    if (parts.Length != 3) return;
                    int headers = 0;
                    while (!String.IsNullOrEmpty(reader.ReadLine()))
                        if (++headers >= 64) return;

                    bool page = parts[0] == "GET" && parts[1].StartsWith("/VipFixture.html?", StringComparison.Ordinal);
                    bool check = parts[0] == "GET" && parts[1] == "/network-check";
                    if (parts[0] == "POST" && parts[1] == "/pause-fixture")
                    {
                        Interlocked.Increment(ref pauseRequests);
                        lock (gate)
                        {
                            disconnected = true;
                            listener.Stop();
                        }
                        client.Client.LingerState = new LingerOption(true, 0);
                        client.Close();
                        return;
                    }
                    byte[] body = page ? html : check ? Encoding.ASCII.GetBytes("online") : new byte[0];
                    string status = page || check ? "200 OK" : "404 Not Found";
                    string type = page ? "text/html; charset=utf-8" : "text/plain; charset=utf-8";
                    byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type +
                        "\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
                    stream.Write(header, 0, header.Length);
                    stream.Write(body, 0, body.Length);
                }
            }
        }

        sealed class TimeoutAfterFirstRead : IDurationClient
        {
            readonly VipPageClient client;
            int reads;
            internal TimeoutAfterFirstRead(VipPageClient client) { this.client = client; }

            public DurationReading Read(bool allowOcr)
            {
                if (Interlocked.Increment(ref reads) == 2) throw new TimeoutException("Synthetic scheduled website read timeout");
                return client.Read(allowOcr);
            }

            public InvokeResult Invoke(DurationReading expected, Func<bool> permitted)
            {
                return client.Invoke(expected, permitted);
            }
        }

        static void ReplaceDocument(VipPageClient client, AutomationElement root)
        {
            var before = client.Read(false);
            Assert(before.Verified && before.Document != null, "original document was not verified");
            ((InvokePattern)Find(root, "重新打开测试会员页").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Until(() => Has(root, "测试会员页已重新打开"));
            var after = client.Read(false);
            Assert(after.Verified && after.State == DurationState.Running && after.Document != null &&
                before.Handle == after.Handle && before.Pid == after.Pid &&
                !Automation.Compare(before.Document, after.Document),
                "the fixture did not replace the document in the same Chrome window");
        }

        static string FixtureFile()
        {
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "tests", "VipFixture.html"));
        }

        static void RunPage(string browser, string mode, Action<VipPageClient, AutomationElement> test, Uri address = null)
        {
            var baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            var page = new UriBuilder(address ?? new Uri(FixtureFile())) { Query = "mode=" + mode }.Uri;
            var profile = Path.Combine(baseDirectory, "test-data", "chromium-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(profile);
            var args = "--no-first-run --no-default-browser-check --disable-background-networking --disable-sync " +
                "--disable-default-apps --disable-extensions --disable-background-mode --disable-component-update " +
                "--disable-renderer-backgrounding --disable-backgrounding-occluded-windows --force-renderer-accessibility=complete " +
                "--window-size=960,650 --user-data-dir=\"" + profile + "\" --app=\"" + page.AbsoluteUri + "\"";
            if (address != null) args += " --no-proxy-server";
            using (var process = Process.Start(new ProcessStartInfo(browser, args) { WorkingDirectory = profile, UseShellExecute = false }))
            {
                try
                {
                    var client = new VipPageClient(browser, process.Id, page);
                    Until(() => client.Read(false).Document != null);
                    process.Refresh();
                    var root = AutomationElement.FromHandle(process.MainWindowHandle);
                    var mismatched = new VipPageClient(browser, process.Id, new UriBuilder(page) { Query = "mode=another" }.Uri);
                    Assert(mismatched.Read(false).Document == null, "unrecognized target URL matched");
                    test(client, root);
                    Console.WriteLine("PASS website fixture: " + mode);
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

        static AutomationElement Find(AutomationElement root, string name)
        {
            return root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
        }

        static bool Has(AutomationElement root, string name) { return Find(root, name) != null; }

        static void Until(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (!ready())
            {
                if (clock.ElapsedMilliseconds >= 9000) throw new InvalidOperationException("website window did not reach the expected condition");
                Thread.Sleep(160);
            }
        }

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
