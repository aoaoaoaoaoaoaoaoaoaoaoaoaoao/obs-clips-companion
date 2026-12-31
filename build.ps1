$ErrorActionPreference = "Stop"

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoPath = Join-Path $dir "app.ico"
$exe = Join-Path $dir "ClipsCompanion.exe"
$setupExe = Join-Path $dir "Multimonitor-OBS-Clips-Companion-Setup.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw ".NET Framework 4.x C# compiler not found at $csc"
}

# 1. Build standalone tray companion
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/win32icon:$icoPath" "/out:$exe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Management.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Web.Extensions.dll `
    /r:Microsoft.CSharp.dll `
    (Join-Path $dir "SetupWizard.cs") `
    (Join-Path $dir "ClipsBrowser.cs") `
    (Join-Path $dir "ClipsCompanion.cs")

if ($LASTEXITCODE -ne 0) {
    throw "ClipsCompanion compilation failed with exit code $LASTEXITCODE"
}

# 2. Build self-contained per-user Windows installer (embeds ClipsCompanion.exe + app.ico)
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/win32icon:$icoPath" "/out:$setupExe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:Microsoft.CSharp.dll `
    "/resource:$exe,ClipsCompanion.exe" `
    "/resource:$icoPath,app.ico" `
    (Join-Path $dir "Installer.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Installer compilation failed with exit code $LASTEXITCODE"
}

Write-Output "Built: $exe ($((Get-Item $exe).Length) bytes)"
Write-Output "Built: $setupExe ($((Get-Item $setupExe).Length) bytes)"
