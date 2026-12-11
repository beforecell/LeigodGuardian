using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LeigodGuardian
{
    internal sealed class GuardianForm : Form
    {
        static readonly Color Canvas = Color.FromArgb(243, 246, 251);
        static readonly Color Ink = Color.FromArgb(27, 42, 66);
        static readonly Color Muted = Color.FromArgb(76, 94, 119);
        static readonly Color Accent = Color.FromArgb(29, 86, 212);

        readonly LeigodClient client;
        readonly IDurationClient vipClient;
        readonly PauseWorker pauseWorker;
        readonly Func<bool, DurationReading> readStatus;
        readonly Func<DurationReading> readWebsiteStatus;
        readonly string configFile;
        readonly ActivityLog log;
        readonly GameMonitor monitor = new GameMonitor();
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem trayPause;
        readonly CheckBox automatic = new CheckBox(), start = new CheckBox(), ocr = new CheckBox(), website = new CheckBox();
        readonly NumericUpDown delay = new NumericUpDown();
        readonly Button pause, protect, games;
        readonly Label host, timerState, active, countdown, recent;
        readonly ListBox logBox = new ListBox();
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        Settings settings;
        DurationReading last;
        long nextRead;
        long workerSince;
        int generation;
        CancellationTokenSource pauseCancellation;
        bool busy, exiting, openedInTray;
        bool workerWarningIssued;
        string statusReadFailure;
        DurationReading deferredWindow;
        DurationReading countdownWebsitePage;
        long deferUntil;
        bool priorCounting;
        string lastNotice;
        long lastNoticeAt;

        internal GuardianForm(string data, bool trayAtLogin, LeigodClient client, Func<bool, DurationReading> readStatus = null,
            IDurationClient vipClient = null)
        {
            this.client = client;
            this.vipClient = vipClient ?? new VipPageClient();
            if (readStatus == null && vipClient == null) pauseWorker = new PauseWorker(Application.ExecutablePath);
            var worker = new StatusReader(Application.ExecutablePath);
            this.readStatus = readStatus ?? (allowOcr => client.ReadUnavailable() ?? worker.Read(allowOcr));
            readWebsiteStatus = vipClient == null ? (Func<DurationReading>)(() => worker.Read(false, website: true)) :
                () => vipClient.Read(false);
            configFile = Path.Combine(data, "settings.json");
            log = new ActivityLog(data);
            bool validConfig = true;
            try { settings = Settings.Load(configFile); }
            catch (Exception error)
            {
                if (!(error is System.Runtime.Serialization.SerializationException ||
                error is System.Xml.XmlException || error is IOException || error is UnauthorizedAccessException)) throw;
                settings = new Settings();
                validConfig = false;
            }
            settings.StartWithWindows = Startup.Enabled();

            Text = "雷神时长守护";
            AccessibleName = Text;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Canvas;
            ForeColor = Ink;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(756, 677);
            MinimumSize = new Size(630, 590);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(20, 12, 20, 15) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 228));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 105));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(layout);

            var header = TextLabel("雷神时长守护", 20, true);
            layout.Controls.Add(header, 0, 0);

            var status = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, Padding = new Padding(15, 8, 15, 8), BackColor = Color.White };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int n = 0; n < 5; n++) status.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
            host = StatusLine(status, 0, "雷神客户端");
            timerState = StatusLine(status, 1, "时长状态");
            active = StatusLine(status, 2, "监控游戏");
            countdown = StatusLine(status, 3, "自动暂停");
            recent = StatusLine(status, 4, "最近暂停");
            host.Text = "正在识别";
            timerState.Text = "正在读取";
            recent.Text = "本次启动后尚无记录";
            layout.Controls.Add(status, 0, 1);

            automatic.Text = "游戏退出后自动暂停";
            start.Text = "登录 Windows 后启动";
            ocr.Text = "OCR 辅助读取";
            website.Text = "使用官网会员页暂停";
            website.Checked = settings.UseOfficialWebsite;
            ocr.Enabled = !website.Checked;
            automatic.Checked = settings.Automatic;
            start.Checked = settings.StartWithWindows;
            ocr.Checked = settings.UseOcr;
            var options = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(4, 9, 0, 0), WrapContents = true };
            foreach (var box in new[] { automatic, start, ocr, website })
            {
                box.AutoSize = true;
                box.Margin = new Padding(3, 7, 14, 5);
                options.Controls.Add(box);
            }
            var delayRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 4, 5, 0) };
            var delayText = TextLabel("等待", 9, false);
            delayText.Dock = DockStyle.None;
            delayText.AutoSize = true;
            delayText.Margin = new Padding(0, 5, 4, 0);
            delay.AccessibleName = "自动暂停等待秒数";
            delay.Minimum = 1; delay.Maximum = 600; delay.Value = settings.DelaySeconds; delay.Width = 57;
            var seconds = TextLabel("秒", 9, false);
            seconds.Dock = DockStyle.None;
            seconds.AutoSize = true;
            seconds.Margin = new Padding(2, 5, 0, 0);
            delayRow.Controls.AddRange(new Control[] { delayText, delay, seconds });
            options.Controls.Add(delayRow);
            layout.Controls.Add(options, 0, 2);

            var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0), WrapContents = false };
            pause = Command("一键暂停", true);
            protect = Command("暂停后关闭雷神", false);
            games = Command("管理游戏", false);
            commands.Controls.AddRange(new Control[] { pause, protect, games });
            layout.Controls.Add(commands, 0, 3);

            var journal = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(12, 3, 12, 7), BackColor = Color.White };
            journal.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            journal.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            journal.Controls.Add(TextLabel("运行日志", 10, true), 0, 0);
            logBox.Dock = DockStyle.Fill;
            logBox.AccessibleName = "运行日志";
            logBox.BorderStyle = BorderStyle.None;
            logBox.ForeColor = Muted;
            logBox.HorizontalScrollbar = true;
            logBox.IntegralHeight = false;
            logBox.Items.AddRange(log.Recent().Cast<object>().ToArray());
            journal.Controls.Add(logBox, 0, 1);
            layout.Controls.Add(journal, 0, 4);

            var menu = new ContextMenuStrip();
            menu.Items.Add("打开面板", null, (sender, args) => OpenPanel());
            trayPause = new ToolStripMenuItem("一键暂停", null, (sender, args) => QueuePause(false, false));
            menu.Items.Add(trayPause);
            menu.Items.Add("退出守护工具", null, (sender, args) => { exiting = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "雷神时长守护", Visible = true, ContextMenuStrip = menu };
            tray.DoubleClick += (sender, args) => OpenPanel();
            tray.BalloonTipClicked += (sender, args) => OpenPanel();
            pause.Click += (sender, args) => QueuePause(false, false);
            protect.Click += (sender, args) =>
            {
                if (MessageBox.Show(this, "确认暂停成功后，向雷神请求关闭窗口。雷神可能显示自己的退出选项。", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
                    QueuePause(false, true);
            };
            games.Click += (sender, args) =>
            {
                AddLog("打开游戏管理");
                using (var editor = new GamesForm(settings.Games))
                {
                    if (editor.ShowDialog(this) != DialogResult.OK) return;
                    settings.Games = editor.Selection;
                    AddLog("已更新监控游戏，共 " + settings.Games.Count + " 项");
                    ChangeMonitoring();
                    UpdateGames();
                }
            };
            automatic.CheckedChanged += (sender, args) => { settings.Automatic = automatic.Checked; ChangeMonitoring(); };
            delay.ValueChanged += (sender, args) => { settings.DelaySeconds = (int)delay.Value; ChangeMonitoring(); };
            ocr.CheckedChanged += (sender, args) => { settings.UseOcr = ocr.Checked; nextRead = 0; ChangeMonitoring(); };
            website.CheckedChanged += (sender, args) =>
            {
                settings.UseOfficialWebsite = website.Checked;
                ocr.Enabled = !website.Checked;
                statusReadFailure = null;
                priorCounting = false;
                last = null;
                nextRead = 0;
                timerState.Text = website.Checked ? "正在检查 Chrome 中的雷神会员页" : "正在读取雷神客户端";
                AddLog(website.Checked ? "已选择官网会员页暂停" : "已选择雷神客户端暂停");
                ChangeMonitoring();
            };
            start.CheckedChanged += ChangeStartup;

            if (validConfig && !File.Exists(configFile)) Save();
            if (!validConfig) AddLog("设置文件无法解析，已使用安全默认值。保存设置时会写入修复后的配置。");
            AddLog("守护启动" + (String.IsNullOrEmpty(client.PackageVersion) ? "" : "，雷神安装版本 " + client.PackageVersion));
            UpdateGames();
            tick.Tick += (sender, args) => Tick();
            Shown += (sender, args) =>
            {
                if (openedInTray) { Hide(); Opacity = 1; }
                tick.Start();
                Tick();
            };
            Resize += (sender, args) => { if (WindowState == FormWindowState.Minimized) Hide(); };
            FormClosing += OnClosing;
            openedInTray = trayAtLogin;
            if (trayAtLogin) { ShowInTaskbar = false; Opacity = 0; }
        }

        internal static Label TextLabel(string text, float size, bool strong)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, ForeColor = strong ? Ink : Muted,
                Font = new Font("Microsoft YaHei UI", size, strong ? FontStyle.Bold : FontStyle.Regular) };
        }

        static Label StatusLine(TableLayoutPanel table, int row, string caption)
        {
            table.Controls.Add(TextLabel(caption, 9, false), 0, row);
            var value = TextLabel("", 10, true);
            value.AccessibleName = caption;
            value.TextChanged += (sender, args) => value.AccessibleName = caption + " " + value.Text;
            table.Controls.Add(value, 1, row);
            return value;
        }

        internal static Button Command(string text, bool primary)
        {
            var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(108, 36), Padding = new Padding(9, 1, 9, 1),
                BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink, FlatStyle = FlatStyle.Standard,
                Margin = new Padding(3, 4, 7, 3), UseVisualStyleBackColor = false };
            return button;
        }

        void OpenPanel()
        {
            ShowInTaskbar = true;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void OnClosing(object sender, FormClosingEventArgs args)
        {
            if (!exiting && args.CloseReason == CloseReason.UserClosing)
            {
                args.Cancel = true;
                Hide();
                return;
            }
            InvalidatePause();
            tick.Stop();
            tray.Visible = false;
            tray.Dispose();
            tick.Dispose();
        }

        void ChangeStartup(object sender, EventArgs args)
        {
            try
            {
                Startup.Set(start.Checked);
                settings.StartWithWindows = Startup.Enabled();
                Save();
                AddLog(settings.StartWithWindows ? "已启用开机启动" : "已关闭开机启动");
            }
            catch (Exception error)
            {
                if (!(error is UnauthorizedAccessException || error is IOException || error is System.Security.SecurityException)) throw;
                AddLog("开机启动设置失败");
                Notify("设置异常", "无法写入当前用户的启动项。", ToolTipIcon.Warning);
            }
            start.CheckedChanged -= ChangeStartup;
            start.Checked = settings.StartWithWindows;
            start.CheckedChanged += ChangeStartup;
        }

        void ChangeMonitoring()
        {
            InvalidatePause();
            deferredWindow = null;
            countdownWebsitePage = null;
            monitor.Reset();
            Save();
            Tick(false);
        }

        void InvalidatePause()
        {
            Interlocked.Increment(ref generation);
            if (pauseCancellation != null) pauseCancellation.Cancel();
        }

        void Save()
        {
            try { settings.Write(configFile); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                AddLog("设置无法写入，重启后可能恢复原设置");
                Notify("设置异常", "无法写入项目的 data 文件夹。", ToolTipIcon.Warning);
            }
        }

        void UpdateGames()
        {
            UpdateGames(ProcessSnapshot.Active(settings.Games, ProcessSnapshot.Capture()));
        }

        void UpdateGames(string[] running)
        {
            active.Text = settings.Games.Count == 0 ? "未设置，请打开「管理游戏」" :
                String.Join("、", settings.Games.Select(game => game.Name + (running.Contains(game.Name, StringComparer.OrdinalIgnoreCase) ? "（运行）" : "（未运行）")).Distinct());
            tray.Text = running.Length == 0 ? "雷神时长守护 · 无监控游戏运行" : "雷神时长守护 · 游戏监控中";
        }

        void Tick(bool read = true)
        {
            var running = ProcessSnapshot.Active(settings.Games, ProcessSnapshot.Capture());
            UpdateGames(running);
            if (deferredWindow != null && (running.Length > 0 || clock.ElapsedMilliseconds >= deferUntil))
            {
                AddLog(running.Length > 0 ? "监控游戏重新运行，取消待核实的暂停" : "雷神状态未能及时核实，暂停未发送");
                deferredWindow = null;
            }
            bool canDispatch = pause.Enabled && !waitingForRead &&
                (!settings.UseOfficialWebsite || !busy || countdownWebsitePage != null);
            var change = monitor.Tick(clock.Elapsed, running.Length > 0, settings.Automatic, settings.DelaySeconds, canDispatch);
            switch (change)
            {
                case MonitorEvent.Armed:
                    countdownWebsitePage = null;
                    if (!pause.Enabled || waitingForRead) InvalidatePause();
                    AddLog("检测到监控游戏，自动暂停已待命");
                    break;
                case MonitorEvent.Countdown:
                    countdownWebsitePage = settings.UseOfficialWebsite && CanBindWebsitePage(last) ? last : null;
                    if (settings.UseOfficialWebsite && countdownWebsitePage == null) nextRead = 0;
                    AddLog("监控游戏全部退出，开始等待 " + settings.DelaySeconds + " 秒");
                    break;
                case MonitorEvent.Cancelled:
                    countdownWebsitePage = null;
                    AddLog("监控游戏重新运行，已取消自动暂停");
                    break;
                case MonitorEvent.Due:
                    var expectedPage = countdownWebsitePage;
                    countdownWebsitePage = null;
                    if (!settings.UseOfficialWebsite || expectedPage != null)
                        QueuePause(true, false, expectedPage);
                    else
                    {
                        const string unverifiedPage = "未核实本轮官网会员页，暂停未发送。";
                        AddLog(unverifiedPage);
                        Notify("暂停未确认", unverifiedPage, ToolTipIcon.Warning);
                    }
                    break;
                case MonitorEvent.Expired:
                    countdownWebsitePage = null;
                    const string message = "自动暂停请求已超时，未发送暂停，请检查雷神时长。";
                    AddLog(message);
                    Notify("暂停未确认", message, ToolTipIcon.Warning);
                    break;
            }
            if (!pause.Enabled)
                countdown.Text = "正在核对雷神窗口和时长";
            else if (deferredWindow != null)
                countdown.Text = settings.UseOfficialWebsite ? "等待官网状态复核，暂停尚未发送" : "等待雷神状态复核，暂停尚未发送";
            else if (monitor.Deadline.HasValue)
                countdown.Text = Math.Max(0, Math.Ceiling((monitor.Deadline.Value - clock.Elapsed).TotalSeconds)).ToString(CultureInfo.InvariantCulture) + " 秒后暂停";
            else if (!settings.Automatic) countdown.Text = "已关闭";
            else if (settings.Games.Count == 0) countdown.Text = "等待添加监控游戏";
            else countdown.Text = monitor.HasGameSession ? "等待游戏退出" : "等待监控游戏启动";

            if (busy && !workerWarningIssued && clock.ElapsedMilliseconds - workerSince > 16000)
            {
                workerWarningIssued = true;
                timerState.Text = "雷神未及时响应，守护仍在等待";
                AddLog("监控异常 · 雷神界面操作未及时返回");
                Notify("监控异常", "雷神界面未及时响应，请检查主窗口。", ToolTipIcon.Warning);
            }
            if (read && !busy && clock.ElapsedMilliseconds >= nextRead) QueueRead();
        }

        static bool CanBindWebsitePage(DurationReading reading)
        {
            return reading != null && reading.DocumentRuntimeId != null &&
                reading.DocumentRuntimeId.Length > 0 &&
                (reading.State == DurationState.WebsiteOffscreen ||
                    reading.Verified && (reading.State == DurationState.Running || reading.State == DurationState.Paused));
        }

        static string GetWebsiteVisibilityReason(DurationReading expected, DurationReading reading)
        {
            if (reading.State == DurationState.WebsiteOffscreen && expected.SameWindow(reading))
                return "官网状态栏在视口外";

            if (reading.State == DurationState.Unknown && reading.DocumentRuntimeId == null &&
                expected.Handle != IntPtr.Zero && expected.Pid > 0 &&
                Native.Pid(expected.Handle) == expected.Pid && Native.IsIconic(expected.Handle))
                return "官网浏览器已最小化";

            return null;
        }

        async void QueueRead()
        {
            busy = true;
            workerSince = clock.ElapsedMilliseconds;
            workerWarningIssued = false;
            DurationReading reading = null;
            bool withWebsite = settings.UseOfficialWebsite;
            int revision = Volatile.Read(ref generation);
            try
            {
                bool withOcr = settings.UseOcr;
                reading = await Task.Run(() => withWebsite ? readWebsiteStatus() : readStatus(withOcr));
                if (withWebsite != settings.UseOfficialWebsite || IsDisposed) return;
                statusReadFailure = null;
                if (withWebsite && countdownWebsitePage == null && monitor.Deadline.HasValue &&
                    revision == Volatile.Read(ref generation) && CanBindWebsitePage(reading))
                    countdownWebsitePage = reading;
                Display(reading, withWebsite);
            }
            catch (Exception error)
            {
                if (withWebsite != settings.UseOfficialWebsite || IsDisposed) return;
                statusReadFailure = error is TimeoutException ? "雷神界面读取超时" : "雷神界面读取失败";
                ReadFailed(error);
            }
            finally
            {
                busy = false;
                nextRead = withWebsite == settings.UseOfficialWebsite ? clock.ElapsedMilliseconds + 12000 : 0;
            }

            if (IsDisposed || deferredWindow == null || reading == null) return;
            var expectedWindow = deferredWindow;
            if (withWebsite && reading.DocumentRuntimeId == null) return;
            if (!expectedWindow.SameWindow(reading))
            {
                deferredWindow = null;
                AddLog(withWebsite ? "等待期间雷神窗口或会员页已变化，本次暂停取消" :
                    "等待期间雷神窗口已变化，本次暂停取消");
            }
            else if (clock.ElapsedMilliseconds < deferUntil && reading.Verified &&
                (reading.State == DurationState.Running || reading.State == DurationState.Paused))
            {
                deferredWindow = null;
                QueuePause(true, false, expectedWindow, allowDefer: false);
            }
        }

        async void QueuePause(bool automaticAction, bool closeAction, DurationReading expectedWindow = null, bool allowDefer = true)
        {
            if (busy && !pause.Enabled) { AddLog("暂停正在处理中，已合并重复请求"); return; }
            if (busy)
            {
                if (waitingForRead) return;
                waitingForRead = true;
                int requested = Volatile.Read(ref generation);
                while (busy && pause.Enabled && !IsDisposed && requested == Volatile.Read(ref generation))
                    await Task.Delay(180);
                waitingForRead = false;
                if (busy || IsDisposed || requested != Volatile.Read(ref generation)) return;
            }

            bool withWebsite = settings.UseOfficialWebsite && !closeAction;
            if (statusReadFailure != null && (!closeAction || !settings.UseOfficialWebsite))
            {
                if (automaticAction && allowDefer && settings.Automatic)
                {
                    if (withWebsite)
                    {
                        deferredWindow = CanBindWebsitePage(expectedWindow) ? expectedWindow : null;
                    }
                    else
                    {
                        var target = client.Locate();
                        deferredWindow = target.Item1 != IntPtr.Zero && target.Item2 > 0 ?
                            new DurationReading(DurationState.Unknown, "", handle: target.Item1, pid: target.Item2) : null;
                    }
                    if (deferredWindow != null) deferUntil = clock.ElapsedMilliseconds + 30000;
                }
                string reason = statusReadFailure + "，暂停未发送";
                recent.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + reason;
                AddLog(reason);
                Notify("暂停未确认", deferredWindow == null ? reason : reason + "，将在 30 秒内恢复检查。", ToolTipIcon.Warning);
                return;
            }

            bool noGameRequired = automaticAction || closeAction;
            Game[] gamesToCheck = settings.Games.ToArray();
            if (noGameRequired && ProcessSnapshot.Active(gamesToCheck, ProcessSnapshot.Capture()).Length > 0)
            {
                AddLog("仍有监控游戏运行，暂停已取消");
                return;
            }
            if (!noGameRequired && ProcessSnapshot.Active(gamesToCheck, ProcessSnapshot.Capture()).Length > 0)
            {
                if (MessageBox.Show(this, "监控游戏仍在运行。暂停时长可能中断加速，确定继续吗？", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                if (busy || IsDisposed) return;
            }

            deferredWindow = null;
            busy = true;
            workerSince = clock.ElapsedMilliseconds;
            workerWarningIssued = false;
            pause.Enabled = protect.Enabled = trayPause.Enabled = false;
            string trigger = closeAction ? "关闭保护" : (automaticAction ? "自动暂停" : "手动暂停");
            int revision = Volatile.Read(ref generation);
            Func<bool> permitted = () => revision == Volatile.Read(ref generation) &&
                (!noGameRequired || ProcessSnapshot.Active(gamesToCheck, ProcessSnapshot.Capture()).Length == 0);

            try
            {
                AddLog(trigger + "开始核对雷神状态");
                bool withOcr = settings.UseOcr && !withWebsite;
                IDurationClient target = withWebsite ? vipClient : client;
                bool recheckHiddenWindow = automaticAction && !withWebsite;
                PauseResult result;
                if (pauseWorker == null)
                {
                    result = await Task.Run(() => new PauseOperation(target).Run(permitted, withOcr,
                        recheckHiddenWindow: recheckHiddenWindow, expectedWindow: expectedWindow));
                }
                else
                {
                    pauseCancellation = new CancellationTokenSource();
                    var token = pauseCancellation.Token;
                    var request = new PauseRequest
                    {
                        Website = withWebsite,
                        Ocr = withOcr,
                        RecheckHidden = recheckHiddenWindow,
                        GamesThatMustBeStopped = noGameRequired ? gamesToCheck : null,
                        ExpectedPid = expectedWindow == null ? 0 : expectedWindow.Pid,
                        ExpectedHandle = expectedWindow == null ? 0 : expectedWindow.Handle.ToInt64(),
                        ExpectedDocumentRuntimeId = expectedWindow == null ? null : expectedWindow.DocumentRuntimeId
                    };
                    result = await Task.Run(() => pauseWorker.Run(request, token));
                }
                if (IsDisposed) return;
                if (withWebsite == settings.UseOfficialWebsite)
                    Display(result.Reading, withWebsite);
                if (withWebsite && automaticAction && allowDefer && settings.Automatic &&
                    result.Code == PauseResultCode.Unsafe && expectedWindow != null && result.Reading != null)
                {
                    string reason = GetWebsiteVisibilityReason(expectedWindow, result.Reading);
                    if (reason != null && permitted())
                    {
                        deferredWindow = expectedWindow;
                        deferUntil = clock.ElapsedMilliseconds + 30000;
                        result = new PauseResult(result.Code, reason + "，暂停未发送。30 秒内将复查同一会员页。", result.Reading);
                    }
                }
                recent.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + result.Message;
                AddLog(trigger + " · " + result.Message);
                bool success = result.Code == PauseResultCode.Success || result.Code == PauseResultCode.AlreadyPaused;
                if (success) Notify("暂停确认", result.Message, ToolTipIcon.Info);
                else if (result.Code != PauseResultCode.Cancelled) Notify("暂停未确认", result.Message, ToolTipIcon.Warning);

                if (closeAction && success && result.Reading != null)
                {
                    var reading = await Task.Run(() => readStatus(false));
                    if (IsDisposed) return;
                    if (reading.State == DurationState.Paused && reading.Verified && reading.SameWindow(result.Reading) &&
                        permitted() && Native.Pid(reading.Handle) == reading.Pid && client.IsClientProcess(reading.Pid) &&
                        Native.IsWindowVisible(reading.Handle) && Native.PostMessage(reading.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero))
                        AddLog("时长已核对，已向雷神发送普通关闭请求");
                    else
                    {
                        AddLog("时长已核对，雷神窗口关闭请求未发送");
                        Notify("关闭保护", "雷神关闭请求未发送，请在客户端核对时长后自行关闭。", ToolTipIcon.Warning);
                    }
                }
            }
            catch (Exception error) { ReadFailed(error); }
            finally
            {
                if (pauseCancellation != null)
                {
                    pauseCancellation.Dispose();
                    pauseCancellation = null;
                }
                busy = false;
                if (!IsDisposed) pause.Enabled = protect.Enabled = trayPause.Enabled = true;
                nextRead = clock.ElapsedMilliseconds + 12000;
            }
        }

        bool waitingForRead;

        void Display(DurationReading reading, bool withWebsite = false)
        {
            if (reading == null || IsDisposed) return;
            var state = reading.State;
            var desktop = withWebsite ? client.ReadUnavailable() : reading;
            string installedVersion = String.IsNullOrEmpty(client.PackageVersion) ? "" : "  ·  v" + client.PackageVersion;
            host.Text = (desktop == null ? "已检测到主窗口" :
                desktop.State == DurationState.NotRunning ? "未运行" :
                desktop.State == DurationState.Hidden ? "已运行 · 窗口不可读" : "已检测到主窗口") + installedVersion;
            string caption;
            switch (state)
            {
                case DurationState.Running: caption = "计时中"; break;
                case DurationState.Paused: caption = "已暂停"; break;
                case DurationState.LoggedOut: caption = "可见登录入口"; break;
                case DurationState.CloseDialog: caption = "等待关闭选择"; break;
                case DurationState.PauseDialog: caption = "等待暂停确认"; break;
                case DurationState.NotRunning: caption = "等待雷神启动"; break;
                default: caption = "未确认"; break;
            }
            timerState.Text = withWebsite ? "官网 · " + caption + (reading.Verified ? "" : " · " + reading.Detail) :
                caption + (reading.Verified ? "  ·  已读取雷神控件" : "  ·  " + reading.Detail);
            if (last == null || state != last.State || reading.Verified != last.Verified) AddLog(caption + " · " + reading.Detail);
            if (!withWebsite && priorCounting && (state == DurationState.CloseDialog || state == DurationState.Hidden || state == DurationState.NotRunning))
            {
                Notify("雷神关闭提醒", "上次读到计时仍在运行。请确认时长已经暂停。", ToolTipIcon.Warning);
                priorCounting = false;
            }
            if (!withWebsite && state == DurationState.Running && reading.Verified) priorCounting = true;
            if (state == DurationState.Paused && reading.Verified) priorCounting = false;
            last = reading;
        }

        void ReadFailed(Exception error)
        {
            if (IsDisposed) return;
            AddLog("监控异常 · " + error.GetType().Name);
            timerState.Text = "读取失败，请检查雷神主窗口";
            Notify("监控异常", "无法读取雷神状态，请检查主窗口。", ToolTipIcon.Warning);
        }

        void AddLog(string message)
        {
            string line = log.Add(message);
            if (IsDisposed) return;
            if (logBox.Items.Count >= 150) logBox.Items.RemoveAt(0);
            logBox.Items.Add(line);
            logBox.TopIndex = logBox.Items.Count - 1;
        }

        void Notify(string title, string message, ToolTipIcon icon)
        {
            if (IsDisposed) return;
            if (message == lastNotice && clock.ElapsedMilliseconds - lastNoticeAt < 120000) return;
            lastNotice = message;
            lastNoticeAt = clock.ElapsedMilliseconds;
            tray.ShowBalloonTip(4500, title, message, icon);
        }
    }
}
