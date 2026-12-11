[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wm = Join-Path $env:WINDIR 'System32\WinMetadata'
$csc = Join-Path $fw 'csc.exe'
$refs = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
    'System.Runtime.Serialization.dll', 'System.Xml.dll', 'System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll',
    'WPF\WindowsBase.dll', 'WPF\UIAutomationClient.dll', 'WPF\UIAutomationTypes.dll'
) | ForEach-Object { '/reference:' + (Join-Path $fw $_) }
$refs += @('Foundation','Globalization','Graphics','Media','Storage') |
    ForEach-Object { '/reference:' + (Join-Path $wm "Windows.$_.winmd") }
$files = Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName
$common = @('/nologo','/utf8output','/warn:4','/optimize+','/platform:x64','/win32manifest:src\Application.manifest')
function Invoke-Csc([string[]]$CompilerArguments) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $csc
    $start.WorkingDirectory = $PSScriptRoot
    $start.Arguments = ($CompilerArguments | ForEach-Object { '"{0}"' -f $_ }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    $compiler = [Diagnostics.Process]::Start($start)
    try {
        $standardOutput = $compiler.StandardOutput.ReadToEndAsync()
        $standardError = $compiler.StandardError.ReadToEndAsync()
        $compiler.WaitForExit()
        if ($standardOutput.Result) { Write-Host $standardOutput.Result.TrimEnd() }
        if ($standardError.Result) { Write-Host $standardError.Result.TrimEnd() }
        if ($compiler.ExitCode -ne 0) { throw "C# compilation failed (exit $($compiler.ExitCode))" }
    } finally {
        $compiler.Dispose()
    }
}

if ($Test) {
    $fixtureArgs = @('/target:winexe', '/out:build\GuardianFixture.exe', '/reference:System.Windows.Forms.dll',
        '/reference:System.Drawing.dll', 'tests\Fixture.cs')
    Invoke-Csc ($common + $fixtureArgs)
    $testArgs = @('/target:exe', '/out:build\GuardianTests.exe', '/main:LeigodGuardian.TestSuite')
    $testFiles = @('tests\TestSuite.cs', 'tests\ChromiumTest.cs', 'tests\VipPageTest.cs')
    Invoke-Csc ($common + $refs + $testArgs + $files + $testFiles)
    $output = 'build\GuardianTests.exe'
} else {
    $output = 'build\LeigodGuardian.exe'
    $appArgs = @('/target:winexe', "/out:$output", '/main:LeigodGuardian.Program')
    if (Test-Path -LiteralPath 'src\Guardian.ico') { $appArgs += '/win32icon:src\Guardian.ico' }
    Invoke-Csc ($common + $refs + $appArgs + $files)
    Copy-Item -LiteralPath $output -Destination 'LeigodGuardian.exe' -Force
}
Get-FileHash -LiteralPath $output
