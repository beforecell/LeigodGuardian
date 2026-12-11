param([Parameter(Mandatory)][int]$BrowserPid)

$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
$process=Get-Process -Id $BrowserPid
if ($process.ProcessName -ne 'chrome' -or $process.MainWindowHandle -eq [IntPtr]::Zero) {
    throw 'A visible Chrome window from the dedicated official login session is required.'
}
$root=[Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
$scope=[Windows.Automation.TreeScope]::Descendants
$element=[Windows.Automation.AutomationElement]
$condition=[Windows.Automation.Condition]
$properties=[Windows.Automation.PropertyCondition]
$kind=[Windows.Automation.ControlType]
$valuePattern=[Windows.Automation.ValuePattern]::Pattern

function Is-VipAddress([string]$value) {
    $uri=$null
    if (!$value -or ![Uri]::TryCreate($value,[UriKind]::Absolute,[ref]$uri)) {return $false}
    return $uri.Scheme -eq 'https' -and $uri.Host -eq 'vip.leigod.com' -and $uri.IsDefaultPort -and
        $uri.AbsolutePath -ceq '/user.html' -and !$uri.UserInfo
}

$docs=$root.FindAll($scope,$properties::new($element::ControlTypeProperty,$kind::Document))
$matches=@()
foreach($doc in $docs) {
    $pattern=$null
    if($doc.Current.IsOffscreen -or $doc.Current.ProcessId -ne $BrowserPid) {continue}
    $ownAddress=$false
    if($doc.TryGetCurrentPattern($valuePattern,[ref]$pattern)) { $ownAddress=Is-VipAddress $pattern.Current.Value }
    if($ownAddress){$matches+= $doc}
}

$output=[ordered]@{VerifiedVisibleDocuments=$matches.Count}
if($matches.Count -eq 1){
    $labels=@('未暂停','已暂停','暂停','暂停时长','恢复','恢复时长','开启时长','计时中')
    foreach($label in $labels) {
        $hits=$matches[0].FindAll($scope,$properties::new($element::NameProperty,$label))
        $visible=@($hits | Where-Object { !$_.Current.IsOffscreen })
        $activatable=@($visible | Where-Object {
            $pattern=$null
            ($_.Current.ControlType -eq $kind::Button -or $_.Current.ControlType -eq $kind::Hyperlink) -and $_.Current.IsEnabled -and
                $_.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$pattern)
        })
        if($visible.Count -gt 0) { $output[$label]=[ordered]@{Visible=$visible.Count; InvokableControls=$activatable.Count; ControlTypes=@($visible | ForEach-Object {$_.Current.ControlType.ProgrammaticName} | Sort-Object -Unique)} }
    }
}
$output | ConvertTo-Json -Depth 4
