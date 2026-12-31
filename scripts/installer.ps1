<#
  Makes the installer of the tray app: one .msix file in artifacts\installer. Needs the Windows SDK (makeappx, signtool).

    For the Microsoft Store, which signs it. Name, publisher and publisher name are under "Product identity" in Partner Center:
      .\scripts\installer.ps1 -ServerAddress https://app.midiora.nl -Name 12345Midiora.Midiora -Publisher "CN=..." -PublisherName "Midiora"

    For your own website, signed with your certificate (Certum: sign in to SimplySign first). With -UpdateAddress, computers look
    there for a new version by themselves; put both files in that folder of the site:
      .\scripts\installer.ps1 -ServerAddress https://app.midiora.nl -Thumbprint 0123... -PublisherName "Midiora" -UpdateAddress https://midiora.nl/download

    To try it on your own computer (Windows 11, PowerShell as administrator, shown at the end):
      .\scripts\installer.ps1 -ServerAddress http://localhost:8090 -Unsigned

  Raise <Version> in Midiora.Desktop.csproj for every version that goes out.
#>
[CmdletBinding(DefaultParameterSetName = 'Store')]
param(
    [Parameter(Mandatory)][string]$ServerAddress,
    [ValidatePattern('^[A-Za-z0-9.-]{3,50}$')][string]$Name = 'Midiora.Midiora',
    [ValidatePattern('^[^<>"{}]{1,100}$')][string]$PublisherName = 'Midiora',
    [Parameter(Mandatory, ParameterSetName = 'Store')][ValidatePattern('^CN=[^<>{}]{1,500}$')][string]$Publisher,
    [Parameter(Mandatory, ParameterSetName = 'Signed')][ValidatePattern('^[0-9A-Fa-f]{40}$')][string]$Thumbprint,
    [Parameter(ParameterSetName = 'Signed')][ValidatePattern('^https://[A-Za-z0-9./-]+[A-Za-z0-9]$')][string]$UpdateAddress,
    [Parameter(ParameterSetName = 'Signed')][string]$TimestampAddress = 'http://time.certum.pl',
    [Parameter(Mandatory, ParameterSetName = 'Unsigned')][switch]$Unsigned
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\artifacts\installer"
$files = "$out\files"

# On a shared computer another program could answer at localhost, so that address is only for trying it out.
if ($ServerAddress -notmatch '^https://[a-z0-9.-]+$' -and -not ($Unsigned -and $ServerAddress -match '^http://localhost(:\d+)?$')) {
    throw 'The server address must look like https://app.midiora.nl'
}
$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $kit) { throw 'The Windows SDK is not on this computer (makeappx.exe).' }
function Invoke-Kit([string]$Tool, [string[]]$Arguments) {
    $said = & "$($kit.DirectoryName)\$Tool.exe" @Arguments
    if ($LASTEXITCODE -ne 0) { $said | Out-Host; throw "$Tool did not work." }
}

if ($Thumbprint) {
    $certificate = Get-Item "Cert:\CurrentUser\My\$Thumbprint" -ErrorAction SilentlyContinue
    if (-not $certificate) { throw 'That certificate is not here. For Certum: sign in to SimplySign Desktop first.' }
    if ($certificate.NotAfter -lt (Get-Date)) { throw "The certificate ran out on $($certificate.NotAfter)." }
    $Publisher = $certificate.Subject # Windows refuses the package when these differ
}
# Windows only takes an unsigned package with this mark, and only from an administrator.
if ($Unsigned) { $Publisher = 'CN=Midiora test, OID.2.25.311729368913984317654407730594956997722=1' }

$version = ([xml](Get-Content "$root\clients\desktop\Midiora.Desktop\Midiora.Desktop.csproj")).Project.PropertyGroup.Version | Where-Object { $_ }
if ($version -notmatch '^[1-9]\d*\.\d+\.\d+$') { throw "The version must look like 1.2.3 (now $version)." }
$version = "$version.0"

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
Write-Host "Building Midiora $version..."
dotnet publish "$root\clients\desktop\Midiora.Desktop\Midiora.Desktop.csproj" -c Release -o $files -v q -nologo -p:ForInstaller=true -p:ContinuousIntegrationBuild=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Building Midiora did not work.' }

$utf8 = [Text.UTF8Encoding]::new($false)
$settings = "$files\appsettings.json"
$text = [IO.File]::ReadAllText($settings)
$filled = $text.Replace('"DefaultAddress": "http://localhost:8080"', "`"DefaultAddress`": `"$ServerAddress`"")
if ($filled -eq $text) { throw 'The server address was not filled in: appsettings.json looks different.' }
[IO.File]::WriteAllText($settings, $filled, $utf8)

$manifest = [IO.File]::ReadAllText("$root\clients\desktop\Installer\AppxManifest.xml").Replace('{Name}', $Name).Replace('{Version}', $version)
$manifest = $manifest.Replace('{Publisher}', [Security.SecurityElement]::Escape($Publisher)).Replace('{PublisherName}', [Security.SecurityElement]::Escape($PublisherName))
[IO.File]::WriteAllText("$files\AppxManifest.xml", $manifest, $utf8)

# The pictures: the tray icon in blue. One place to change them once there is a logo.
Add-Type -AssemblyName System.Drawing
$null = New-Item -ItemType Directory "$files\Assets"
function New-Picture([string]$File, [int]$Size, [double]$Part) {
    $bitmap = [Drawing.Bitmap]::new($Size, $Size)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $circle = [single]($Size * $Part); $edge = [single](($Size - $circle) / 2)
    $g.FillEllipse([Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(29, 78, 216)), $edge, $edge, $circle, $circle)
    $middle = [Drawing.StringFormat]::new(); $middle.Alignment = 'Center'; $middle.LineAlignment = 'Center'
    $font = [Drawing.Font]::new('Segoe UI', [single]($circle * 0.5), [Drawing.FontStyle]::Bold, [Drawing.GraphicsUnit]::Pixel)
    $g.DrawString('M', $font, [Drawing.Brushes]::White, [Drawing.RectangleF]::new(0, 0, $Size, $Size), $middle)
    $g.Dispose(); $bitmap.Save("$files\Assets\$File", [Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
}
New-Picture 'StoreLogo.png' 50 0.96
New-Picture 'Square150x150Logo.scale-200.png' 300 0.6
New-Picture 'Square150x150Logo.scale-100.png' 150 0.6
New-Picture 'Square44x44Logo.scale-200.png' 88 0.96
New-Picture 'Square44x44Logo.scale-100.png' 44 0.96
foreach ($size in 16, 24, 32, 48, 256) { New-Picture "Square44x44Logo.targetsize-${size}_altform-unplated.png" $size 0.98 }
Invoke-Kit makepri 'createconfig', '/cf', "$out\pri.xml", '/dq', 'en-US', '/o'
Invoke-Kit makepri 'new', '/pr', $files, '/cf', "$out\pri.xml", '/mn', "$files\AppxManifest.xml", '/of', "$files\resources.pri", '/o'

$package = "$out\Midiora-$version.msix"
Invoke-Kit makeappx 'pack', '/d', $files, '/p', $package, '/h', 'SHA256', '/o'
if ($Thumbprint) {
    Invoke-Kit signtool 'sign', '/sha1', $Thumbprint, '/fd', 'SHA256', '/tr', $TimestampAddress, '/td', 'SHA256', $package
    Invoke-Kit signtool 'verify', '/pa', $package
}
if ($UpdateAddress) {
    [IO.File]::WriteAllText("$out\Midiora.appinstaller", @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller xmlns="http://schemas.microsoft.com/appx/appinstaller/2018" Version="$version" Uri="$UpdateAddress/Midiora.appinstaller">
  <MainPackage Name="$Name" Publisher="$([Security.SecurityElement]::Escape($Publisher))" Version="$version" ProcessorArchitecture="x64" Uri="$UpdateAddress/Midiora-$version.msix" />
  <UpdateSettings>
    <OnLaunch HoursBetweenUpdateChecks="12" />
    <AutomaticBackgroundTask />
  </UpdateSettings>
</AppInstaller>
"@, $utf8)
}
Remove-Item -Recurse -Force $files, "$out\pri.xml"

Write-Host ("Made: {0} ({1:0} MB)" -f $package, ((Get-Item $package).Length / 1MB)) -ForegroundColor Green
if ($UpdateAddress) { Write-Host "Put this file and Midiora.appinstaller at $UpdateAddress. People open Midiora.appinstaller." }
if ($Unsigned) { Write-Host "To try it, in PowerShell as administrator:`n  Add-AppxPackage -AllowUnsigned -Path `"$package`"`nAnd to remove it:`n  Get-AppxPackage $Name | Remove-AppxPackage" }
