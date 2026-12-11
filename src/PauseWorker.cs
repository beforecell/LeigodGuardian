using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace LeigodGuardian
{
    [DataContract]
    internal sealed class PauseRequest
    {
        [DataMember] public int ParentPid;
        [DataMember] public string CancellationName;
        [DataMember] public bool Website;
        [DataMember] public bool Ocr;
        [DataMember] public bool RecheckHidden;
        [DataMember] public Game[] GamesThatMustBeStopped;
        [DataMember] public int ExpectedPid;
        [DataMember] public long ExpectedHandle;
        [DataMember] public int[] ExpectedDocumentRuntimeId;
    }

    internal sealed class PauseWorker
    {
        internal const string Command = "--pause-worker";
        const int Deadline = 25000;
        const string CancellationPrefix = @"Local\LeigodGuardian.Pause.";
        readonly string executable;
        readonly int timeoutMilliseconds;

        internal PauseWorker(string executable, int timeoutMilliseconds = Deadline)
        {
            this.executable = executable;
            this.timeoutMilliseconds = timeoutMilliseconds;
        }

        internal PauseResult Run(PauseRequest request, CancellationToken canceled)
        {
            if (canceled.IsCancellationRequested) return new PauseResult(PauseResultCode.Cancelled, "暂停已取消", null);
            using (var parent = Process.GetCurrentProcess()) request.ParentPid = parent.Id;
            request.CancellationName = CancellationPrefix + Guid.NewGuid().ToString("N");
            using (var cancel = new EventWaitHandle(false, EventResetMode.ManualReset, request.CancellationName))
            using (canceled.Register(() => cancel.Set()))
            {
                var start = new ProcessStartInfo(executable, Command)
                {
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var worker = Process.Start(start))
                {
                    var output = worker.StandardOutput.ReadToEndAsync();
                    using (var stream = new MemoryStream())
                    {
                        new DataContractJsonSerializer(typeof(PauseRequest)).WriteObject(stream, request);
                        worker.StandardInput.WriteLine(Convert.ToBase64String(stream.ToArray()));
                    }
                    worker.StandardInput.Close();
                    if (!worker.WaitForExit(timeoutMilliseconds))
                    {
                        cancel.Set();
                        // Stop only the helper we started, never Chrome or the acceleration client.
                        try { worker.Kill(); }
                        catch (InvalidOperationException) { }
                        worker.WaitForExit(1000);
                        return Timeout();
                    }

                    if (worker.ExitCode == 2) return Timeout();
                    if (worker.ExitCode != 0) return FailedResponse();
                    try { return Decode(output.GetAwaiter().GetResult().Trim()); }
                    catch (FormatException) { return FailedResponse(); }
                    catch (IOException) { return FailedResponse(); }
                }
            }
        }

        internal static int RunWorker(Func<PauseRequest, IDurationClient> makeClient = null)
        {
            int result = 1;
            var thread = new Thread(() =>
            {
                try
                {
                    PauseRequest request;
                    using (var stream = new MemoryStream(Convert.FromBase64String(Console.ReadLine())))
                        request = (PauseRequest)new DataContractJsonSerializer(typeof(PauseRequest)).ReadObject(stream);
                    Guid id;
                    if (request == null || request.ParentPid <= 0 || request.CancellationName == null ||
                        !request.CancellationName.StartsWith(CancellationPrefix, StringComparison.Ordinal) ||
                        !Guid.TryParseExact(request.CancellationName.Substring(CancellationPrefix.Length), "N", out id)) return;

                    using (var parent = Process.GetProcessById(request.ParentPid))
                    using (var cancel = EventWaitHandle.OpenExisting(request.CancellationName))
                    {
                        Func<bool> permitted = () => !cancel.WaitOne(0) && !parent.HasExited &&
                            (request.GamesThatMustBeStopped == null ||
                                ProcessSnapshot.Active(request.GamesThatMustBeStopped, ProcessSnapshot.Capture()).Length == 0);
                        var target = makeClient != null ? makeClient(request) :
                            request.Website ? (IDurationClient)new VipPageClient() : new LeigodClient();
                        var expected = request.ExpectedHandle == 0 ? null : new DurationReading(DurationState.Unknown,
                            "", handle: new IntPtr(request.ExpectedHandle), pid: request.ExpectedPid,
                            documentRuntimeId: request.ExpectedDocumentRuntimeId);
                        var attempt = new PauseOperation(target).Run(permitted, request.Ocr, request.RecheckHidden, expected);
                        Console.WriteLine(Encode(attempt));
                        result = 0;
                    }
                }
                catch (Exception error) { Console.Error.WriteLine(error.GetType().Name); }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            return thread.Join(Deadline + 1000) ? result : 2;
        }

        static PauseResult Timeout()
        {
            return new PauseResult(PauseResultCode.Unverified,
                "雷神暂停操作超时，可能已发送，守护不会重发本次请求。请核对时长状态。", null);
        }

        static PauseResult FailedResponse()
        {
            return new PauseResult(PauseResultCode.Unverified,
                "没有收到暂停操作的可靠结果，请打开雷神确认时长状态。", null);
        }

        static string Encode(PauseResult result)
        {
            return ((int)result.Code).ToString(CultureInfo.InvariantCulture) + "|" +
                Convert.ToBase64String(Encoding.UTF8.GetBytes(result.Message)) + "|" +
                (result.Reading == null ? "" : StatusReader.Encode(result.Reading));
        }

        static PauseResult Decode(string output)
        {
            string[] fields = output.Split(new[] { '|' }, 3);
            int code;
            if (fields.Length != 3 || !Int32.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out code) ||
                !Enum.IsDefined(typeof(PauseResultCode), code)) throw new IOException("Invalid pause helper response");
            return new PauseResult((PauseResultCode)code, Encoding.UTF8.GetString(Convert.FromBase64String(fields[1])),
                String.IsNullOrEmpty(fields[2]) ? null : StatusReader.Decode(fields[2]));
        }
    }
}
