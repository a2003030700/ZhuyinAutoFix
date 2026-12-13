$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework csc.exe at $csc"
}

$outExe = Join-Path $dir "ZhuyinAutoFix.exe"
$resGz = Join-Path $dir "zhuyin_dict.tsv.gz"
$iconPath = Join-Path $dir "app_icon.ico"

if (-not (Test-Path $resGz)) {
    throw "Missing $resGz. Run build_dict.py first."
}

$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$cscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/utf8output",
    "/out:$outExe",
    "/resource:$resGz,zhuyin_dict.tsv.gz",
    "/reference:System.dll",
    "/reference:System.Core.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Web.Extensions.dll",
    "/reference:$(Join-Path $wpfDir 'UIAutomationClient.dll')",
    "/reference:$(Join-Path $wpfDir 'UIAutomationTypes.dll')"
)
if (Test-Path $iconPath) {
    $cscArgs += "/win32icon:$iconPath"
}
$cscArgs += @(
    (Join-Path $dir "Program.cs"),
    (Join-Path $dir "ZhuyinEngine.cs"),
    (Join-Path $dir "Win32Ime.cs"),
    (Join-Path $dir "KeyboardHook.cs"),
    (Join-Path $dir "AutoUpdater.cs"),
    (Join-Path $dir "MainForm.cs")
)

& $csc @cscArgs

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item $outExe
Write-Host "Built successfully: $($fi.FullName) ($([math]::Round($fi.Length/1KB, 1)) KB)"
