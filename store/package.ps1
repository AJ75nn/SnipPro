# Makes dist\SnipPro.msix for the Microsoft Store. It needs the .NET SDK and the Windows SDK.
#   powershell -ExecutionPolicy Bypass -File store\package.ps1 [version]
# The package is not signed: the Store does that. Windows installs it only from there.
param([string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\dist\store"
if (Test-Path $out) { Remove-Item $out -Recurse }
$assets = (New-Item "$out\app\Assets" -ItemType Directory).FullName

function Invoke-Tool([string]$Tool) {
    & $Tool @args
    if ($LASTEXITCODE) { throw "$Tool ended with code $LASTEXITCODE" }
}
$sdk = Get-Item "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName

# All pictures come from the one icon. "unplated" ones are drawn as they are, without a plate in the color of Windows behind them.
Add-Type -AssemblyName System.Drawing
$icon = [System.Drawing.Image]::FromFile("$root\docs\img\icon.png")
function Save-Icon([string]$Name, [int]$Size, [int]$IconSize = $Size) {
    $picture = New-Object System.Drawing.Bitmap $Size, $Size
    $graphics = [System.Drawing.Graphics]::FromImage($picture)
    $graphics.InterpolationMode = 'HighQualityBicubic'
    $graphics.PixelOffsetMode = 'HighQuality'
    $edge = ($Size - $IconSize) / 2
    $graphics.DrawImage($icon, $edge, $edge, $IconSize, $IconSize)
    $graphics.Dispose()
    $picture.Save("$assets\$Name.png", [System.Drawing.Imaging.ImageFormat]::Png)
    $picture.Dispose()
}
foreach ($scale in 1, 2) {
    Save-Icon "Store.scale-${scale}00" (50 * $scale)
    Save-Icon "Icon.scale-${scale}00" (44 * $scale)
    Save-Icon "Tile.scale-${scale}00" (150 * $scale) (96 * $scale)
}
foreach ($size in 16, 20, 24, 32, 40, 48, 64, 256) {
    foreach ($form in 'unplated', 'lightunplated') { Save-Icon "Icon.targetsize-${size}_altform-$form" $size }
}
$icon.Dispose()

# Windows only finds those pictures through an index. It is made before the app is there, so it holds nothing else.
$manifest = "$out\app\AppxManifest.xml"
Invoke-Tool "$sdk\makepri.exe" createconfig /cf "$out\pictures.xml" /dq en-US /o
# Without this part it would be split into one index per scale, which only a bundle of packages can use.
$config = [xml](Get-Content "$out\pictures.xml")
[void]$config.resources.RemoveChild($config.resources.packaging)
$config.Save("$out\pictures.xml")
Invoke-Tool "$sdk\makepri.exe" new /pr "$out\app" /cf "$out\pictures.xml" /mn "$PSScriptRoot\AppxManifest.xml" /of "$out\app\resources.pri" /o

Invoke-Tool dotnet publish "$root\src" -c Release -r win-x64 --self-contained -p:DebugType=none "-p:Version=$Version" -o "$out\app"
(Get-Content "$PSScriptRoot\AppxManifest.xml" -Raw -Encoding UTF8).Replace('VERSION.0', "$Version.0") | Set-Content $manifest -Encoding UTF8
Invoke-Tool "$sdk\makeappx.exe" pack /d "$out\app" /p "$root\dist\SnipPro.msix" /o
