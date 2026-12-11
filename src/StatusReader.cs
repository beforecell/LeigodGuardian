using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace LeigodGuardian
{
    internal sealed class StatusReader
    {
        internal const string Command = "--read-status";
        internal const string OcrArgument = "--ocr";
        internal const string WebsiteArgument = "--vip";
        const int Deadline = 8000;
        readonly string executable;
        readonly int timeoutMilliseconds;

        internal StatusReader(string executable, int timeoutMilliseconds = Deadline)
        {
            this.executable = executable;
            this.timeoutMilliseconds = timeoutMilliseconds;
        }

        internal static bool IsWorker(string[] args)
        {
            return (args.Length == 1 || (args.Length == 2 && (args[1] == OcrArgument || args[1] == WebsiteArgument))) && args[0] == Command;
        }

        internal static int RunWorker(bool allowOcr, bool website)
        {
            int result = 1;
            var statusThread = new Thread(() =>
            {
                try
                {
                    IDurationClient target = website ? (IDurationClient)new VipPageClient() : new LeigodClient();
                    Console.WriteLine(Encode(target.Read(allowOcr)));
                    result = 0;
                }
                catch (Exception error) { Console.Error.WriteLine(error.GetType().Name); }
            }) { IsBackground = true };
            statusThread.SetApartmentState(ApartmentState.MTA);
            statusThread.Start();
            // Also exit if the parent application closes while this read is blocked.
            return statusThread.Join(Deadline + 500) ? result : 2;
        }

        internal DurationReading Read(bool allowOcr, bool website = false)
        {
            var arguments = website ? Command + " " + WebsiteArgument : (allowOcr ? Command + " " + OcrArgument : Command);
            var start = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            using (var worker = Process.Start(start))
            {
                var output = worker.StandardOutput.ReadToEndAsync();
                if (!worker.WaitForExit(timeoutMilliseconds))
                {
                    // This process only reads. It can never send a pause or close message.
                    try { worker.Kill(); }
                    catch (InvalidOperationException) { }
                    worker.WaitForExit(1000);
                    throw new TimeoutException("Timed out reading the acceleration client");
                }
                if (worker.ExitCode == 2) throw new TimeoutException("The read-only status helper expired");
                if (worker.ExitCode != 0) throw new IOException("Read-only status helper exited with an error");
                return Decode(output.GetAwaiter().GetResult().Trim());
            }
        }

        internal static string Encode(DurationReading reading)
        {
            var response = String.Join("|",
                ((int)reading.State).ToString(CultureInfo.InvariantCulture),
                reading.Verified ? "1" : "0",
                reading.Handle.ToInt64().ToString(CultureInfo.InvariantCulture),
                reading.Pid.ToString(CultureInfo.InvariantCulture),
                Convert.ToBase64String(Encoding.UTF8.GetBytes(reading.Detail ?? "")));
            if (reading.DocumentRuntimeId != null && reading.DocumentRuntimeId.Length > 0)
                response += "|" + String.Join(",", reading.DocumentRuntimeId
                    .Select(id => id.ToString(CultureInfo.InvariantCulture)));
            return response;
        }

        internal static DurationReading Decode(string output)
        {
            string[] fields = output.Split('|');
            int state, pid;
            long handle;
            if ((fields.Length != 5 && fields.Length != 6) ||
                !Int32.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out state) ||
                !Enum.IsDefined(typeof(DurationState), state) || (fields[1] != "0" && fields[1] != "1") ||
                !Int64.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out handle) ||
                !Int32.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid))
                throw new IOException("Invalid read-only status response");
            int[] documentRuntimeId = null;
            if (fields.Length == 6)
            {
                var values = fields[5].Split(',');
                documentRuntimeId = new int[values.Length];
                for (int i = 0; i < values.Length; i++)
                    if (!Int32.TryParse(values[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out documentRuntimeId[i]))
                        throw new IOException("Invalid website document identity");
            }
            return new DurationReading((DurationState)state, Encoding.UTF8.GetString(Convert.FromBase64String(fields[4])),
                fields[1] == "1", new IntPtr(handle), pid, documentRuntimeId: documentRuntimeId);
        }
    }
}
