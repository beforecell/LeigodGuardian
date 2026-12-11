param([switch]$GameDiscovery)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase,System.Windows.Forms,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class GuardianWindow {
 [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
 [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
 [DllImport("user32")] static extern bool EnumWindows(EnumCallback callback, IntPtr data);
 [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
 [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder title, int size);
 [DllImport("user32")] static extern bool EnumChildWindows(IntPtr parent, EnumCallback callback, IntPtr data);
 [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder title, int size);
 [DllImport("shell32")] static extern int Shell_NotifyIconGetRect(ref IconIdentity identifier, out IconBounds rect);
 [StructLayout(LayoutKind.Sequential)] struct IconIdentity { public int Size; public IntPtr Window; public uint Id; public Guid Guid; }
 [StructLayout(LayoutKind.Sequential)] struct IconBounds { public int Left, Top, Right, Bottom; }
 [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
 public static int FindListItem(IntPtr list, string text)
 {
    return SendMessage(list,0x01A2,new IntPtr(-1),text).ToInt32();
 }
 [StructLayout(LayoutKind.Sequential)]
 struct ListItemBounds { public int Left, Top, Right, Bottom; }
 [DllImport("user32", EntryPoint="SendMessageW")]
 static extern IntPtr GetListItemBounds(IntPtr h, uint m, IntPtr w, out ListItemBounds bounds);
 public static bool ClickListItem(IntPtr list, int index)
 {
    if (index < 0 || SendMessage(list,0x0197,new IntPtr(index),IntPtr.Zero).ToInt32() < 0) return false;
    ListItemBounds bounds;
    if (GetListItemBounds(list,0x0198,new IntPtr(index),out bounds).ToInt32() < 0 ||
        bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top) return false;
    int x = bounds.Left + (bounds.Right - bounds.Left) / 2;
    int y = bounds.Top + (bounds.Bottom - bounds.Top) / 2;
    var point = new IntPtr((y << 16) | (x & 0xFFFF));
    return PostMessage(list,0x0201,new IntPtr(1),point) && PostMessage(list,0x0202,IntPtr.Zero,point);
 }
 public static IntPtr ListWithItem(IntPtr parent, string text, IntPtr skip)
 {
    IntPtr list=IntPtr.Zero;
    EnumChildWindows(parent,(child, data) => {
       if (child == skip) return true;
       var name = new System.Text.StringBuilder(256);
       GetClassName(child,name,name.Capacity);
       if (name.ToString().IndexOf(".LISTBOX.",StringComparison.OrdinalIgnoreCase) < 0 &&
           !name.ToString().Equals("ListBox",StringComparison.OrdinalIgnoreCase)) return true;
       if (FindListItem(child,text) < 0) return true;
       list=child;
       return false;
    },IntPtr.Zero);
    return list;
 }
 public static IntPtr FindEdit(IntPtr window)
 {
    IntPtr result=IntPtr.Zero;
    EnumChildWindows(window,(child, data) => {
       var name = new System.Text.StringBuilder(256);
       GetClassName(child,name,name.Capacity);
       if (name.ToString().IndexOf(".EDIT.",StringComparison.OrdinalIgnoreCase) < 0 &&
           !name.ToString().Equals("Edit",StringComparison.OrdinalIgnoreCase)) return true;
       result=child;
       return false;
    },IntPtr.Zero);
    return result;
 }
 public static IntPtr TrayWindow(int target)
 {
    IntPtr found=IntPtr.Zero;
    EnumWindows((window, data) => {
       int pid; GetWindowThreadProcessId(window,out pid);
       if (pid != target) return true;
       for (uint id=1; id<=8; id++)
       {
          var item = new IconIdentity { Size=Marshal.SizeOf(typeof(IconIdentity)), Window=window, Id=id };
          IconBounds bounds;
          if (Shell_NotifyIconGetRect(ref item,out bounds)==0 && bounds.Right>bounds.Left && bounds.Bottom>bounds.Top)
          { found=window; return false; }
       }
       return true;
    },IntPtr.Zero);
    return found;
 }
 delegate bool EnumCallback(IntPtr window, IntPtr data);
 public static IntPtr FindWindowFor(int target, string name)
 {
    IntPtr result=IntPtr.Zero;
    EnumWindows((window, data) => {
       int pid; GetWindowThreadProcessId(window, out pid);
       if (pid != target || !IsWindowVisible(window)) return true;
       var caption = new System.Text.StringBuilder(256);
       GetWindowText(window, caption, caption.Capacity);
       if (caption.ToString() != name) return true;
       result=window;
       return false;
    },IntPtr.Zero);
    return result;
 }

}
'@
function Read-TestJson([string]$path) {
  $stream=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
  $reader=[IO.StreamReader]::new($stream)
  try { $reader.ReadToEnd() | ConvertFrom-Json }
  finally { $reader.Dispose() }
}
function Wait-Until([scriptblock]$condition) {
  for ($n=0; $n -lt 80; $n++) {
    try { $result = & $condition } catch [IO.IOException] { $result = $null }
    if ($result) { return $result }
    Start-Sleep -Milliseconds 120
  }
  throw ("Condition did not become true before timeout: " + $condition.ToString().Trim())
}
function Find-Named($parent, [string]$name) {
  $filter=New-Object Windows.Automation.PropertyCondition -ArgumentList ([Windows.Automation.AutomationElement]::NameProperty),$name
  $parent.FindFirst([Windows.Automation.TreeScope]::Descendants,$filter)
}
function Invoke-Button($element) {
  if (!$element) { throw 'Control was not found' }
  $pattern=$null
  if ($element.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$pattern)) { $pattern.Invoke() }
  else { Click-Native $element }
}
function Click-Native($element) {
  if (!$element -or $element.Current.NativeWindowHandle -eq 0) { throw 'No native handle for test control' }
  if (![GuardianWindow]::PostMessage([IntPtr]$element.Current.NativeWindowHandle,0x00F5,[IntPtr]::Zero,[IntPtr]::Zero)) {
    throw 'Native control click did not dispatch'
  }
}

function Test-GameDiscovery($guardian, $root, [string]$project, [string]$config) {
  if ((Read-TestJson $config).Automatic) { throw 'Turn off automatic pause for the game discovery test' }
  $fixture = Join-Path $project 'build\GuardianFixture.exe'
  if (!(Test-Path -LiteralPath $fixture -PathType Leaf)) { throw 'Build the test fixture with Build.ps1 -Test first' }
  $work = Join-Path (Join-Path $project 'build') ('discovery-' + [Guid]::NewGuid().ToString('N'))
  $steam = Join-Path $work 'steamapps'
  $common = Join-Path $steam 'common'
  $gamePath = Join-Path $common 'GuardianFixture'
  $decoyPath = Join-Path $work 'ordinary'
  $gameName = 'LG_Guardian_Discovery'
  $gameExecutable = Join-Path $gamePath ($gameName + '.exe')
  $decoyExecutable = Join-Path $decoyPath ($gameName + '.exe')
  $game = $null
  $decoy = $null
  $restart = $null
  try {
    $null = [IO.Directory]::CreateDirectory($gamePath)
    $null = [IO.Directory]::CreateDirectory($decoyPath)
    Copy-Item -LiteralPath $fixture -Destination $gameExecutable
    Copy-Item -LiteralPath $fixture -Destination $decoyExecutable
    $decoy = Start-Process -FilePath $decoyExecutable -ArgumentList '--game','60000' -WindowStyle Hidden -PassThru
    $game = Start-Process -FilePath $gameExecutable -ArgumentList '--game','12000' -WindowStyle Hidden -PassThru

    Invoke-Button (Find-Named $root '管理游戏')
    $dialog = Wait-Until {
      $dialogHandle = [GuardianWindow]::FindWindowFor($guardian.Id,'管理监控游戏')
      if ($dialogHandle -ne [IntPtr]::Zero) { [Windows.Automation.AutomationElement]::FromHandle($dialogHandle) }
    }
    $gameItem = $gameName + '.exe  ·  ' + $gamePath
    $decoyItem = $gameName + '.exe  ·  ' + $decoyPath
    $list = Wait-Until {
      $listHandle = [GuardianWindow]::ListWithItem([IntPtr]$dialog.Current.NativeWindowHandle,$gameItem,[IntPtr]::Zero)
      if ($listHandle -ne [IntPtr]::Zero) { $listHandle }
    }
    if ([GuardianWindow]::FindListItem($list,$decoyItem) -ge 0 -or $game.HasExited -or $decoy.HasExited) {
      throw 'The default filter did not distinguish the two running executables'
    }
    $filter = Find-Named $dialog '只显示识别到的游戏'
    Click-Native $filter
    $null = Wait-Until { [GuardianWindow]::FindListItem($list,$decoyItem) -ge 0 }
    Click-Native $filter
    $null = Wait-Until { [GuardianWindow]::FindListItem($list,$decoyItem) -lt 0 }
    'PASS default game recommendations found the actual Steam-directory process and filtered the same-named ordinary process'

    if (![GuardianWindow]::ClickListItem($list,[GuardianWindow]::FindListItem($list,$gameItem))) {
      throw 'The discovered game could not be clicked'
    }
    Click-Native (Find-Named $dialog '加入监控')
    $null = Wait-Until { [GuardianWindow]::ListWithItem([IntPtr]$dialog.Current.NativeWindowHandle,$gameItem,$list) -ne [IntPtr]::Zero }
    Click-Native (Find-Named $dialog '保存')
    $null = Wait-Until {
      (Read-TestJson $config).Games | Where-Object { $_.Name -eq $gameName -and $_.Image -eq $gameExecutable }
    }
    $null = Wait-Until { Find-Named $root ('监控游戏 ' + $gameName + '（运行）') }
    'PASS selecting the real candidate saved its exact executable path and showed it as running'

    if (!$game.WaitForExit(12000) -or $game.ExitCode -ne 0) { throw 'The test game did not exit normally' }
    $null = Wait-Until { Find-Named $root ('监控游戏 ' + $gameName + '（未运行）') }
    if ($decoy.HasExited) { throw 'The same-named ordinary process exited before the path check' }
    'PASS a normal process exit changed the dashboard to stopped while the same-named ordinary process remained running'

    $restart = Start-Process -FilePath $gameExecutable -ArgumentList '--game','30000' -WindowStyle Hidden -PassThru
    $null = Wait-Until { Find-Named $root ('监控游戏 ' + $gameName + '（运行）') }
    if ($game.Id -eq $restart.Id -or $restart.HasExited) { throw 'The dashboard did not see a new operating-system process' }
    if ((Read-TestJson $config).Automatic) { throw 'Automatic pause became enabled during the simulation' }
    $journal = Join-Path $project 'data\guardian.log'
    $text = Get-Content -LiteralPath $journal -Raw -Encoding utf8
    $session = $text.LastIndexOf('守护启动，雷神安装版本',[StringComparison]::Ordinal)
    if ($session -lt 0 -or $text.Substring($session) -match '暂停开始核对雷神状态|关闭保护开始核对雷神状态') {
      throw 'The test run could not confirm that no pause path was entered'
    }
    'PASS the release dashboard recognized a new process after restart with automatic pause disabled'
  } finally {
    foreach ($child in @($restart,$game,$decoy)) {
      if (!$child) { continue }
      try { if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() } }
      finally { $child.Dispose() }
    }
    foreach ($file in @($gameExecutable,$decoyExecutable)) { [IO.File]::Delete($file) }
    foreach ($dir in @($gamePath,$common,$steam,$decoyPath,$work)) {
      if ([IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir) }
    }
  }
}

$project = Split-Path $PSScriptRoot
$exe = Join-Path $project 'LeigodGuardian.exe'
$backup = Join-Path $project 'build\verify-settings-backup.json'
$config = Join-Path $project 'data\settings.json'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Get-Process -Name LeigodGuardian -ErrorAction SilentlyContinue) { throw 'Close the existing guardian before the test' }
if (Test-Path -LiteralPath $backup) { throw 'A previous test settings backup still exists' }
if (Test-Path -LiteralPath $config) { Copy-Item -LiteralPath $config -Destination $backup }
$priorStart = Get-ItemProperty -LiteralPath $key -Name LeigodGuardian -ErrorAction SilentlyContinue
$guardian = $null
try {
  $guardian=Start-Process -FilePath $exe -PassThru -WorkingDirectory $project
  $handle=Wait-Until { $guardian.Refresh(); if ($guardian.MainWindowHandle -ne 0) { $guardian.MainWindowHandle } }
  $root=[Windows.Automation.AutomationElement]::FromHandle($handle)
  if ($root.Current.Name -ne '雷神时长守护') { throw 'Invalid dashboard title' }
  $dpi=[GuardianWindow]::GetDpiForWindow($handle)
  $bounds=$root.Current.BoundingRectangle
  "PASS final EXE launched, window DPI=$dpi, w=$($bounds.Width) h=$($bounds.Height)"
  if ($GameDiscovery) { Test-GameDiscovery $guardian $root $project $config; return }
  if (!(Find-Named $root '一键暂停')) { throw 'Manual pause control absent' }
  if (!(Find-Named $root '暂停后关闭雷神')) { throw 'Close protection control absent' }
  $second=Start-Process -FilePath $exe -Wait -PassThru -WindowStyle Hidden -WorkingDirectory $project
  if ($second.ExitCode -ne 3) { throw "Second-instance exit code $($second.ExitCode)" }
  'PASS duplicate EXE stopped with single-instance exit code'

  $autoBox=Find-Named $root '游戏退出后自动暂停'
  $state=(Read-TestJson $config).Automatic
  Click-Native $autoBox
  $null=Wait-Until { (Read-TestJson $config).Automatic -ne $state }
  Click-Native $autoBox
  $null=Wait-Until { (Read-TestJson $config).Automatic -eq $state }
  'PASS automatic pause toggle updated JSON and restored the initial setting'
  $websiteBox=Find-Named $root '使用官网会员页暂停'
  $ocrBox=Find-Named $root 'OCR 辅助读取'
  if (!$websiteBox -or !$ocrBox) { throw 'Website mode or OCR setting is missing' }
  $websiteBefore=(Read-TestJson $config).UseOfficialWebsite -eq $true
  Click-Native $websiteBox
  $null=Wait-Until { ((Read-TestJson $config).UseOfficialWebsite -eq $true) -ne $websiteBefore }
  $null=Wait-Until { (Find-Named $root 'OCR 辅助读取').Current.IsEnabled -eq $websiteBefore }
  Click-Native (Find-Named $root '使用官网会员页暂停')
  $null=Wait-Until { ((Read-TestJson $config).UseOfficialWebsite -eq $true) -eq $websiteBefore }
  $null=Wait-Until { (Find-Named $root 'OCR 辅助读取').Current.IsEnabled -ne $websiteBefore }
  'PASS optional website mode updated JSON, gated desktop OCR and restored the initial mode'
  if (!$priorStart) {
    $startupBox=Find-Named $root '登录 Windows 后启动'
    Click-Native $startupBox
    $null=Wait-Until { (Get-ItemProperty -LiteralPath $key -Name LeigodGuardian -ErrorAction SilentlyContinue).LeigodGuardian -eq ('"' + $exe + '" --tray') }
    Click-Native $startupBox
    $null=Wait-Until { !(Get-ItemProperty -LiteralPath $key -Name LeigodGuardian -ErrorAction SilentlyContinue) }
    'PASS per-user startup path and --tray argument added and removed by settings'
  } else { 'SKIP startup setting because a user-owned value is already present' }

  Invoke-Button (Find-Named $root '管理游戏')
  $dialog=Wait-Until {
    $dialogHandle=[GuardianWindow]::FindWindowFor($guardian.Id,'管理监控游戏')
    if ($dialogHandle -ne [IntPtr]::Zero) { [Windows.Automation.AutomationElement]::FromHandle($dialogHandle) }
  }
  if (!(Find-Named $dialog '运行中的进程') -or !(Find-Named $dialog '监控列表')) { throw 'Game management lists were not found' }
  $dialogHandle=[GuardianWindow]::FindWindowFor($guardian.Id,'管理监控游戏')
  $field=[GuardianWindow]::FindEdit($dialogHandle)
  if ($field -eq [IntPtr]::Zero) { throw 'Game name edit box was not found' }
  $null=[GuardianWindow]::SendMessage($field,0x000C,[IntPtr]::Zero,'LG_Smoke_Game.exe')
  Invoke-Button (Find-Named $dialog '按名称添加')
  Invoke-Button (Find-Named $dialog '保存')
  $null=Wait-Until { (Read-TestJson $config).Games.Name -contains 'LG_Smoke_Game' }
  'PASS game manager opens, adds a process and persists its selection'

  if (!$priorStart -and !(Get-ItemProperty -LiteralPath $key -Name LeigodGuardian -ErrorAction SilentlyContinue)) {
    'PASS test left startup disabled'
  }
  $null=Wait-Until { ![GuardianWindow]::IsWindowVisible($dialogHandle) }
  $null=[GuardianWindow]::PostMessage($handle,0x0112,[IntPtr]0xF060,[IntPtr]::Zero)
  $null=Wait-Until { ![GuardianWindow]::IsWindowVisible($handle) }
  if ($guardian.HasExited) { throw ("Closing the dashboard exited the guardian, code " + $guardian.ExitCode) }
  'PASS closing the dashboard hid the window while the process remained running'
  $tray=Wait-Until {
    $trayHandle=[GuardianWindow]::TrayWindow($guardian.Id)
    if ($trayHandle -ne [IntPtr]::Zero) { $trayHandle }
  }
  'PASS Explorer reports the guardian tray icon rectangle'
  $null=[GuardianWindow]::PostMessage($tray,0x0800,[IntPtr]1,[IntPtr]0x0203)
  $null=Wait-Until { [GuardianWindow]::FindWindowFor($guardian.Id,'雷神时长守护') -ne [IntPtr]::Zero }
  'PASS WinForms tray double-click callback reopened the dashboard'
  $guardian.Kill(); $guardian.WaitForExit(); $guardian.Dispose()
  $guardian=Start-Process -FilePath $exe -ArgumentList '--tray' -PassThru -WindowStyle Hidden -WorkingDirectory $project
  Start-Sleep -Milliseconds 1400
  $guardian.Refresh()
  if ($guardian.HasExited -or $guardian.MainWindowHandle -ne 0) { throw 'Tray startup exposed or exited the main window' }
  if (!((Read-TestJson $config).Games.Name -contains 'LG_Smoke_Game')) { throw 'Selection lost after restart' }
  'PASS clean restart in tray mode retained settings'
} finally {
  if ($guardian -and !$guardian.HasExited) { $guardian.Kill(); $guardian.WaitForExit() }
  if (!$priorStart) {
    $actual=Get-ItemProperty -LiteralPath $key -Name LeigodGuardian -ErrorAction SilentlyContinue
    if ($actual.LeigodGuardian -eq ('"' + $exe + '" --tray')) {
      Remove-ItemProperty -LiteralPath $key -Name LeigodGuardian
    }
  }
  if (Test-Path -LiteralPath $backup) {
    Move-Item -LiteralPath $backup -Destination $config -Force
  } elseif (Test-Path -LiteralPath $config) {
    $restored=Read-TestJson $config
    $restored.Games=@()
    $restored.Automatic=$false
    [IO.File]::WriteAllText($config, ($restored | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
  }
}
