$ErrorActionPreference='Stop'
function Start-Process {
    param($FilePath,$ArgumentList,$Verb,$WindowStyle,[switch]$PassThru)
    Write-Output 'SIMULATED: Start-Process is replaced in this test. No UAC is requested.'
    throw [ComponentModel.Win32Exception]::new(1223)
}
$probe=Join-Path (Split-Path $PSScriptRoot) 'tests\Invoke-ApprovedClientProbe.ps1'
& $probe -UserApproved -WaitSeconds 0
exit $LASTEXITCODE
