param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Notes = "",
    [string]$Repo = "a2003030700/ZhuyinAutoFix"
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$verClean = $Version.TrimStart("v", "V")
$tag = "v$verClean"

# 1. Update CurrentVersion in AutoUpdater.cs
$updaterFile = Join-Path $dir "AutoUpdater.cs"
$content = Get-Content -LiteralPath $updaterFile -Raw -Encoding UTF8
$updated = [regex]::Replace($content, 'public const string CurrentVersion = "[^"]+";', "public const string CurrentVersion = `"$verClean`";")
[System.IO.File]::WriteAllText($updaterFile, $updated, (New-Object System.Text.UTF8Encoding($false)))

# 2. Build & run self-test
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $dir "build.ps1")
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

$exePath = Join-Path $dir "ZhuyinAutoFix.exe"
$repPath = Join-Path $dir "selftest_release.txt"
$p = Start-Process -FilePath $exePath -ArgumentList "--self-test=$repPath" -Wait -PassThru
if ($p.ExitCode -ne 0) {
    Get-Content $repPath -Encoding UTF8
    Remove-Item $repPath -Force -ErrorAction SilentlyContinue
    throw "Self-test failed with exit code $($p.ExitCode)."
}
Remove-Item $repPath -Force -ErrorAction SilentlyContinue
Write-Host "Self-test passed!"

# 3. Package portable zip
$zipName = "ZhuyinAutoFix-$tag-win.zip"
$zipPath = Join-Path $dir $zipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path $exePath, (Join-Path $dir "README.md") -DestinationPath $zipPath -Force

# 4. Read GitHub token from git credential manager (UTF-8 without BOM + LF)
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = "git"
$psi.Arguments = "credential-manager get"
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$credProc = [System.Diagnostics.Process]::Start($psi)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$sw = New-Object System.IO.StreamWriter($credProc.StandardInput.BaseStream, $utf8NoBom)
$sw.Write("protocol=https`nhost=github.com`n`n")
$sw.Flush()
$sw.Close()
$credOut = $credProc.StandardOutput.ReadToEnd()
$credErr = $credProc.StandardError.ReadToEnd()
$credProc.WaitForExit()
if ($credProc.ExitCode -ne 0) { throw "git credential-manager get failed: $credErr" }
$credLines = $credOut -split "`r?`n"
$token = ($credLines | Where-Object { $_ -match '^password=(.+)$' } | ForEach-Object { $Matches[1] }) | Select-Object -First 1
if (-not $token) { throw "No GitHub credential found in Windows Credential Manager." }

$headers = @{
    Authorization = "Bearer $token"
    Accept        = "application/vnd.github+json"
    "User-Agent"  = "ZhuyinAutoFix-ReleaseScript/1.0"
}

# 5. Create GitHub Release
if ([string]::IsNullOrWhiteSpace($Notes)) {
    $Notes = "ZhuyinAutoFix $tag 正式發布。"
}
$bodyObj = @{
    tag_name   = $tag
    name       = $tag
    body       = $Notes
    draft      = $false
    prerelease = $false
} | ConvertTo-Json -Depth 5

$rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases" -Method Post -Headers $headers -Body ([System.Text.Encoding]::UTF8.GetBytes($bodyObj)) -ContentType "application/json; charset=utf-8"
$uploadBase = ($rel.upload_url -replace '\{\?.*\}$', '')

# 6. Upload exe & zip assets
foreach ($assetPath in @($exePath, $zipPath)) {
    $name = [System.IO.Path]::GetFileName($assetPath)
    $ct = if ($name.EndsWith(".zip")) { "application/zip" } else { "application/octet-stream" }
    $uploadUrl = "${uploadBase}?name=$([Uri]::EscapeDataString($name))"
    Write-Host "Uploading $name ..."
    $bytes = [System.IO.File]::ReadAllBytes($assetPath)
    $null = Invoke-RestMethod -Uri $uploadUrl -Method Post -Headers $headers -Body $bytes -ContentType $ct
}

Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
Write-Host "Published release $tag => $($rel.html_url)"
