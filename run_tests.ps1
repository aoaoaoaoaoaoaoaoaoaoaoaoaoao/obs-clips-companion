$ErrorActionPreference = "Stop"

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$testExe = Join-Path $dir "Tests.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

& $csc /nologo /target:exe /optimize+ /codepage:65001 "/out:$testExe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Management.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Web.Extensions.dll `
    /r:Microsoft.CSharp.dll `
    (Join-Path $dir "AppLog.cs") `
    (Join-Path $dir "Models.cs") `
    (Join-Path $dir "HardwareDetector.cs") `
    (Join-Path $dir "ObsConfigWriter.cs") `
    (Join-Path $dir "ClipLayoutStore.cs") `
    (Join-Path $dir "Tests.cs")

if ($LASTEXITCODE -ne 0) {
    throw "Test compilation failed with exit code $LASTEXITCODE"
}

try {
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed with exit code $LASTEXITCODE"
    }
}
finally {
    if (Test-Path $testExe) { Remove-Item $testExe -Force }
}
