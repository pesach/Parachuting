# Run from a source checkout with CPython 3.13 x64 and .[dev,voice] installed in a fresh venv.
[CmdletBinding()]
param(
    [string]$Venv = (Join-Path $PSScriptRoot '..\.venv'),
    [string]$OutputRoot = (Join-Path $PSScriptRoot '..\dist'),
    [switch]$DesktopOnly,
    [switch]$RuntimeOnly,
    [ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$SigningThumbprint,
    [uri]$TimestampUrl
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$manifest = '/win32manifest:' + (Join-Path $PSScriptRoot 'Parachuting.manifest')
$common = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warnaserror+', $manifest,
    '/r:System.Windows.Forms.dll', '/r:Microsoft.CSharp.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll')
$common += '/win32icon:' + (Join-Path $PSScriptRoot 'Parachuting.ico')
$version = Join-Path $PSScriptRoot 'Version.cs'

function Protect-ParachutingBinary([string]$Path) {
    if (!$SigningThumbprint) { return }
    if (!$TimestampUrl -or $TimestampUrl.Scheme -ne 'https') { throw 'Supply an HTTPS RFC 3161 timestamp URL.' }
    $tool = (Get-Command 'signtool.exe' -CommandType Application -ErrorAction Stop).Source
    & $tool sign /sha1 $SigningThumbprint /fd SHA256 /tr $TimestampUrl.AbsoluteUri /td SHA256 $Path
    if ($LASTEXITCODE) { throw 'Code signing failed.' }
    & $tool verify /pa $Path
    if ($LASTEXITCODE) { throw 'Signature verification failed.' }
}

$release = (New-Item -ItemType Directory -Path (Join-Path $OutputRoot (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))).FullName
$app = (New-Item -ItemType Directory -Path (Join-Path $release 'Parachuting')).FullName
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $app

if (!$RuntimeOnly) {
    $refs = @('/r:Accessibility.dll', '/r:System.Drawing.dll', '/r:System.Xaml.dll', '/r:System.Web.Extensions.dll', '/r:System.Security.dll', '/r:System.Net.Http.dll')
    foreach ($name in 'PresentationCore','PresentationFramework','WindowsBase','WindowsFormsIntegration','UIAutomationClient','UIAutomationProvider','UIAutomationTypes','System.Speech') {
        $refs += '/r:' + (Join-Path $framework ('WPF\' + $name + '.dll'))
    }
    foreach ($name in 'System.Runtime','System.Runtime.WindowsRuntime','System.Runtime.InteropServices.WindowsRuntime') {
        $refs += '/r:' + (Join-Path $framework ($name + '.dll'))
    }
    # The .NET Framework WinRT projection targets the unified Windows metadata.
    $sdk = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue).KitsRoot10
    if (!$sdk) { $sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10' }
    $metadata = Get-ChildItem -Path (Join-Path $sdk 'UnionMetadata\10.*\Windows.winmd') -File -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
    if (!$metadata) { throw 'Install the Windows 10 or 11 SDK to build the desktop camera controls.' }
    $refs += '/r:' + $metadata.FullName
    $sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Where-Object { $_.Name -notin 'Setup.cs','Uninstall.cs' }).FullName
    & $csc @common @refs /main:Program ('/resource:' + (Join-Path $PSScriptRoot 'Panel.xaml') + ',Panel.xaml') ('/out:' + (Join-Path $app 'Parachuting.exe')) @sources
    if ($LASTEXITCODE) { throw 'Desktop compilation failed.' }
    Protect-ParachutingBinary (Join-Path $app 'Parachuting.exe')
}

if ($DesktopOnly) { Write-Output $app; return }
$site = (Resolve-Path -LiteralPath (Join-Path $Venv 'Lib\site-packages')).ProviderPath
# Use the PSF embeddable build, not a machine-specific venv launcher or Windows Store interpreter.
$archive = 'python-3.13.14-embed-amd64.zip'
$expectedHash = '90b4e5b9898b72d744650524bff92377c367f44bd5fbd09e3148656c080ad907'
$cache = Join-Path (Split-Path -Parent $release) $archive
if (!(Test-Path -LiteralPath $cache)) {
    $part = $cache + '.' + [Guid]::NewGuid().ToString('N') + '.part'
    try {
        Invoke-WebRequest -UseBasicParsing -Uri ('https://www.python.org/ftp/python/3.13.14/' + $archive) -OutFile $part
        if ((Get-FileHash -LiteralPath $part -Algorithm SHA256).Hash -ne $expectedHash) {
            throw 'Embedded CPython digest differs from the PSF release checksum.'
        }
        try {
            Move-Item -LiteralPath $part -Destination $cache -ErrorAction Stop
        } catch [IO.IOException] {
            if (!(Test-Path -LiteralPath $cache) -or (Get-FileHash -LiteralPath $cache -Algorithm SHA256).Hash -ne $expectedHash) { throw }
        }
    } finally {
        Remove-Item -LiteralPath $part -Force -ErrorAction SilentlyContinue
    }
} elseif ((Get-FileHash -LiteralPath $cache -Algorithm SHA256).Hash -ne $expectedHash) {
    Remove-Item -LiteralPath $cache -Force -ErrorAction SilentlyContinue
    throw 'Cached embedded CPython digest differs from the PSF release checksum. Re-run build to re-download.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$runtime = Join-Path $app 'runtime'
[System.IO.Compression.ZipFile]::ExtractToDirectory($cache, $runtime)
Set-Content -LiteralPath (Join-Path $runtime 'python313._pth') -Encoding Ascii -Value @('python313.zip', '.', 'Lib\site-packages', 'import site')
$packages = Join-Path $runtime 'Lib\site-packages'

# Copy only wheel-owned runtime files. Never copy .env, editable paths or the rest of a development environment.
$records = & (Join-Path $Venv 'Scripts\python.exe') -I -B (Join-Path $PSScriptRoot 'dependencies.py')
if ($LASTEXITCODE -or !$records) { throw 'Could not resolve Windows runtime dependencies.' }
foreach ($path in $records) {
    $record = Join-Path $site $path
    foreach ($entry in Import-Csv -LiteralPath $record -Header 'Name','Hash','Length') {
        $rel = $entry.Name
        if ($rel -match '^\.\./|\.pyc$|/direct_url\.json$') { continue }
        if ($rel -match '(^|/)\.\.(/|$)|[:\\]|^/') { throw ('Unsafe wheel entry in ' + $path) }
        # Pythonwin is a separate IDE. Keep pywin32 bindings for MCP and Codex child jobs.
        if ($rel -match '^(pythonwin/|PyWin32\.chm$|_sounddevice_data/portaudio-binaries/libportaudio(arm64|32bit))') { continue }
        $destination = Join-Path $packages $rel
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
        [IO.File]::Copy((Join-Path $site $rel), $destination)
    }
}
$sourceRoot = Join-Path $repo 'src'
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $sourceRoot 'freefall') -File -Recurse -Filter '*.py') {
    $target = Join-Path $packages $file.FullName.Substring($sourceRoot.Length + 1)
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    [IO.File]::Copy($file.FullName, $target)
}
& (Join-Path $runtime 'python.exe') -B -I -c 'import onnx_asr, onnxruntime, numpy, freefall.windows_audio, freefall.windows, freefall.cli, freefall.server, freefall.mcp, mcp, sounddevice, win32api, win32job, pythoncom, PIL.Image, ssl'
if ($LASTEXITCODE) { throw 'Embedded Python failed import verification.' }
if ($RuntimeOnly) { Write-Output $runtime; return }

# Bind removal to this build. Uninstall only files whose installed bytes still match.
$inventory = Join-Path $release 'installed.sha256'
Get-ChildItem -LiteralPath $app -File -Recurse | ForEach-Object {
    (Get-FileHash -LiteralPath $_.FullName).Hash + ' ' + $_.FullName.Substring($app.Length + 1)
} | Set-Content -LiteralPath $inventory -Encoding utf8
$remove = Join-Path $app 'Uninstall.exe'
& $csc @common /define:UNINSTALLER ('/resource:' + $inventory + ',installed.sha256') ('/out:' + $remove) $version (Join-Path $PSScriptRoot 'Credentials.cs') (Join-Path $PSScriptRoot 'Uninstall.cs')
if ($LASTEXITCODE) { throw 'Uninstaller compilation failed.' }
Protect-ParachutingBinary $remove
$zip = Join-Path $release 'Parachuting-Windows-x64.zip'
[System.IO.Compression.ZipFile]::CreateFromDirectory($app, $zip)
$setup = Join-Path $release 'ParachutingSetup.exe'
& $csc @common /define:INSTALLER ('/resource:' + $zip + ',Parachuting.zip') ('/out:' + $setup) $version (Join-Path $PSScriptRoot 'Setup.cs')
if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
Protect-ParachutingBinary $setup
$hashes = Get-FileHash -LiteralPath $zip,$setup -Algorithm SHA256
$sums = Join-Path $release 'SHA256SUMS.txt'
($hashes | ForEach-Object { $_.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_.Path) }) | Set-Content -LiteralPath $sums -Encoding Ascii
$hashes | Select-Object Path,Hash
