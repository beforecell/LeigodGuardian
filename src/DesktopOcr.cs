using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Windows.Globalization;
using Windows.Foundation;
using Point = System.Drawing.Point;
using System.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace LeigodGuardian
{
    internal sealed class DesktopOcr
    {
        OcrEngine engine;
        bool initialized;
        long nextRead;
        IntPtr lastWindow;

        static T Resolve<T>(IAsyncOperation<T> operation)
        {
            var done = new ManualResetEventSlim();
            try
            {
                operation.Completed = (sender, status) =>
                {
                    try { done.Set(); }
                    catch (ObjectDisposedException) { }
                };
                if (!done.Wait(2500))
                {
                    operation.Cancel();
                    throw new InvalidOperationException("Windows OCR timeout");
                }
                return operation.GetResults();
            }
            finally { done.Dispose(); }
        }

        internal string Read(IntPtr window, Rectangle bounds, bool throttled)
        {
            if (throttled && lastWindow == window && Monotonic.Milliseconds < nextRead) return "";
            if (Native.GetForegroundWindow() != window || bounds.Width < 300 || bounds.Height < 70) return "";
            Rectangle screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            if (!screen.Contains(bounds) || bounds.Width > OcrEngine.MaxImageDimension ||
                bounds.Height > OcrEngine.MaxImageDimension) return "";

            // Read only the active client region. Keep its pixels and strings in memory.
            for (int row = 0; row <= 2; row++)
                for (int column = 0; column <= 4; column++)
                {
                    var point = new Point(bounds.Left + 2 + (bounds.Width - 5) * column / 4,
                        bounds.Top + 2 + (bounds.Height - 5) * row / 2);
                    if (Native.GetAncestor(Native.WindowFromPoint(point), 2) != window) return "";
                }
            lastWindow = window;
            nextRead = Monotonic.Milliseconds + 12000;
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                if (Native.GetForegroundWindow() != window) return "";
                return Recognize(bitmap);
            }
        }

        internal string Recognize(Bitmap bitmap)
        {
            if (!initialized)
            {
                initialized = true;
                engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans"));
            }
            if (engine == null) return "";
            using (var bytes = new MemoryStream())
            using (var buffer = new InMemoryRandomAccessStream())
            {
                bitmap.Save(bytes, ImageFormat.Png);
                using (var writer = new DataWriter(buffer))
                {
                    writer.WriteBytes(bytes.ToArray());
                    Resolve<uint>(writer.StoreAsync());
                    writer.DetachStream();
                }
                buffer.Seek(0);
                var decoder = Resolve(BitmapDecoder.CreateAsync(buffer));
                using (var software = Resolve(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore)))
                {
                    var result = Resolve(engine.RecognizeAsync(software));
                    return result.Text;
                }
            }
        }
    }

    internal static class Monotonic
    {
        static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        internal static long Milliseconds { get { return Clock.ElapsedMilliseconds; } }
    }
}