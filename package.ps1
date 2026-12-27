$ErrorActionPreference = 'Stop'

$root    = Split-Path -Parent $MyInvocation.MyCommand.Path
$src     = Join-Path $root 'src'
$dist    = Join-Path $root 'dist'
$staging = Join-Path $dist 'staging'
New-Item -ItemType Directory -Path $staging -Force | Out-Null

$csc          = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf          = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
$mainManifest = Join-Path $src 'app.asinvoker.manifest'
$elevManifest = Join-Path $src 'app.manifest'
$icoPath      = Join-Path $root 'assets\ThunderControl.ico'

$mainExe  = Join-Path $staging 'ThunderControl.exe'
$elevExe  = Join-Path $staging 'ThunderControlElevator.exe'
$setupExe = Join-Path $dist 'ThunderControl_Setup.exe'
$portExe  = Join-Path $dist 'ThunderControl_Portable.exe'
$readme   = Join-Path $root 'README.md'

# 1. Build ThunderControl.exe (asInvoker + tray IPC + auto-elevate fallback + custom icon)
$sources = Get-ChildItem -LiteralPath $src -Filter '*.cs' | Select-Object -ExpandProperty FullName
$mainRefs = @(
    "$wpf\PresentationFramework.dll",
    "$wpf\PresentationCore.dll",
    "$wpf\WindowsBase.dll",
    'System.Xaml.dll',
    'System.Management.dll',
    'System.Runtime.Serialization.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll'
) | ForEach-Object { "/r:$_" }

Write-Host "[1/3] Compiling ThunderControl.exe ..." -ForegroundColor Cyan
& $csc /nologo /target:winexe /platform:x64 /optimize+ /utf8output "/win32manifest:$mainManifest" "/win32icon:$icoPath" "/resource:$icoPath,ThunderControl.ico" /out:$mainExe $mainRefs $sources
if ($LASTEXITCODE -ne 0) { throw "ThunderControl compilation failed" }

# 2. Build ThunderControlElevator.exe (requireAdministrator helper + custom icon)
$elevRefs = @(
    "$wpf\PresentationFramework.dll",
    "$wpf\PresentationCore.dll",
    "$wpf\WindowsBase.dll",
    'System.Xaml.dll'
) | ForEach-Object { "/r:$_" }

Write-Host "[2/3] Compiling ThunderControlElevator.exe ..." -ForegroundColor Cyan
& $csc /nologo /target:winexe /platform:x64 /optimize+ /utf8output "/win32manifest:$elevManifest" "/win32icon:$icoPath" "/resource:$icoPath,ThunderControl.ico" /out:$elevExe $elevRefs (Join-Path $root 'elevator\ElevatorProgram.cs')
if ($LASTEXITCODE -ne 0) { throw "ThunderControlElevator compilation failed" }

# 3. Build single-file ThunderControl_Setup.exe with embedded resources + custom icon
$setupRefs = @(
    "$wpf\PresentationFramework.dll",
    "$wpf\PresentationCore.dll",
    "$wpf\WindowsBase.dll",
    'System.Xaml.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll'
) | ForEach-Object { "/r:$_" }

$resArgs = @(
    "/resource:$mainExe,ThunderControl.exe",
    "/resource:$elevExe,ThunderControlElevator.exe",
    "/resource:$readme,README.md",
    "/resource:$icoPath,ThunderControl.ico"
)

Write-Host "[3/3] Packaging single-file ThunderControl_Setup.exe ..." -ForegroundColor Cyan
& $csc /nologo /target:winexe /platform:x64 /optimize+ /utf8output "/win32manifest:$elevManifest" "/win32icon:$icoPath" /out:$setupExe $setupRefs $resArgs (Join-Path $root 'installer\SetupProgram.cs')
if ($LASTEXITCODE -ne 0) { throw "ThunderControl_Setup packaging failed" }

# Also provide standalone single-file portable executable
Copy-Item -LiteralPath $mainExe -Destination $portExe -Force
Remove-Item -LiteralPath $staging -Recurse -Force

Write-Host ""
foreach ($f in @($setupExe, $portExe)) {
    $fi = Get-Item -LiteralPath $f
    $hash = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash
    Write-Host ("OK: {0} ({1:N1} KB)  SHA256={2}" -f $fi.FullName, ($fi.Length / 1KB), $hash) -ForegroundColor Green
}
