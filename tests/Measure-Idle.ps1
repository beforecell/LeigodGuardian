param([int]$Seconds=20)
$ErrorActionPreference = 'Stop'
$root=Split-Path $PSScriptRoot
if (Get-Process -Name LeigodGuardian -ErrorAction SilentlyContinue) { throw 'Close the existing guardian before the measurement' }
$guardian=Start-Process -FilePath (Join-Path $root 'LeigodGuardian.exe') -ArgumentList '--tray' -WindowStyle Hidden -PassThru -WorkingDirectory $root
try {
    Start-Sleep -Seconds 3
    $guardian.Refresh()
    $before=$guardian.TotalProcessorTime.TotalMilliseconds
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $samples=New-Object 'System.Collections.Generic.List[double]'
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        $guardian.Refresh()
        if ($guardian.HasExited -or $guardian.MainWindowHandle -ne [IntPtr]::Zero) { throw 'Guardian did not remain in tray mode' }
        $samples.Add([math]::Round($guardian.WorkingSet64 / 1MB, 1))
        Start-Sleep -Seconds 1
    }
    $clock.Stop()
    $guardian.Refresh()
    $cpu=$guardian.TotalProcessorTime.TotalMilliseconds-$before
    "Duration seconds: $([Math]::Round($clock.Elapsed.TotalSeconds, 2))"
    "Process CPU milliseconds: $([Math]::Round($cpu, 2))"
    "Average CPU as percent of one logical core: $([Math]::Round(100*$cpu/$clock.Elapsed.TotalMilliseconds, 3))"
    "Peak sampled working set MiB: $(($samples | Measure-Object -Maximum).Maximum)"
    "Logical processors: $([Environment]::ProcessorCount)"
    'Conditions: fresh tray startup, project defaults, monitor session idle'
} finally {
    if (!$guardian.HasExited) { $guardian.Kill(); $guardian.WaitForExit() }
}
