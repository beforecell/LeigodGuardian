using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace LeigodGuardian
{
    internal sealed class LeigodClient : IDurationClient
    {
        readonly HashSet<string> images;
        readonly bool testClient;
        readonly string processName;
        readonly DesktopOcr ocr = new DesktopOcr();
        static readonly bool? OwnElevation = Native.Elevated(Process.GetCurrentProcess().Id);
        const string PauseLabel = "暂停时长";
        static readonly string[] ResumeLabels = { "开启时长", "恢复时长", "继续时长" };
        static readonly string[] ConfirmationLabels = { "确认暂停", "确定暂停", "暂停时长", "确认", "确定" };

        internal readonly string PackageVersion;

        internal LeigodClient(string fixture = null)
        {
            testClient = fixture != null;
            processName = testClient ? Path.GetFileNameWithoutExtension(fixture) : "leigod";
            images = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (testClient) { images.Add(fixture); PackageVersion = "测试"; return; }

            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                foreach (var uninstallPath in new[] {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using (var uninstall = root.OpenSubKey(uninstallPath))
                    {
                        if (uninstall == null) continue;
                        foreach (string key in uninstall.GetSubKeyNames())
                        {
                            using (var item = uninstall.OpenSubKey(key))
                            {
                                if (item == null || !String.Equals(item.GetValue("DisplayName") as string, "雷神加速器", StringComparison.Ordinal)) continue;
                                string directory = item.GetValue("InstallLocation") as string;
                                if (String.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory)) continue;
                                images.Add(Path.GetFullPath(Path.Combine(directory, "leigod.exe")));
                                PackageVersion = item.GetValue("DisplayVersion") as string ?? "";
                            }
                        }
                    }
                }
            }
        }

        internal bool IsClientProcess(int pid)
        {
            string path = Native.ImagePath(pid);
            return path.Length != 0 && images.Contains(path);
        }

        internal Tuple<IntPtr, int, bool> Locate()
        {
            IntPtr best = IntPtr.Zero;
            int bestRank = 0;
            int bestPid = 0;
            bool hidden = false;
            bool ambiguous = false;
            bool processExists = false;
            var candidates = new HashSet<int>();
            foreach (var entry in ProcessSnapshot.Capture())
            {
                if (!entry.Name.Equals(processName, StringComparison.OrdinalIgnoreCase)) continue;
                processExists = true;
                if (IsClientProcess(entry.Id)) candidates.Add(entry.Id);
            }
            Native.EnumWindows((handle, _) =>
            {
                int pid = Native.Pid(handle);
                if (!candidates.Contains(pid)) return true;
                string title = Native.Title(handle);
                if (title != "雷神加速器" && (!testClient || title != "雷神测试窗口")) return true;
                if (!testClient && Native.ClassName(handle) != "Chrome_WidgetWin_1") return true;
                var bounds = Native.ClientBounds(handle);
                bool visible = Native.IsWindowVisible(handle) && !Native.Cloaked(handle);
                bool minimized = Native.IsIconic(handle);
                int rank = visible && !minimized && bounds.Width >= 460 && bounds.Height >= 320 ? 3 : (visible ? 2 : 1);
                if (rank > bestRank)
                {
                    ambiguous = false;
                    best = handle;
                    bestPid = pid;
                    bestRank = rank;
                    hidden = !visible;
                }
                else if (rank == bestRank && rank == 3 && best != handle)
                {
                    // Refuse to choose between equally plausible independent desktop clients.
                    ambiguous = true;
                }
                return true;
            }, IntPtr.Zero);
            if (ambiguous) return Tuple.Create(IntPtr.Zero, -1, false);
            return Tuple.Create(best, best == IntPtr.Zero && processExists ? -1 : bestPid, hidden);
        }

        internal DurationReading Probe(bool allowOcr, Action<string> trace)
        {
            var target = Locate();
            IntPtr handle = target.Item1;
            int pid = target.Item2;
            if (handle == IntPtr.Zero) return ReadUnavailable(target);
            bool? targetElevation = Native.Elevated(pid);
            if (trace != null)
            {
                trace("clientPid=" + pid + " elevated=" + (targetElevation.HasValue ? targetElevation.ToString() : "unreadable") +
                    " ownElevated=" + OwnElevation + " dpi=" + Native.GetDpiForWindow(handle) +
                    " class=" + Native.ClassName(handle));
                Native.EnumChildWindows(handle, (child, _) =>
                {
                    if (Native.ClassName(child) == "Chrome_RenderWidgetHostHWND") trace("rendererHwnd=" + child);
                    return true;
                }, IntPtr.Zero);
            }
            var unavailable = ReadUnavailable(target);
            if (unavailable != null) return unavailable;

            var bounds = Native.ClientBounds(handle);
            bool separatePrivileges = OwnElevation == false && targetElevation != false;
            try
            {
                var reading = ReadControls(handle, pid, bounds, trace);
                if (trace != null) trace("uiaStage=classify end state=" + (reading == null ? "no-match" : reading.State.ToString()));
                if (reading != null) return reading;
            }
            catch (ElementNotAvailableException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (UnauthorizedAccessException) { }

            if (allowOcr)
            {
                try
                {
                    int topHeight = Math.Min(bounds.Height, Math.Max(75, (int)(bounds.Height * .22)));
                    string text = ocr.Read(handle, new Rectangle(bounds.Left + 4, bounds.Top + 4, bounds.Width - 8, topHeight - 4), trace == null);
                    string compact = Regex.Replace(text, @"\s", "");
                    bool canPause = compact.Contains(PauseLabel);
                    bool canResume = ResumeLabels.Any(compact.Contains);
                    if (trace != null) trace("ocrTextPresent=" + (text.Length > 0) + " pauseLabel=" + canPause +
                        " resumeLabel=" + canResume + " loginLabel=" + compact.Contains("登录"));
                    if (canPause != canResume)
                    {
                        return At(canPause ? DurationState.Running : DurationState.Paused,
                            "OCR 参考读数，缺少可验证的雷神控件", handle, pid);
                    }
                    if (!canPause && (compact.Contains("登录/注册") || compact.Contains("登录注册") || compact.Contains("立即登录")))
                        return At(DurationState.LoggedOut, "OCR 显示登录入口，账户状态待确认", handle, pid);
                }
                catch (Exception error)
            {
                if (!(error is System.Runtime.InteropServices.COMException ||
                    error is System.ComponentModel.Win32Exception || error is ArgumentException ||
                    error is InvalidOperationException || error is NotSupportedException)) throw;
                    if (trace != null) trace("ocrError=" + error.GetType().Name);
                }
            }

            return At(DurationState.Unknown, separatePrivileges ? "无法验证雷神计时控件，请核对守护与雷神是否以相同权限运行" :
                "无法确认雷神计时控件，请打开雷神主界面并检查登录状态", handle, pid);
        }

        public DurationReading Read(bool allowOcr) { return Probe(allowOcr, null); }

        internal DurationReading ReadUnavailable() { return ReadUnavailable(Locate()); }

        static DurationReading ReadUnavailable(Tuple<IntPtr, int, bool> target)
        {
            if (target.Item1 == IntPtr.Zero)
            {
                return target.Item2 == 0 ? new DurationReading(DurationState.NotRunning, "雷神客户端未运行") :
                    new DurationReading(DurationState.Hidden, "雷神进程存在，主窗口未找到或身份尚未确认");
            }
            if (!target.Item3 && !Native.IsIconic(target.Item1)) return null;
            return At(DurationState.Hidden, target.Item3 ? "雷神主窗口在托盘或已隐藏" : "雷神已最小化，请打开主窗口后重试",
                target.Item1, target.Item2);
        }

        static DurationReading At(DurationState state, string detail, IntPtr handle, int pid, bool verified = false, AutomationElement action = null)
        {
            return new DurationReading(state, detail, verified, handle, pid, action);
        }

        static bool Inside(System.Windows.Rect rect, Rectangle bounds)
        {
            return !rect.IsEmpty && rect.Width > 0 && rect.Height > 0 &&
                rect.Left >= bounds.Left - 2 && rect.Top >= bounds.Top - 2 &&
                rect.Right <= bounds.Right + 2 && rect.Bottom <= bounds.Bottom + 2;
        }

        static bool Header(System.Windows.Rect rect, Rectangle bounds)
        {
            double x = (rect.Left + rect.Width / 2 - bounds.Left) / bounds.Width;
            double y = (rect.Top + rect.Height / 2 - bounds.Top) / bounds.Height;
            return Inside(rect, bounds) && x >= .43 && y >= 0 && y <= .23 && rect.Width <= bounds.Width * .37;
        }

        static bool Center(System.Windows.Rect rect, Rectangle bounds)
        {
            double x = (rect.Left + rect.Width / 2 - bounds.Left) / bounds.Width;
            double y = (rect.Top + rect.Height / 2 - bounds.Top) / bounds.Height;
            return Inside(rect, bounds) && x >= .20 && x <= .80 && y >= .23 && y <= .82;
        }

        static bool CanInvoke(AutomationElement element)
        {
            object pattern;
            var type = element.Current.ControlType;
            return (type == ControlType.Button || type == ControlType.Hyperlink) &&
                element.Current.IsEnabled && element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern);
        }

        static DurationReading ReadControls(IntPtr handle, int pid, Rectangle bounds, Action<string> trace)
        {
            if (bounds.Width < 460 || bounds.Height < 320) return null;
            if (trace != null) trace("uiaStage=obtain-root begin");
            var root = AutomationElement.FromHandle(handle);
            if (trace != null) trace("uiaStage=obtain-root end present=" + (root != null));
            if (root == null) return null;
            string[] names = new[] {
                PauseLabel, "登录", "登录/注册", "登录 / 注册", "立即登录", "最小化到托盘",
                "最小化至托盘", "退出", "真的退出", "退出程序", "确认退出", "退出雷神加速器",
                "确定要暂停时长吗？", "确认暂停时长？", "是否暂停时长？", "暂停时长后将停止加速",
                "确认暂停时长", "暂停时长确认", "暂停失败", "网络异常", "网络连接失败"
            }.Concat(ResumeLabels).Concat(ConfirmationLabels).Distinct().ToArray();
            var filter = new OrCondition(names.Select(name => (Condition)new PropertyCondition(AutomationElement.NameProperty, name)).ToArray());
            if (trace != null) trace("uiaStage=find-exact begin");
            var matches = root.FindAll(TreeScope.Descendants, filter).Cast<AutomationElement>().ToArray();
            if (trace != null) trace("uiaStage=find-exact end exactKnownLabels=" + matches.Length);
            var pause = new List<AutomationElement>();
            var resume = new List<AutomationElement>();
            var confirm = new List<AutomationElement>();
            bool exitPrompt = false, exitButton = false, pausePrompt = false, login = false, failure = false;
            foreach (var element in matches)
            {
                var info = element.Current;
                if (info.IsOffscreen || info.ProcessId != pid || !Inside(info.BoundingRectangle, bounds)) continue;
                string name = info.Name;
                bool header = Header(info.BoundingRectangle, bounds);
                if (header && name == PauseLabel && CanInvoke(element)) pause.Add(element);
                if (header && ResumeLabels.Contains(name) && CanInvoke(element)) resume.Add(element);
                if (header && new[] { "登录", "登录/注册", "登录 / 注册", "立即登录" }.Contains(name)) login = true;

                if (!Center(info.BoundingRectangle, bounds)) continue;
                if (name == "最小化到托盘" || name == "最小化至托盘") exitPrompt = true;
                if (new[] { "退出", "真的退出", "退出程序", "确认退出", "退出雷神加速器" }.Contains(name)) exitButton = true;
                if (new[] { "确定要暂停时长吗？", "确认暂停时长？", "是否暂停时长？", "暂停时长后将停止加速",
                    "确认暂停时长", "暂停时长确认" }.Contains(name) && info.ControlType == ControlType.Text) pausePrompt = true;
                if (ConfirmationLabels.Contains(name) && CanInvoke(element)) confirm.Add(element);
                if (new[] { "暂停失败", "网络异常", "网络连接失败" }.Contains(name)) failure = true;
            }
            if (failure) return At(DurationState.Unknown, "雷神显示网络异常或暂停失败", handle, pid);
            if (exitPrompt && exitButton) return At(DurationState.CloseDialog, "雷神已显示退出确认，请返回主界面后先暂停", handle, pid, true);
            if (pausePrompt)
            {
                if (confirm.Count == 1) return At(DurationState.PauseDialog, "检测到明确的暂停确认框", handle, pid, true, confirm[0]);
                return At(DurationState.Unknown, "雷神暂停确认控件不唯一", handle, pid);
            }
            if (pause.Count == 1 && resume.Count == 0 && !login)
                return At(DurationState.Running, "UI Automation 已验证暂停时长按钮", handle, pid, true, pause[0]);
            if (resume.Count == 1 && pause.Count == 0 && !login)
                return At(DurationState.Paused, "UI Automation 已验证开启时长按钮", handle, pid, true);
            if (pause.Count + resume.Count > 0)
                return At(DurationState.Unknown, "雷神计时控件重复或状态证据冲突", handle, pid);
            if (login) return At(DurationState.LoggedOut, "雷神主窗口显示登录入口", handle, pid, true);
            return null;
        }

        public InvokeResult Invoke(DurationReading expected, Func<bool> permitted)
        {
            try
            {
                var current = Read(false);
                if (!current.SameWindow(expected) || current.State != expected.State || !current.Verified ||
                    (current.State != DurationState.Running && current.State != DurationState.PauseDialog) ||
                    current.Action == null || expected.Action == null || !Automation.Compare(current.Action, expected.Action))
                    return InvokeResult.Refused;

                if (OwnElevation == false && Native.Elevated(current.Pid) != false) return InvokeResult.Refused;
                var action = current.Action;
                string name = action.Current.Name;
                var bounds = Native.ClientBounds(current.Handle);
                if (current.State == DurationState.Running && (name != PauseLabel || !Header(action.Current.BoundingRectangle, bounds)))
                    return InvokeResult.Refused;
                if (current.State == DurationState.PauseDialog && (!ConfirmationLabels.Contains(name) || !Center(action.Current.BoundingRectangle, bounds)))
                    return InvokeResult.Refused;
                object pattern;
                if (!action.Current.IsEnabled || action.Current.IsOffscreen ||
                    !action.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return InvokeResult.Retryable;
                if (!permitted() || Native.Pid(current.Handle) != current.Pid ||
                    !Native.IsWindowVisible(current.Handle) || Native.IsIconic(current.Handle) || Native.Cloaked(current.Handle))
                    return InvokeResult.Refused;

                // Chromium can reuse the same UIA element when another session changes the button to Resume.
                if (!String.Equals(action.Current.Name, name, StringComparison.Ordinal)) return InvokeResult.Refused;

                // An Invoke exception may occur after delivery. Leave the action in flight and only observe.
                try { ((InvokePattern)pattern).Invoke(); }
                catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is UnauthorizedAccessException ||
                    error is System.Runtime.InteropServices.COMException)) throw; return InvokeResult.Uncertain; }
                return InvokeResult.Sent;
            }
            catch (ElementNotAvailableException) { return InvokeResult.Retryable; }
            catch (System.Runtime.InteropServices.COMException) { return InvokeResult.Refused; }
            catch (UnauthorizedAccessException) { return InvokeResult.Refused; }
        }
    }
}