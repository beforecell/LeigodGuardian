$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class WindowPrintProbe
{
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32", SetLastError=true)] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    public static bool Capture(IntPtr window, Bitmap sample, uint flags)
    {
        using (var graphics=Graphics.FromImage(sample))
        {
            graphics.Clear(Color.Magenta);
            IntPtr dc=graphics.GetHdc();
            try { return PrintWindow(window,dc,flags); }
            finally { graphics.ReleaseHdc(dc); }
        }
    }
}
"@
$root=Split-Path $PSScriptRoot
$assembly=[Reflection.Assembly]::LoadFrom((Join-Path $root 'LeigodGuardian.exe'))
$instance=[Reflection.BindingFlags]'Instance,NonPublic'
$static=[Reflection.BindingFlags]'Static,NonPublic'
$clientType=$assembly.GetType('LeigodGuardian.LeigodClient',$true)
$client=[Activator]::CreateInstance($clientType,$instance,$null,[object[]]@($null),[Globalization.CultureInfo]::InvariantCulture)
$target=$clientType.GetMethod('Locate',$instance).Invoke($client,@())
$hwnd=$target.Item1
if ($hwnd -eq [IntPtr]::Zero -or $target.Item3 -or ![WindowPrintProbe]::IsWindowVisible($hwnd) -or [WindowPrintProbe]::IsIconic($hwnd)) { throw 'Visible verified client window unavailable' }
$actualPid=0
[void][WindowPrintProbe]::GetWindowThreadProcessId($hwnd,[ref]$actualPid)
if ($actualPid -ne $target.Item2) { throw 'Selected window changed' }
$bounds=$assembly.GetType('LeigodGuardian.Native',$true).GetMethod('ClientBounds',$static).Invoke($null,@($hwnd))
$height=[int]($bounds.Height * 0.23)
if ($bounds.Width -lt 460 -or $bounds.Width -gt 4096 -or $height -lt 75 -or $height -gt 1024) { throw 'Window bounds outside probe range' }
$ocrType=$assembly.GetType('LeigodGuardian.DesktopOcr',$true)
$ocr=[Activator]::CreateInstance($ocrType,$true)
$recognize=$ocrType.GetMethod('Recognize',$instance)
"probeForeground=$([WindowPrintProbe]::GetForegroundWindow() -eq $hwnd) pid=$actualPid width=$($bounds.Width) headerHeight=$height"
foreach($flags in @(1,3)) {
    "starting PrintWindow flag=$flags"
    $bitmap=[Drawing.Bitmap]::new($bounds.Width,$height)
    try {
        $time=[Diagnostics.Stopwatch]::StartNew()
        $ok=[WindowPrintProbe]::Capture($hwnd,$bitmap,[uint32]$flags)
        $time.Stop()
        $covered=0
        foreach ($x in @(10,[int]($bitmap.Width/2),($bitmap.Width-10))) {
            foreach ($y in @(10,[int]($bitmap.Height/2),($bitmap.Height-10))) {
                if ($bitmap.GetPixel($x,$y).ToArgb() -ne [Drawing.Color]::Magenta.ToArgb()) { $covered++ }
            }
        }
        $match=''
        if($ok -and $covered -gt 0) {
            try { $match=([string]$recognize.Invoke($ocr,@($bitmap))) -replace '\s','' }
            catch { "ocrError=$($_.Exception.GetBaseException().GetType().Name)" }
        }
        "flags=$flags success=$ok paintedSamples=$covered milliseconds=$($time.ElapsedMilliseconds) ocrText=$($match.Length -gt 0) pause=$($match.Contains('暂停时长')) resume=$($match.Contains('开启时长') -or $match.Contains('恢复时长')) foregroundAfter=$([WindowPrintProbe]::GetForegroundWindow() -eq $hwnd)"
    } finally { $bitmap.Dispose() }
}