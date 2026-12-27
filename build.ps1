$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$out  = Join-Path $root 'bin'
New-Item -ItemType Directory -Path $out -Force | Out-Null

$csc          = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf          = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
$mainManifest = Join-Path $src 'app.asinvoker.manifest'
$elevManifest = Join-Path $src 'app.manifest'
$icoPath      = Join-Path $root 'assets\ThunderControl.ico'
$exe          = Join-Path $out 'ThunderControl.exe'
$elevSrc      = Join-Path $root 'elevator\ElevatorProgram.cs'
$elevExe      = Join-Path $out 'ThunderControlElevator.exe'

$sources = Get-ChildItem -LiteralPath $src -Filter '*.cs' | Select-Object -ExpandProperty FullName

$refs = @(
    "$wpf\PresentationFramework.dll",
    "$wpf\PresentationCore.dll",
    "$wpf\WindowsBase.dll",
    'System.Xaml.dll',
    'System.Management.dll',
    'System.Runtime.Serialization.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll'
) | ForEach-Object { "/r:$_" }

Write-Host "Building $exe (asInvoker + auto-elevate fallback + tray IPC) ..." -ForegroundColor Cyan
& $csc /nologo /target:winexe /platform:x64 /optimize+ /utf8output "/win32manifest:$mainManifest" "/win32icon:$icoPath" "/resource:$icoPath,ThunderControl.ico" /out:$exe $refs $sources

if ($LASTEXITCODE -ne 0) {
    throw "ThunderControl compilation failed with exit code $LASTEXITCODE"
}

$elevRefs = @(
    "$wpf\PresentationFramework.dll",
    "$wpf\PresentationCore.dll",
    "$wpf\WindowsBase.dll",
    'System.Xaml.dll'
) | ForEach-Object { "/r:$_" }

Write-Host "Building $elevExe (requireAdministrator) ..." -ForegroundColor Cyan
& $csc /nologo /target:winexe /platform:x64 /optimize+ /utf8output "/win32manifest:$elevManifest" "/win32icon:$icoPath" "/resource:$icoPath,ThunderControl.ico" /out:$elevExe $elevRefs $elevSrc

if ($LASTEXITCODE -ne 0) {
    throw "ThunderControlElevator compilation failed with exit code $LASTEXITCODE"
}

$info1 = Get-Item -LiteralPath $exe
$info2 = Get-Item -LiteralPath $elevExe
Write-Host ("OK! Built {0} ({1:N1} KB)" -f $info1.FullName, ($info1.Length / 1024)) -ForegroundColor Green
Write-Host ("OK! Built {0} ({1:N1} KB)" -f $info2.FullName, ($info2.Length / 1024)) -ForegroundColor Green
