using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class Fixture : Form
{
    readonly string eventLog;
    readonly string mode;
    readonly Button header = new Button();
    readonly Label prompt = new Label();
    readonly Button confirm = new Button();

    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [STAThread]
    static int Main(string[] args)
    {
        if (args[0] == "--game" || args[0] == "--crash")
        {
            Thread.Sleep(Int32.Parse(args[1]));
            return args[0] == "--crash" ? 73 : 0;
        }
        if (args[0] == "Dpi96") SetThreadDpiAwarenessContext(new IntPtr(-1));
        Application.EnableVisualStyles();
        Application.Run(new Fixture(args[0], args[1]));
        return 0;
    }

    Fixture(string mode, string eventLog)
    {
        this.eventLog = eventLog;
        this.mode = mode;
        Text = "雷神测试窗口";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = mode == "Small" ? new Size(550, 360) : new Size(855, 548);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 10);
        header.Height = 40;
        header.Width = 122;
        header.Top = 18;
        header.Left = ClientSize.Width - 164;
        header.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        header.Text = mode == "Paused" ? "开启时长" : mode == "LoggedOut" ? "登录/注册" : "暂停时长";
        bool ignoreFirstPause = mode == "IgnoreOnce";
        header.Click += (sender, args) =>
        {
            if (header.Text != "暂停时长") { Record("unsafe"); return; }
            Record("pause");
            if (ignoreFirstPause) { ignoreFirstPause = false; return; }
            if (mode == "Ignore") return;
            if (mode == "Network")
            {
                prompt.Text = "网络异常";
                prompt.Visible = true;
                return;
            }
            if (mode == "Confirm")
            {
                header.Visible = false;
                prompt.Visible = confirm.Visible = true;
                return;
            }
            header.Text = "开启时长";
        };
        Controls.Add(header);
        prompt.AutoSize = false;
        prompt.TextAlign = ContentAlignment.MiddleCenter;
        prompt.Text = "确定要暂停时长吗？";
        prompt.SetBounds(ClientSize.Width / 2 - 128, ClientSize.Height / 2 - 60, 255, 40);
        prompt.Visible = false;
        Controls.Add(prompt);
        confirm.Text = "确认暂停";
        confirm.SetBounds(ClientSize.Width / 2 - 70, ClientSize.Height / 2, 140, 38);
        confirm.Visible = false;
        confirm.Click += (sender, args) =>
        {
            Record("confirm");
            prompt.Visible = confirm.Visible = false;
            header.Text = "开启时长";
            header.Visible = true;
        };
        Controls.Add(confirm);
        if (mode == "Duplicate" || mode == "Conflict")
        {
            var other = new Button { Text = mode == "Duplicate" ? "暂停时长" : "恢复时长" };
            other.SetBounds(header.Left - 130, 18, 122, 40);
            other.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            other.Click += (sender, args) => Record("unsafe");
            Controls.Add(other);
        }
        if (mode == "CloseDialog")
        {
            header.Visible = false;
            prompt.Text = "最小化到托盘";
            confirm.Text = "退出";
            prompt.Visible = confirm.Visible = true;
        }
        if (mode == "Ocr")
        {
            header.Visible = false;
            var visual = new Label { Text = "暂停时长", AutoSize = false, Font = new Font("Microsoft YaHei UI", 20),
                TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.White };
            visual.SetBounds(ClientSize.Width - 230, 22, 190, 62);
            Controls.Add(visual);
        }
        Shown += (sender, args) =>
        {
            if (mode == "Minimized") WindowState = FormWindowState.Minimized;
            if (mode == "Hidden") Hide();
            File.WriteAllText(eventLog + ".ready", Handle.ToInt64().ToString());
        };
        FormClosing += (sender, args) => Record("closed");
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x8001)
        {
            WindowState = FormWindowState.Normal;
            Show();
            return;
        }
        base.WndProc(ref message);
    }

    void Record(string line)
    {
        using (var stream = new FileStream(eventLog, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        using (var writer = new StreamWriter(stream)) writer.WriteLine(line);
    }
}