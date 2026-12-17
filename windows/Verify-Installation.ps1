# Exercise real dialogs only on a fresh hosted Windows worker.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package,[Parameter(Mandatory)][string]$Previous)

$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'Requires disposable hosted Windows.'
}

$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Parachuting'
$link=Join-Path ([Environment]::GetFolderPath('Programs')) 'Parachuting.lnk'
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Parachuting'
$exe=Join-Path $root 'Parachuting.exe'
$uninstall=Join-Path $root 'Uninstall.exe'
foreach ($path in $root,$link,$key) {
    if (Test-Path -LiteralPath $path) { throw 'Expected a fresh runner.' }
}
if (Get-Process -Name Parachuting -ErrorAction SilentlyContinue) { throw 'Already running.' }

# Run each package in a separate STA process. The hosted desktop need not expose
# a UI Automation tree. Drive the actual form on its own message loop.
$driver=Join-Path $env:RUNNER_TEMP 'ParachutingSetupCheck.exe'
Add-Type -ReferencedAssemblies System.Windows.Forms -OutputType ConsoleApplication -OutputAssembly $driver -TypeDefinition @"
using System;
using System.Reflection;
using System.Windows.Forms;

public static class SetupCheck {
    static string next;
    static Button Find(Control root) {
        foreach (Control child in root.Controls) {
            if (!child.Visible || !child.Enabled) continue;
            var button = child as Button;
            if (button != null && button.Text == next) return button;
            var nested = Find(child);
            if (nested != null) return nested;
        }
        return null;
    }

    static void OnIdle(object sender, EventArgs args) {
        if (next == null) return;
        foreach (Form form in Application.OpenForms) {
            if (form.Text != "Parachuting setup" || !form.Visible) continue;
            Button button = Find(form);
            if (button == null) return;
            Console.WriteLine("Invoking setup button " + next);
            next = next == "Finish" ? null : "Finish";
            button.PerformClick();
            return;
        }
    }

    [STAThread]
    public static int Main(string[] args) {
        if (Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted") return 3;
        next = args[1];
        var assembly = Assembly.LoadFile(args[0]);
        Application.Idle += OnIdle;
        int result = (int)assembly.EntryPoint.Invoke(null, new object[] { new string[0] });
        return next == null ? result : 4;
    }
}
"@

# The registered helper uses a native OK/Cancel message box. Accept only its
# exact window and IDOK control, after checking the helper path and digest.
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class RemovalDialog {
    delegate bool Visit(IntPtr window, IntPtr param);
    [DllImport("user32")] static extern bool EnumWindows(Visit callback, IntPtr param);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int count);
    [DllImport("user32")] static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32")] static extern bool PostMessage(IntPtr window, uint msg, IntPtr wp, IntPtr lp);
    public static bool Accept(uint owner) {
        bool sent = false;
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid != owner || !IsWindowVisible(h)) return true;
            var text = new StringBuilder(128);
            GetClassName(h, text, text.Capacity);
            if (text.ToString() != "#32770") return true;
            GetWindowText(h, text, text.Capacity);
            if (text.ToString() != "Uninstall Parachuting") return true;
            var ok = GetDlgItem(h, 1);
            if (ok == IntPtr.Zero || !IsWindowEnabled(ok) || GetDlgItem(h, 2) == IntPtr.Zero) return true;
            sent = PostMessage(h, 0x111, (IntPtr)1, ok);
            return !sent;
        }, IntPtr.Zero);
        return sent;
    }
}
"@

function Confirm-SetupExit($Process,[int]$Timeout=60000) {
    # Windows PowerShell can lose ExitCode after WaitForExit without a retained handle.
    [void]$Process.Handle
    if (!$Process.WaitForExit($Timeout)) { throw 'Package process timed out.' }
    if ($Process.ExitCode -ne 0) { throw ('Package exit code was ['+$Process.ExitCode+'].') }
}

function Install-PackageVersion($Directory,$Action) {
    $setup=(Resolve-Path -LiteralPath (Join-Path $Directory 'ParachutingSetup.exe')).Path
    $process=Start-Process -FilePath $driver -ArgumentList ('"{0}" {1}' -f $setup,$Action) -NoNewWindow -PassThru
    Confirm-SetupExit $process 180000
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
$until=[DateTime]::UtcNow.AddSeconds(45)
while (![RemovalDialog]::Accept($process.Id)) {
    if ($process.HasExited -or [DateTime]::UtcNow -ge $until) { throw 'Uninstaller OK dialog unavailable.' }
    Start-Sleep -Milliseconds 250
}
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
