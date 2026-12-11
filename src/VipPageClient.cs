using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace LeigodGuardian
{
    internal sealed class VipPageClient : IDurationClient
    {
        readonly HashSet<string> chromeImages;
        readonly int fixturePid;
        readonly Uri fixturePage;
        static readonly string[] PauseLabels = { "暂停", "暂停时长", "暂停时间" };
        static readonly string[] ResumeLabels = { "恢复", "恢复时长", "开启时长", "恢复时间" };
        static readonly string[] RunningLabels = { "未暂停", "计时中", "时长使用中", "已开启", "使用中" };
        static readonly string[] PausePrompts = { "确定要暂停时长吗？", "是否暂停时长？", "确认暂停时长？" };
        static readonly string[] ConfirmLabels = { "确认暂停", "确定暂停" };
        const string PausedLabel = "已暂停";
        static readonly Condition DocumentKind = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
        static readonly Condition NamedControls = new OrCondition(PauseLabels.Concat(ResumeLabels).Concat(RunningLabels)
            .Concat(PausePrompts).Concat(ConfirmLabels).Concat(new[] { PausedLabel })
            .Select(name => (Condition)new PropertyCondition(AutomationElement.NameProperty, name)).ToArray());

        internal VipPageClient()
        {
            chromeImages = new HashSet<string>(new[] { Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
                .Select(folder => Environment.GetFolderPath(folder)).Where(path => !String.IsNullOrEmpty(path))
                .Select(path => Path.Combine(path, @"Google\Chrome\Application\chrome.exe")), StringComparer.OrdinalIgnoreCase);
        }

        internal VipPageClient(string fixtureBrowser, int fixturePid, Uri fixturePage)
        {
            chromeImages = new HashSet<string>(new[] { fixtureBrowser }, StringComparer.OrdinalIgnoreCase);
            this.fixturePid = fixturePid;
            this.fixturePage = fixturePage;
        }

        internal static bool IsVipUri(Uri uri)
        {
            return uri != null && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("vip.leigod.com", StringComparison.OrdinalIgnoreCase)
                && uri.IsDefaultPort && uri.AbsolutePath.Equals("/user.html", StringComparison.Ordinal)
                && String.IsNullOrEmpty(uri.UserInfo);
        }

        bool MatchesPage(AutomationElement page)
        {
            object pattern;
            Uri uri;
            if (!page.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) ||
                !Uri.TryCreate(((ValuePattern)pattern).Current.Value, UriKind.Absolute, out uri)) return false;
            return fixturePage == null ? IsVipUri(uri) : fixturePage.Equals(uri);
        }

        static AutomationElement NearestDocument(AutomationElement element)
        {
            var walker = TreeWalker.RawViewWalker;
            for (var parent = walker.GetParent(element); parent != null; parent = walker.GetParent(parent))
                if (parent.Current.ControlType == ControlType.Document) return parent;
            return null;
        }

        static bool BelongsToPage(AutomationElement element, AutomationElement page)
        {
            var container = NearestDocument(element);
            return container != null && Automation.Compare(page, container);
        }

        public DurationReading Read(bool allowOcr)
        {
            DurationReading selected = null;
            bool ambiguous = false;
            bool incomplete = false;
            var pids = new HashSet<int>(ProcessSnapshot.Capture()
                .Where(entry => entry.Name.Equals("chrome", StringComparison.OrdinalIgnoreCase) &&
                    (fixturePid == 0 || entry.Id == fixturePid) && chromeImages.Contains(Native.ImagePath(entry.Id)))
                .Select(entry => entry.Id));

            if (pids.Count > 0)
            {
                Native.EnumWindows((window, _) =>
                {
                    int pid = Native.Pid(window);
                    if (!pids.Contains(pid) || Native.ClassName(window) != "Chrome_WidgetWin_1" ||
                        !Native.IsWindowVisible(window) || Native.IsIconic(window) || Native.Cloaked(window)) return true;
                    try
                    {
                        var root = AutomationElement.FromHandle(window);
                        if (root == null) return true;
                        foreach (AutomationElement page in root.FindAll(TreeScope.Descendants, DocumentKind))
                        {
                            if (page.Current.IsOffscreen || page.Current.ProcessId != pid ||
                                !MatchesPage(page) || NearestDocument(page) != null) continue;
                            if (selected != null)
                            {
                                ambiguous = true;
                                return false;
                            }
                            selected = ReadPage(page, window, pid);
                        }
                    }
                    catch (ElementNotAvailableException) { incomplete = true; }
                    catch (COMException) { incomplete = true; }
                    catch (UnauthorizedAccessException) { incomplete = true; }
                    return true;
                }, IntPtr.Zero);
            }

            if (ambiguous) return Unknown("检测到多个雷神会员页，请只保留一个可见页面");
            if (incomplete) return Unknown("Chrome 窗口或网页正在变化，请保持会员页可见后重试");
            return selected ?? Unknown("请在 Chrome 打开雷神会员页并登录，保持标签页可见");
        }

        static DurationReading ReadPage(AutomationElement page, IntPtr window, int pid)
        {
            var candidates = page.FindAll(TreeScope.Descendants, NamedControls).Cast<AutomationElement>()
                .Where(element => element.Current.ProcessId == pid && BelongsToPage(element, page)).ToArray();
            var visible = candidates.Where(element => !element.Current.IsOffscreen).ToArray();
            var pauses = Actions(visible, PauseLabels);
            var resumes = Actions(visible, ResumeLabels);
            var confirms = Actions(visible, ConfirmLabels);
            int paused = visible.Count(element => element.Current.ControlType == ControlType.Text && element.Current.Name == PausedLabel);
            int running = visible.Count(element => element.Current.ControlType == ControlType.Text && RunningLabels.Contains(element.Current.Name));
            int prompt = visible.Count(element => element.Current.ControlType == ControlType.Text && PausePrompts.Contains(element.Current.Name));
            if (paused == 0 && resumes.Length == 0 && prompt == 1 && confirms.Length == 1)
                return new DurationReading(DurationState.PauseDialog, "官网显示暂停确认", true, window, pid, confirms[0], page);
            if (prompt == 0 && confirms.Length == 0)
            {
                if (paused == 1 && resumes.Length == 1 && pauses.Length == 0 && running == 0)
                    return new DurationReading(DurationState.Paused, "官网会员页显示已暂停", true, window, pid, document: page);
                if (running == 1 && pauses.Length == 1 && resumes.Length == 0 && paused == 0)
                    return new DurationReading(DurationState.Running, "官网会员页显示可暂停状态", true, window, pid, pauses[0], page);
            }
            if (visible.Length == 0 && HasOffscreenStatusBar(page, candidates))
                return new DurationReading(DurationState.WebsiteOffscreen, "官网状态栏在视口外，请将会员页滚回顶部",
                    false, window, pid, document: page);
            return new DurationReading(DurationState.Unknown, "官网当前状态或暂停控件无法安全确认", false, window, pid, document: page);
        }

        static bool HasOffscreenStatusBar(AutomationElement page, AutomationElement[] elements)
        {
            var states = elements.Where(element => element.Current.ControlType == ControlType.Text &&
                (element.Current.Name == PausedLabel || RunningLabels.Contains(element.Current.Name))).ToArray();
            if (states.Length != 1 ||
                elements.Any(element => PausePrompts.Contains(element.Current.Name) || ConfirmLabels.Contains(element.Current.Name)))
                return false;

            int pauses = Actions(elements, PauseLabels).Length;
            int resumes = Actions(elements, ResumeLabels).Length;
            bool paused = states[0].Current.Name == PausedLabel;
            if (paused ? resumes != 1 || pauses != 0 : pauses != 1 || resumes != 0) return false;

            object pattern;
            if (!page.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern)) return false;
            var scroll = ((ScrollPattern)pattern).Current;
            return scroll.VerticallyScrollable && scroll.VerticalScrollPercent > 0;
        }

        static AutomationElement[] Actions(AutomationElement[] elements, string[] names)
        {
            return elements.Where(element =>
            {
                object pattern;
                var type = element.Current.ControlType;
                return (type == ControlType.Button || type == ControlType.Hyperlink) && element.Current.IsEnabled &&
                    names.Contains(element.Current.Name) && element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern);
            }).ToArray();
        }

        static DurationReading Unknown(string detail) { return new DurationReading(DurationState.Unknown, detail); }

        public InvokeResult Invoke(DurationReading expected, Func<bool> permitted)
        {
            try
            {
                if (!permitted() || expected.Action == null || expected.Document == null) return InvokeResult.Refused;
                var current = Read(false);
                if (!current.Verified || current.State != expected.State || !expected.SameWindow(current) ||
                    current.Action == null || !Automation.Compare(current.Action, expected.Action)) return InvokeResult.Refused;

                string[] allowed = current.State == DurationState.Running ? PauseLabels :
                    current.State == DurationState.PauseDialog ? ConfirmLabels : new string[0];
                object pattern;
                if (!current.Action.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return InvokeResult.Retryable;
                if (!permitted() || Native.Pid(current.Handle) != current.Pid || !Native.IsWindowVisible(current.Handle) ||
                    Native.IsIconic(current.Handle) || Native.Cloaked(current.Handle) || current.Document.Current.IsOffscreen ||
                    !MatchesPage(current.Document) || current.Action.Current.IsOffscreen || !current.Action.Current.IsEnabled ||
                    !BelongsToPage(current.Action, current.Document) ||
                    !allowed.Contains(current.Action.Current.Name)) return InvokeResult.Refused;

                try { ((InvokePattern)pattern).Invoke(); }
                catch (InvalidOperationException) { return InvokeResult.Uncertain; }
                catch (COMException) { return InvokeResult.Uncertain; }
                catch (UnauthorizedAccessException) { return InvokeResult.Uncertain; }
                return InvokeResult.Sent;
            }
            catch (ElementNotAvailableException) { return InvokeResult.Retryable; }
            catch (COMException) { return InvokeResult.Refused; }
            catch (UnauthorizedAccessException) { return InvokeResult.Refused; }
        }
    }
}
