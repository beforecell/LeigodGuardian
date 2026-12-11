# 雷神时长守护

> **项目已停止开发。** 归档版本为 **1.0.14.0**。Windows 启动、游戏进程监控、托盘及隔离界面的暂停和复核已测试。真实账户的计费中暂停与实际停止扣费尚未完成验收。因项目终止，本仓库保留现有源码、构建方法和测试证据供查阅。

解压完整仓库或下载发布版 EXE 后，可直接运行 `LeigodGuardian.exe`。这是 Windows 11 x64 的独立程序，使用系统自带的 .NET Framework 4.x。配置和运行日志首次需要时由程序在 EXE 同目录的 `data` 中创建。

**当前验收范围**　守护 1.0.14.0 已通过 EXE 启动、托盘、设置、隔离自动暂停和复核。本机安装的雷神为 11.3.2.2，此前只读识别中 OCR 读到了「开启时长」，普通权限下尚未读到可调用的桌面计时控件。官网 11.3.3.2 安装包的签名及来源已验证，真实扣时停止与新版客户端的实机操作仍待验收。

## 日常使用

1. 打开雷神主窗口并在雷神中正常登录。
2. 在守护工具点「管理游戏」。列表会识别常见运行中游戏，也可关闭筛选查看所有可读取的进程。可以按进程名添加，或直接选择游戏的 EXE。 优先选游戏本体，一个游戏有多个主进程时可以都加进去。
3. 在守护面板打开「游戏退出后自动暂停」。程序先观察到至少一项监控游戏运行，再从全部退出时开始倒计时。默认等待 30 秒，可设为 1～600 秒。任意监控游戏在等待期间重新运行，倒计时即取消。
4. 可以点「一键暂停」，也可以在系统托盘右键使用。游戏仍在运行时，手动暂停会先询问。状态无法核对时会显示原因，并写入日志。自动暂停到期时，如果此前识别到的雷神窗口最小化或隐藏，守护会以 4 秒间隔复读至多两次。窗口恢复且状态可验证才执行。游戏重开或窗口身份变化都会取消。
5. 关闭或最小化守护面板会留在托盘。可在托盘打开面板或退出。Windows 可能把图标放在任务栏的隐藏图标区。可选「登录 Windows 后启动」使用当前用户启动项，当前会话登录后以托盘模式启动。
6. 如果要退出雷神，可选「暂停后关闭雷神」。确认已暂停后程序会复读一次，并向同一个雷神窗口发出普通关闭请求。雷神可以弹出自己的退出菜单。直接点雷神自绘关闭按钮、退托盘客户端或关机属于不同路径，关闭提醒只在已知上一状态仍在计时的情况下尽力发出。

## 使用官网会员页暂停

1. 在 Chrome 打开 [雷神官网会员页](https://vip.leigod.com/user.html)，由你直接在官网登录。把会员页保持为当前标签，并让页面顶部的时间状态和操作按钮留在视口内。Chrome 窗口可以在后台运行，保持未最小化。
2. 在守护面板勾选「使用官网会员页暂停」。计时状态前会显示「官网」。进程监控、倒计时、「一键暂停」和暂停后的复核和原来一样使用。
3. 官网只保留一个当前可见的会员页。如果页面已退出登录、显示不明的文案，或同时匹配到多个会员页，守护会停止该次请求并给出提示。网页登录凭据由 Chrome 和官网处理。自动暂停倒计时会记住本轮核对的会员页。执行前若发现 Chrome 文档已经换过，取消这次请求。倒计时到期时如果读取超时、状态栏滚出可见区域，或原 Chrome 窗口已最小化，守护可为此前核对过的会员页保留一次请求，最长 30 秒。恢复窗口或把状态栏滚回可见区域后，守护会重新核对计时状态。仍是原页面且游戏没有重开时，才继续暂停。
4. 「暂停后关闭雷神」仍单独使用桌面客户端的关闭保护。官网模式默认关闭。

官网「已暂停」已经在真实账户上只读验证。实际发送暂停、确认框与再读状态已在隔离页面验证，真实扣费停止仍待计费会话实测。

## 权限和无法识别时

- 默认以普通用户启动。本机雷神程序声明需要管理员权限；如果雷神已提升，守护工具可能只能看到窗口外层。可以在自己授权的前提下，从资源管理器右键以管理员身份启动守护 EXE，让两者权限一致。同权限能否读到计时控件仍需真实版本验证。Windows 登录启动项按普通权限运行。
- 雷神最小化、处于托盘、账户未登录、界面异常，或只有 OCR 参考读数时，可打开主窗口并检查账户状态，再从守护面板尝试。程序只调用身份、位置、名称和当前状态均可核验的暂停控件。
- 设置在 `data/settings.json`，运行记录在 `data/guardian.log`，会按大小轮转。OCR 截取前台雷神窗口顶部的小区域，像素和 OCR 文本在内存处理。日志不记录账号、原始 OCR 内容或截图。
- 雷神主窗口可见时，定时状态读取在守护的只读子进程中执行。该子进程超时后由守护回收，游戏检测仍继续。读取超时期间会记录异常。若自动暂停请求已到期，守护最多保留这次请求 30 秒，只有再次核实为同一雷神窗口且没有监控游戏运行时才继续。游戏重开、改动监控设置或更换窗口会取消旧请求。如果另一次暂停仍在核对，守护会等待它结束。新的游戏退出请求最多保留到倒计时结束后 30 秒，等待中游戏重开就取消。
- Windows 通知设置可能控制托盘通知是否显示。计时状态和异常结果也会保留在程序日志。
- 不需要登录守护程序。程序没有恢复计时入口。

## 从源码复现

在这个目录打开 PowerShell：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1 -Test
.\build\GuardianTests.exe
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Verify-Exe.ps1
.\build\GuardianTests.exe --close-protection
```

要复测发布版的游戏发现、退出和重开，可以在项目内隔离副本运行 `tests/Verify-Exe.ps1 -GameDiscovery`，并使用测试构建生成的 `GuardianFixture.exe`。测试保持自动暂停关闭。看板状态的无障碍名称包含栏目和当前值。

另可运行 `LeigodGuardian.exe --probe-client` 做只读探测，结果追加到 `reports/client-probe.txt`。1.0.3.0 会分阶段记录 UI Automation 的根节点获取、精确名称搜索和状态判断。管理员探测经当次授权后可从 `tests/Invoke-ApprovedClientProbe.ps1` 发起，脚本先确认目标主窗口可见。测试套件在交互桌面运行，暂时启动项目自带的独立测试窗口和子进程。测试配置、日志和报告可查看 `reports`、`tests` 和 `build`。

如本机安装 Chrome，可另外复测真实 Chromium 渲染器。测试使用单独的本地页面和项目内浏览器配置，覆盖直接暂停、带确认框的暂停，以及提交前按钮已经变成「开启时长」的并发情况。

```powershell
$chrome = Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'
.\build\GuardianTests.exe --chromium $chrome
.\build\GuardianTests.exe --chromium $chrome --force-accessibility --confirm
.\build\GuardianTests.exe --chromium $chrome --race
.\build\GuardianTests.exe --vip-viewport-recovery $chrome
.\build\GuardianTests.exe --vip-minimized-recovery $chrome
.\build\GuardianTests.exe --vip-read-recovery $chrome
.\build\GuardianTests.exe --vip-network-disconnect $chrome
.\build\GuardianTests.exe --vip-worker-ui $chrome
```

暂停操作在独立进程核对。超过约 25 秒仍无结果时，守护停止自己的执行进程并提示核对账户时长。已发送但结果不明的请求不会自动重发，关闭保护会保留客户端。
