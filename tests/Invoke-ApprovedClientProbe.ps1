[CmdletBinding()]
param(
    [Parameter(Mandatory)][switch]$UserApproved,
    [ValidateRange(0,55)][int]$WaitSeconds = 55
)

$ErrorActionPreference = 'Stop'
if (!$UserApproved) { throw 'The current diagnostic requires explicit user approval.' }
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Run in 64-bit Windows PowerShell with -Mta.' }

$project = Split-Path $PSScriptRoot
$path = Join-Path $project 'LeigodGuardian.exe'
$report = Join-Path $project 'reports\client-probe.txt'
$hash = (Get-FileHash -LiteralPath $path).Hash
$releaseCopy = Join-Path $project 'build\LeigodGuardian.exe'
$hashRecord = Join-Path $project 'reports\发行文件哈希.txt'
$publishedHash = (Get-Content -LiteralPath $hashRecord -Raw) -match [regex]::Escape($hash)
if (!$publishedHash -and (!(Test-Path -LiteralPath $releaseCopy -PathType Leaf) -or
        (Get-FileHash -LiteralPath $releaseCopy).Hash -ne $hash)) {
    throw 'Guardian executable does not match the recorded release or its current build.'
}

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ProbeWindowReady
{
    [DllImport("user32")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr window);
}
"@
$assembly = [Reflection.Assembly]::LoadFrom($path)
$clientType = $assembly.GetType('LeigodGuardian.LeigodClient',$true)
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$client = [Activator]::CreateInstance($clientType,$instance,$null,[object[]]@($null),[Globalization.CultureInfo]::InvariantCulture)
$locate = $clientType.GetMethod('Locate',$instance)
$clock = [Diagnostics.Stopwatch]::StartNew()
do {
    $target = $locate.Invoke($client,@())
    $window = $target.Item1
    if ($window -ne [IntPtr]::Zero -and $target.Item2 -gt 0 -and !$target.Item3 -and
        [ProbeWindowReady]::IsWindowVisible($window) -and ![ProbeWindowReady]::IsIconic($window)) {
        $before = (Get-Item -LiteralPath $report).Length
        Write-Output 'Starting the explicitly approved read-only diagnostic.'
        try {
            $child = Start-Process -FilePath $path -ArgumentList '--probe-client' -Verb RunAs -WindowStyle Hidden -PassThru
        }
        catch {
            $cause = $_.Exception
            while ($null -ne $cause) {
                if (($cause -is [ComponentModel.Win32Exception] -and $cause.NativeErrorCode -eq 1223) -or
                    $cause.HResult -eq -2147023673) {
                    Write-Output 'Windows canceled the elevation request before the diagnostic started.'
                    exit 6
                }
                $cause = $cause.InnerException
            }
            throw
        }
        Write-Output "Read-only diagnostic PID=$($child.Id)"
        if (!$child.WaitForExit(55000)) {
            Write-Output 'The diagnostic has not reported a terminal status yet.'
            exit 5
        }
        Write-Output "Diagnostic exit=$($child.ExitCode)"
        if ((Get-Item -LiteralPath $report).Length -gt $before) {
            Get-Content -LiteralPath $report -Tail 16 -Encoding UTF8
        }
        exit $child.ExitCode
    }
    if ($clock.Elapsed.TotalSeconds -ge $WaitSeconds) { break }
    Start-Sleep -Milliseconds 350
} while ($true)

Write-Output 'The verified client window is not visible. No elevation was requested.'
exit 4