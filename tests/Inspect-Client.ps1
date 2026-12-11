param([switch]$ExerciseMinimize, [switch]$TryForeground)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
Add-Type -ReferencedAssemblies Accessibility @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class ClientInspection {
 public delegate bool Callback(IntPtr h, IntPtr parameter);
 [DllImport("user32")] public static extern bool EnumChildWindows(IntPtr h, Callback cb, IntPtr p);
 [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int cap);
 [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr h, int mode);
 [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
 [DllImport("oleacc")] static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object provider);
 public static string Class(IntPtr h) { var s=new StringBuilder(120); GetClassName(h,s,s.Capacity); return s.ToString(); }
 public static IntPtr[] Renderers(IntPtr root) {
  var results = new List<IntPtr>();
  EnumChildWindows(root, (h, _) => { if (Class(h) == "Chrome_RenderWidgetHostHWND") results.Add(h); return true; }, IntPtr.Zero);
  return results.ToArray();
 }
 public static string MSAA(IntPtr h) {
  var iid = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71");
  object provider;
  int result = AccessibleObjectFromWindow(h, unchecked((uint)-4), ref iid, out provider);
  string detail = result.ToString("X8");
  var accessible = provider as Accessibility.IAccessible;
  if (accessible != null)
  {
   try
   {
    detail += " childCount=" + accessible.accChildCount + " role=" + accessible.get_accRole(0);
    int titleMatches = 0;
    int uniqueAction = 0;
    for (int child = 1; child <= Math.Min(accessible.accChildCount, 35); child++)
    {
     string name = accessible.get_accName(child);
     if (name == "暂停时长" || name == "开启时长") titleMatches++;
     if (!String.IsNullOrEmpty(accessible.get_accDefaultAction(child))) uniqueAction++;
    }
    detail += " knownControls=" + titleMatches + " topActions=" + uniqueAction;
   }
   catch (COMException ex) { detail += " childAccess=" + ex.ErrorCode.ToString("X8"); }
  }
  if (provider != null && Marshal.IsComObject(provider)) Marshal.ReleaseComObject(provider);
  return detail;
 }
}
'@
function Read-Tree([IntPtr]$h) {
  $root=[Windows.Automation.AutomationElement]::FromHandle($h)
  $collection=$root.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition)
  $raw=[Windows.Automation.TreeWalker]::RawViewWalker
  "UIA root class=$([ClientInspection]::Class($h)) descendants=$($collection.Count) hasRawChild=$([bool]$raw.GetFirstChild($root))"
  $known=0
  foreach ($el in $collection) {
    $c=$el.Current
    if (@('暂停时长','开启时长','恢复时长','登录','登录/注册','立即登录') -contains $c.Name) { $known++ }
  }
  "Exact known control labels=$known"
}
$project=Split-Path $PSScriptRoot
$proc=Get-Process -Name leigod | Where-Object {$_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -eq '雷神加速器'} | Select-Object -First 1
if (!$proc) { 'No visible matching window'; exit 2 }
$h=$proc.MainWindowHandle
"Foreground=$([ClientInspection]::GetForegroundWindow() -eq $h) minimized=$([ClientInspection]::IsIconic($h))"
Read-Tree $h
foreach ($renderer in [ClientInspection]::Renderers($h)) {
  "MSAA client object HRESULT={0}" -f [ClientInspection]::MSAA($renderer)
  try { Read-Tree $renderer } catch { "Renderer probe $($_.Exception.GetType().Name)" }
}
Read-Tree $h
if ($TryForeground) {
  $previous=[ClientInspection]::GetForegroundWindow()
  try {
    "SetForegroundWindow result=$([ClientInspection]::SetForegroundWindow($h))"
    $p=Start-Process (Join-Path $project 'LeigodGuardian.exe') -ArgumentList '--probe-client' -WindowStyle Hidden -Wait -PassThru
    "Probe exit=$($p.ExitCode)"
  }
  finally {
    if ($previous -ne $h -and $previous -ne [IntPtr]::Zero -and [ClientInspection]::GetForegroundWindow() -eq $h) {
      $null=[ClientInspection]::SetForegroundWindow($previous)
    }
  }
}
if ($ExerciseMinimize -and ![ClientInspection]::IsIconic($h)) {
  try {
    $null=[ClientInspection]::ShowWindowAsync($h, 6)
    Start-Sleep -Milliseconds 700
    "After minimize IsIconic=$([ClientInspection]::IsIconic($h))"
    $p=Start-Process (Join-Path $project 'LeigodGuardian.exe') -ArgumentList '--probe-client' -WindowStyle Hidden -Wait -PassThru
    "Probe exit=$($p.ExitCode)"
  }
  finally {
    $null=[ClientInspection]::ShowWindowAsync($h, 4)
    Start-Sleep -Milliseconds 400
    "After restore IsIconic=$([ClientInspection]::IsIconic($h))"
  }
}