using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LeigodGuardian
{
    internal sealed class GamesForm : Form
    {
        readonly ListBox configured = new ListBox();
        readonly ListBox discovered = new ListBox();
        readonly CheckBox suggestOnly = new CheckBox();
        readonly TextBox name = new TextBox();
        readonly Button refresh, add;
        readonly Label status;
        List<Game> candidates = new List<Game>();
        internal List<Game> Selection { get; private set; }

        internal GamesForm(IEnumerable<Game> games)
        {
            Selection = new List<Game>(games);
            Text = "管理监控游戏";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(735, 530);
            MinimumSize = new Size(625, 490);
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(12) };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            columns.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            columns.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            columns.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            columns.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            columns.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            Controls.Add(columns);

            columns.Controls.Add(GuardianForm.TextLabel("运行中的进程", 10, true), 0, 0);
            columns.Controls.Add(GuardianForm.TextLabel("监控列表", 10, true), 1, 0);
            discovered.Dock = configured.Dock = DockStyle.Fill;
            discovered.IntegralHeight = configured.IntegralHeight = false;
            discovered.HorizontalScrollbar = configured.HorizontalScrollbar = true;
            discovered.SelectionMode = SelectionMode.MultiExtended;
            configured.SelectionMode = SelectionMode.MultiExtended;
            discovered.AccessibleName = "运行中的进程";
            configured.AccessibleName = "监控列表";
            columns.Controls.Add(discovered, 0, 1);
            columns.Controls.Add(configured, 1, 1);

            var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            refresh = GuardianForm.Command("刷新", false);
            refresh.MinimumSize = new Size(67, 35);
            suggestOnly.Text = "只显示识别到的游戏";
            suggestOnly.AutoSize = true;
            suggestOnly.Margin = new Padding(4, 12, 3, 0);
            suggestOnly.Checked = true;
            filters.Controls.Add(refresh);
            filters.Controls.Add(suggestOnly);
            columns.Controls.Add(filters, 0, 2);
            var edit = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            add = GuardianForm.Command("加入监控", true);
            var remove = GuardianForm.Command("移除所选", false);
            edit.Controls.Add(add);
            edit.Controls.Add(remove);
            columns.Controls.Add(edit, 1, 2);

            var manual = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            var nameLabel = GuardianForm.TextLabel("进程名", 9, false);
            nameLabel.Dock = DockStyle.None; nameLabel.AutoSize = true; nameLabel.Margin = new Padding(3, 10, 2, 0);
            name.AccessibleName = "手动添加的进程名";
            name.Width = 205;
            name.Margin = new Padding(4, 8, 4, 2);
            var append = GuardianForm.Command("按名称添加", false);
            var browse = GuardianForm.Command("选择 EXE…", false);
            manual.Controls.AddRange(new Control[] { nameLabel, name, append, browse });
            columns.Controls.Add(manual, 0, 3);
            columns.SetColumnSpan(manual, 2);
            status = GuardianForm.TextLabel("已识别游戏可选中后加入监控。", 9, false);
            columns.Controls.Add(status, 0, 4);
            columns.SetColumnSpan(status, 2);

            var finish = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var save = GuardianForm.Command("保存", true);
            var cancel = GuardianForm.Command("取消", false);
            save.DialogResult = DialogResult.OK; cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            finish.Controls.Add(save); finish.Controls.Add(cancel);
            columns.Controls.Add(finish, 0, 5);
            columns.SetColumnSpan(finish, 2);

            refresh.Click += async (sender, args) => await RefreshList();
            suggestOnly.CheckedChanged += (sender, args) => ShowCandidates();
            add.Click += (sender, args) => Add(discovered.SelectedItems.Cast<Game>().ToArray());
            discovered.DoubleClick += (sender, args) => Add(discovered.SelectedItems.Cast<Game>().ToArray());
            remove.Click += (sender, args) =>
            {
                foreach (Game game in configured.SelectedItems.Cast<Game>().ToArray()) Selection.Remove(game);
                ShowConfigured();
            };
            append.Click += (sender, args) => AddName();
            name.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                AddName();
            };
            browse.Click += (sender, args) =>
            {
                using (var dialog = new OpenFileDialog { Filter = "应用程序 (*.exe)|*.exe", CheckFileExists = true, RestoreDirectory = true, Title = "选择游戏可执行文件" })
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        Add(new[] { new Game { Name = Path.GetFileNameWithoutExtension(dialog.FileName), Image = dialog.FileName } });
                }
            };
            ShowConfigured();
            Shown += async (sender, args) => await RefreshList();
        }

        async Task RefreshList()
        {
            refresh.Enabled = false;
            status.Text = "正在扫描当前用户会话中的进程…";
            try
            {
                var captured = await Task.Run(() => ProcessSnapshot.Capture()
                    .Select(process => new Game { Name = process.Name, Image = Native.ImagePath(process.Id) })
                    .Where(game => !String.IsNullOrEmpty(game.Image) && !game.Name.StartsWith("leigod", StringComparison.OrdinalIgnoreCase))
                    .GroupBy(game => game.Image, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
                    .OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase).ToList());
                if (IsDisposed) return;
                candidates = captured;
                ShowCandidates();
            }
            catch (Exception error)
            {
                if (!IsDisposed) status.Text = "扫描失败  ·  " + error.GetType().Name;
            }
            finally { if (!IsDisposed) refresh.Enabled = true; }
        }

        void ShowCandidates()
        {
            discovered.Items.Clear();
            var list = suggestOnly.Checked ? candidates.Where(game => ProcessSnapshot.GameCandidate(game.Name, game.Image)) : candidates;
            discovered.Items.AddRange(list.Cast<object>().ToArray());
            status.Text = discovered.Items.Count > 0 ? "选中运行中的游戏，再加入监控。" :
                "暂无匹配。可显示全部进程、选择 EXE 或手动输入进程名。";
        }

        void ShowConfigured()
        {
            configured.Items.Clear();
            configured.Items.AddRange(Selection.Cast<object>().ToArray());
        }

        void AddName()
        {
            string input = name.Text.Trim();
            string value = input.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? input.Substring(0, input.Length - 4) : input;
            if (value.Length == 0 || value.Length > 150 || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                value.StartsWith("leigod", StringComparison.OrdinalIgnoreCase))
            {
                status.Text = "请输入有效的游戏进程名，例如 cs2.exe。";
                return;
            }
            Add(new[] { new Game { Name = value, Image = "" } });
            name.Clear();
        }

        void Add(IEnumerable<Game> games)
        {
            foreach (var game in games)
                if (!Selection.Any(saved => String.Equals(saved.Name, game.Name, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(saved.Image ?? "", game.Image ?? "", StringComparison.OrdinalIgnoreCase)))
                    Selection.Add(game);
            ShowConfigured();
        }
    }
}