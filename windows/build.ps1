# Run from a source checkout with CPython 3.13 x64 and .[dev,voice] installed in a fresh venv.
[CmdletBinding()]
param(
    [string]$Venv = (Join-Path $PSScriptRoot '..\.venv'),
    [string]$OutputRoot = (Join-Path $PSScriptRoot '..\dist'),
    [switch]$DesktopOnly,
    [switch]$RuntimeOnly
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$site = (Resolve-Path -LiteralPath (Join-Path $Venv 'Lib\site-packages')).ProviderPath
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$manifest = '/win32manifest:' + (Join-Path $PSScriptRoot 'Parachuting.manifest')
$common = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warnaserror+', $manifest,
    '/r:System.Windows.Forms.dll', '/r:Microsoft.CSharp.dll', '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll')
$release = (New-Item -ItemType Directory -Path (Join-Path $OutputRoot (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))).FullName
$app = (New-Item -ItemType Directory -Path (Join-Path $release 'Parachuting')).FullName
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $app

if (!$RuntimeOnly) {
    $refs = @('/r:Accessibility.dll', '/r:System.Drawing.dll', '/r:System.Xaml.dll', '/r:System.Web.Extensions.dll', '/r:System.Security.dll', '/r:System.Net.Http.dll')
    foreach ($name in 'PresentationCore','PresentationFramework','WindowsBase','WindowsFormsIntegration','UIAutomationClient','UIAutomationProvider','UIAutomationTypes','System.Speech') {
        $refs += '/r:' + (Join-Path $framework ('WPF\' + $name + '.dll'))
    }
    $sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Where-Object Name -ne 'Setup.cs').FullName
    & $csc @common @refs /main:Program ('/resource:' + (Join-Path $PSScriptRoot 'Panel.xaml') + ',Panel.xaml') ('/out:' + (Join-Path $app 'Parachuting.exe')) @sources
    if ($LASTEXITCODE) { throw 'Desktop compilation failed.' }
}

if ($DesktopOnly) { Write-Output $app; return }
# Use the PSF embeddable build, not a machine-specific venv launcher or Windows Store interpreter.
$archive = 'python-3.13.14-embed-amd64.zip'
$cache = Join-Path (Split-Path -Parent $release) $archive
if (!(Test-Path -LiteralPath $cache)) {
    Invoke-WebRequest -UseBasicParsing -Uri ('https://www.python.org/ftp/python/3.13.14/' + $archive) -OutFile $cache
}
if ((Get-FileHash -LiteralPath $cache -Algorithm SHA256).Hash -ne '90b4e5b9898b72d744650524bff92377c367f44bd5fbd09e3148656c080ad907') {
    throw 'Embedded CPython digest differs from the PSF release checksum.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$runtime = Join-Path $app 'runtime'
[System.IO.Compression.ZipFile]::ExtractToDirectory($cache, $runtime)
Set-Content -LiteralPath (Join-Path $runtime 'python313._pth') -Encoding Ascii -Value @('python313.zip', '.', 'Lib\site-packages', 'import site')
$packages = Join-Path $runtime 'Lib\site-packages'

# Copy only wheel-owned runtime files. Never copy .env, editable paths or the rest of a development environment.
$distributions = @('colorama-0.4.6', 'pywin32-312')
foreach ($line in Get-Content -LiteralPath (Join-Path $repo 'pyproject.toml')) {
    if ($line -match '^\s*(?:voice = \[)?"([\w-]+)==([\d.]+)"') {
        $distributions += ($Matches[1].Replace('-', '_').ToLowerInvariant() + '-' + $Matches[2])
    }
}
foreach ($dist in $distributions) {
    $record = Join-Path $site ($dist + '.dist-info\RECORD')
    foreach ($entry in Import-Csv -LiteralPath $record -Header 'Name','Hash','Length') {
        $rel = $entry.Name
        if ($rel -match '^\.\./|\.pyc$|/direct_url\.json$') { continue }
        if ($rel -match '(^|/)\.\.(/|$)|[:\\]|^/') { throw ('Unsafe wheel entry in ' + $dist) }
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
& (Join-Path $runtime 'python.exe') -B -I -c 'import freefall.windows, freefall.cli, freefall.server, freefall.mcp, mcp, sounddevice, win32api, PIL.Image, ssl'
if ($LASTEXITCODE) { throw 'Embedded Python failed import verification.' }
if ($RuntimeOnly) { Write-Output $runtime; return }

$zip = Join-Path $release 'Parachuting-Windows-x64.zip'
[System.IO.Compression.ZipFile]::CreateFromDirectory($app, $zip)
$setup = Join-Path $release 'ParachutingSetup.exe'
& $csc @common ('/resource:' + $zip + ',Parachuting.zip') ('/out:' + $setup) (Join-Path $PSScriptRoot 'Setup.cs')
if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
Get-FileHash -LiteralPath $zip,$setup | Select-Object Path,Hash
