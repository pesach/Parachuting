# Exercise real dialogs only on a fresh hosted Windows worker.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$Previous)

$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'Requires disposable hosted Windows.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Parachuting'
$link=Join-Path ([Environment]::GetFolderPath('Programs')) 'Parachuting.lnk'
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Parachuting'
$exe=Join-Path $root 'Parachuting.exe'
$uninstall=Join-Path $root 'Uninstall.exe'
foreach ($path in $root,$link,$key) {
    if (Test-Path -LiteralPath $path) { throw 'Expected a fresh runner.' }
}
if (Get-Process -Name Parachuting -ErrorAction SilentlyContinue) { throw 'Already running.' }

function Invoke-SetupButton($Process,[string]$Label) {
    $until=[DateTime]::UtcNow.AddMinutes(3)
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$Label)
    while ([DateTime]::UtcNow -lt $until) {
        Start-Sleep -Milliseconds 300
        $Process.Refresh()
        if ($Process.HasExited) { throw ('Exited before '+$Label) }
        if ($Process.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        try {
            $dialog=[System.Windows.Automation.AutomationElement]::FromHandle($Process.MainWindowHandle)
            if (!$dialog) { continue }
            $button=$dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
            if (!$button -or !$button.Current.IsEnabled -or $button.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button) { continue }
            $pattern=$button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        } catch [System.Windows.Automation.ElementNotAvailableException],[System.Runtime.InteropServices.COMException] {
            continue
        }
        # Reacquire a transient element, but never replay an uncertain invocation.
        $pattern.Invoke()
        return
    }
    throw ('Dialog timeout waiting for '+$Label)
}

function Confirm-SetupExit($Process) {
    if (!$Process.WaitForExit(60000) -or $Process.ExitCode -ne 0) { throw 'Package process failed.' }
}

function Install-PackageVersion($Directory,$Action) {
    $process=Start-Process -FilePath (Join-Path $Directory 'ParachutingSetup.exe') -PassThru
    Invoke-SetupButton $process $Action
    Invoke-SetupButton $process 'Finish'
    Confirm-SetupExit $process
    if ((Get-ItemPropertyValue -LiteralPath $key -Name InstallLocation) -ne $root) { throw 'Registration mismatch.' }
    # The pinned Preview 12 installer recorded AssemblyVersion. Only the upgrade has a release label.
    if ($Action -eq 'Update' -and (Get-ItemPropertyValue -LiteralPath $key -Name DisplayVersion) -cne (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion) {
        throw 'Installed Apps version differs from the upgraded executable.'
    }
    $shell=New-Object -ComObject WScript.Shell
    if ($shell.CreateShortcut($link).TargetPath -ne $exe) { throw 'Wrong shortcut.' }
    if ((Get-FileHash $exe).Hash -ne (Get-FileHash (Join-Path $Directory 'Parachuting\Parachuting.exe')).Hash) { throw 'Wrong binary.' }
    Confirm-SetupExit (Start-Process -FilePath $uninstall -ArgumentList '/verify' -WindowStyle Hidden -PassThru)
    Start-Process -FilePath $link
    $until=[DateTime]::UtcNow.AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 500
        $app=Get-Process -Name Parachuting -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
    } until (($app -and $app.MainWindowHandle -ne [IntPtr]::Zero) -or [DateTime]::UtcNow -ge $until)
    if (!$app -or $app.MainWindowHandle -eq [IntPtr]::Zero) { throw 'Start menu launch failed.' }
    [void]$app.Handle
    if (!$app.CloseMainWindow() -or !$app.WaitForExit(20000) -or $app.ExitCode -ne 0) { throw 'Application did not exit cleanly.' }
    Write-Output ($Action+' and Start menu launch passed.')
}

Install-PackageVersion $Previous 'Install'
$oldHash=(Get-FileHash $exe).Hash
$document=Join-Path $Package 'SHA256SUMS.txt'
Copy-Item -LiteralPath $document -Destination $root
Install-PackageVersion $Package 'Update'
$backup=@(Get-ChildItem -LiteralPath (Split-Path $root) -Directory -Filter 'Parachuting-previous-*')
if ($backup.Count -ne 1 -or (Get-FileHash (Join-Path $backup[0].FullName 'Parachuting.exe')).Hash -ne $oldHash) {
    throw 'Prior installation missing.'
}
Copy-Item -LiteralPath $document -Destination $root
# Exercise the registered launcher. It copies itself outside the installation and exits.
$registered=Get-ItemPropertyValue -LiteralPath $key -Name UninstallString
if ($registered -ne ('"{0}"' -f $uninstall)) { throw 'Unexpected uninstall command.' }
$launcher=Start-Process -FilePath $registered.Trim('"') -PassThru
Confirm-SetupExit $launcher
$children=@(Get-CimInstance -ClassName Win32_Process -Filter ('ParentProcessId = '+$launcher.Id) |
    Where-Object { $_.Name -match '^Parachuting-[0-9a-f]{32}\.exe$' })
if ($children.Count -ne 1) { throw 'Expected one uninstall helper.' }
$process=Get-Process -Id $children[0].ProcessId
[void]$process.Handle
$temp=(Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
if ((Get-Item -LiteralPath $process.Path).Directory.FullName -ne $temp -or
    (Get-FileHash -LiteralPath $process.Path).Hash -ne (Get-FileHash -LiteralPath $uninstall).Hash) {
    throw 'Unrecognized uninstall helper.'
}
Invoke-SetupButton $process 'OK'
Confirm-SetupExit $process
foreach ($path in $exe,$link,$key,$uninstall,(Join-Path $root 'runtime\python.exe')) {
    if (Test-Path -LiteralPath $path) { throw 'Removal left an installed component.' }
}
foreach ($folder in $root,$backup[0].FullName) {
    if ((Get-FileHash (Join-Path $folder 'SHA256SUMS.txt')).Hash -ne (Get-FileHash $document).Hash) {
        throw 'A file outside the package inventory changed.'
    }
}
Write-Output 'Upgrade backup, uninstall and unowned file preservation passed.'