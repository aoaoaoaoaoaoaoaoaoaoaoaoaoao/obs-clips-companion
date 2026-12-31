$ErrorActionPreference = "Stop"

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoPath = Join-Path $dir "app.ico"
$exe = Join-Path $dir "ClipsCompanion.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw ".NET Framework 4.x C# compiler not found at $csc"
}

& $csc /nologo /target:winexe /optimize+ "/win32icon:$icoPath" "/out:$exe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Management.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Web.Extensions.dll `
    (Join-Path $dir "SetupWizard.cs") `
    (Join-Path $dir "ClipsCompanion.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Output "Built: $exe ($((Get-Item $exe).Length) bytes)"
