# Builds Hang It Out as a signed MSIX package:
#   artifacts\msix\HangItOut-<version>-x64.msix
#
# Run from the repository root:
#   powershell -NoProfile -File tools\make-msix.ps1                       # test-signed
#   powershell -NoProfile -File tools\make-msix.ps1 -Pfx cert.pfx -PfxPassword ...
#   powershell -NoProfile -File tools\make-msix.ps1 -Thumbprint <sha1>    # from the certificate store
#   powershell -NoProfile -File tools\make-msix.ps1 -Register             # also install the build for testing
#
# For the Microsoft Store, use the identity Partner Center gives the app
# (Product management > Product identity); the Store signs the package:
#   powershell -NoProfile -File tools\make-msix.ps1 -Store -IdentityName <Package/Identity/Name> `
#     -Publisher "CN=<Package/Identity/Publisher>" -PublisherName "<Package/Properties/PublisherDisplayName>"
#
# The package's publisher must be the signing certificate's subject. Without
# a certificate, a self-signed test one for -Publisher is made (once) in your
# certificate store; a package signed with it installs only where that
# certificate is trusted, so it is for testing. -Register installs the
# unpacked build directly, which Developer Mode allows without trusting it.
param(
  [string]$Version,
  [string]$IdentityName = 'HangItOut',
  [string]$Publisher = 'CN=Luziv',
  [string]$PublisherName = 'Luziv',
  [string]$Pfx,
  [string]$PfxPassword,
  [string]$Thumbprint,
  [string]$TimestampUrl,
  [switch]$Register,
  [switch]$Store
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$app = Join-Path $root 'src\HangItOut\HangItOut.csproj'
$shell = Join-Path $root 'src\HangItOut.Shell\HangItOut.Shell.csproj'
if (-not $Version) { $Version = ([xml](Get-Content $app)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
$packageVersion = (($Version -split '[-+]')[0] + '.0.0.0').Split('.')[0..3] -join '.'

$work = Join-Path $root 'artifacts\msix'
$layout = Join-Path $work 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
New-Item -ItemType Directory -Force $layout | Out-Null

# The tools that come with the Windows SDK build tools package.
$sdk = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" -Recurse -Filter makeappx.exe |
  Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $sdk) { throw 'makeappx.exe not found: build the app once so NuGet restores Microsoft.Windows.SDK.BuildTools.' }
$makeappx = $sdk.FullName
$signtool = Join-Path $sdk.DirectoryName 'signtool.exe'

"Publishing the app ($Version)..."
dotnet publish $app -c Release -r win-x64 -o $layout -p:Version=$Version | Out-Host
if ($LASTEXITCODE) { throw 'Publishing the app failed.' }
"Publishing the File Explorer command..."
$shellOut = Join-Path $work 'shell'
dotnet publish $shell -c Release -o $shellOut -p:Version=$Version | Out-Host
if ($LASTEXITCODE) { throw 'Publishing the File Explorer command failed.' }
Copy-Item (Join-Path $shellOut 'HangItOut.Shell.dll') $layout
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $layout 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $layout
Get-ChildItem $layout -Filter *.pdb | Remove-Item

# Packaged, WinUI reads the app's resources from resources.pri.
Copy-Item (Join-Path $layout 'HangItOut.pri') (Join-Path $layout 'resources.pri')

# Start menu, taskbar and tile images, from the icon: twice their nominal
# size, so they are sharp on high-DPI screens.
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'IconCutter.cs')) -ReferencedAssemblies System.Drawing
$icon = [System.Drawing.Bitmap]::FromFile((Join-Path $root 'art\icon.png'))
$assets = Join-Path $layout 'Assets\Package'
New-Item -ItemType Directory -Force $assets | Out-Null
function Image([string]$name, [int]$w, [int]$h, [double]$fill) {
  $side = [int][Math]::Round([Math]::Min($w, $h) * $fill)
  $square = [IconCutter]::Scale($icon, $side, 0)
  $canvas = New-Object System.Drawing.Bitmap $w, $h, ([System.Drawing.Imaging.PixelFormat]::Format32bppPArgb)
  $g = [System.Drawing.Graphics]::FromImage($canvas); $g.Clear([System.Drawing.Color]::Transparent)
  $g.DrawImage($square, [int](($w - $side) / 2), [int](($h - $side) / 2), $side, $side); $g.Dispose()
  $canvas.Save((Join-Path $assets $name), [System.Drawing.Imaging.ImageFormat]::Png)
  $canvas.Dispose(); $square.Dispose() }
Image 'Square44x44Logo.png' 88 88 1.0
Image 'Square71x71Logo.png' 142 142 0.8
Image 'Square150x150Logo.png' 300 300 0.66
Image 'Square310x310Logo.png' 620 620 0.66
Image 'Wide310x150Logo.png' 620 300 0.66
Image 'StoreLogo.png' 100 100 1.0
Image 'SplashScreen.png' 1240 600 0.5
$icon.Dispose()

# The manifest, with the version, the publisher and the kinds of file the
# File Explorer item is offered for.
$kinds = '.png', '.jpg', '.jpeg', '.gif', '.bmp', '.webp', '.heic', '.tif', '.tiff', '.txt', '.md', '.rtf'
$items = ($kinds | ForEach-Object {
  "            <desktop5:ItemType Type=""$_""><desktop5:Verb Id=""HangItOut"" Clsid=""820D7DB4-97DA-4311-A2A7-2DFECDC7BEA1"" /></desktop5:ItemType>" }) -join "`r`n"
$manifest = (Get-Content -Raw -Encoding UTF8 (Join-Path $root 'packaging\AppxManifest.xml')).
  Replace('$VERSION$', $packageVersion).Replace('$IDENTITYNAME$', [Security.SecurityElement]::Escape($IdentityName)).Replace('$PUBLISHERNAME$', [Security.SecurityElement]::Escape($PublisherName)).
  Replace('$PUBLISHER$', [Security.SecurityElement]::Escape($Publisher)).Replace('$ITEMTYPES$', $items)
[IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object Text.UTF8Encoding $false))

if ($Register) {
  "Installing the unpacked build for testing (Developer Mode)..."
  Get-AppxPackage -Name $IdentityName | Remove-AppxPackage
  Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml')
}

$msix = Join-Path $work ("HangItOut-$Version-x64" + $(if ($Store) { '-store' } else { '' }) + '.msix')
& $makeappx pack /o /h SHA256 /d $layout /p $msix | Where-Object { $_ -notmatch 'as a payload file' } | Out-Host
if ($LASTEXITCODE) { throw 'makeappx failed.' }

if ($Store) {
  # Partner Center signs what it publishes: upload this file as it is.
  "Built $msix ($([Math]::Round((Get-Item $msix).Length / 1MB, 1)) MB) for the Microsoft Store, unsigned."
  return
}

# Signing.
$sign = @('sign', '/fd', 'SHA256')
if ($TimestampUrl) { $sign += @('/tr', $TimestampUrl, '/td', 'SHA256') }
if ($Pfx) {
  $sign += @('/f', $Pfx); if ($PfxPassword) { $sign += @('/p', $PfxPassword) }
} else {
  if (-not $Thumbprint) {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $Publisher -and $_.FriendlyName -eq 'Hang It Out test signing' -and $_.NotAfter -gt (Get-Date) } | Select-Object -First 1
    if (-not $cert) {
      "Making a self-signed test certificate for $Publisher..."
      $cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName 'Hang It Out test signing' `
        -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}') -NotAfter (Get-Date).AddYears(2)
    }
    $Thumbprint = $cert.Thumbprint
    Export-Certificate -Cert $cert -FilePath (Join-Path $work 'HangItOut-test-certificate.cer') | Out-Null
    "Test-signed: installs only where HangItOut-test-certificate.cer is trusted (Local Machine > Trusted People)."
  }
  $sign += @('/sha1', $Thumbprint, '/s', 'My')
}
& $signtool @sign $msix | Out-Host
if ($LASTEXITCODE) { throw 'Signing failed.' }
"Built $msix ($([Math]::Round((Get-Item $msix).Length / 1MB, 1)) MB)"
