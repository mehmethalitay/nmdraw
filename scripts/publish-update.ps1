param(
    [string]$Version = "",
    [string]$Notes = "NMDRAW otomatik guncelleme paketi",
    [switch]$BumpPatch
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

# Taşınabilir MinGit ve GitHub CLI yollarını otomatik PATH'e ekle (gh içinde git çağrısı için zorunlu)
foreach ($extraDir in @("$env:LOCALAPPDATA\Programs\MinGit\cmd", "$env:LOCALAPPDATA\Programs\gh\bin")) {
    if ((Test-Path $extraDir) -and ($env:PATH -notlike "*$extraDir*")) {
        $env:PATH = "$extraDir;$env:PATH"
    }
}

$csprojPath = Join-Path $repoRoot "src\NMDRAW\NMDRAW.csproj"
$csprojXml  = [System.IO.File]::ReadAllText($csprojPath, [System.Text.Encoding]::UTF8)

if ($csprojXml -notmatch "<Version>(\d+\.\d+\.\d+)</Version>") {
    throw "NMDRAW.csproj icinde <Version>X.Y.Z</Version> bulunamadi."
}
$currentVerStr = $Matches[1]
$parts = $currentVerStr.Split('.') | ForEach-Object { [int]$_ }

if ([string]::IsNullOrWhiteSpace($Version)) {
    if ($BumpPatch) {
        $parts[2] = $parts[2] + 1
    }
    $targetVer = "$($parts[0]).$($parts[1]).$($parts[2])"
} else {
    $targetVer = $Version.Trim().TrimStart('v', 'V')
}

if ($targetVer -ne $currentVerStr) {
    Write-Host "[NMDRAW] Surum guncelleniyor: $currentVerStr -> $targetVer" -ForegroundColor Cyan
    $csprojXml = [regex]::Replace($csprojXml, "<Version>[^<]+</Version>", "<Version>$targetVer</Version>")
    $csprojXml = [regex]::Replace($csprojXml, "<AssemblyVersion>[^<]+</AssemblyVersion>", "<AssemblyVersion>$targetVer.0</AssemblyVersion>")
    $csprojXml = [regex]::Replace($csprojXml, "<FileVersion>[^<]+</FileVersion>", "<FileVersion>$targetVer.0</FileVersion>")
    [System.IO.File]::WriteAllText($csprojPath, $csprojXml, (New-Object System.Text.UTF8Encoding($false)))
}

# 1. Debug + Release derle
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "build.ps1")
if ($LASTEXITCODE -ne 0) { throw "Derleme basarisiz oldu." }

# 2. Release klasorunu temiz gecici dizine alip NMDRAW-Release.zip olustur
$releaseBin = Join-Path $repoRoot "src\NMDRAW\bin\Release\net48"
$packTemp   = Join-Path $env:TEMP "NMDRAW_Pack_$targetVer"
$zipOut     = Join-Path $env:TEMP "NMDRAW-Release.zip"

if (Test-Path $packTemp) { Remove-Item $packTemp -Recurse -Force }
if (Test-Path $zipOut)   { Remove-Item $zipOut -Force }
New-Item -ItemType Directory -Path $packTemp | Out-Null

Get-ChildItem -Path $releaseBin -Recurse | ForEach-Object {
    if ($_.Name -like "*.old_bak" -or $_.Extension -eq ".pdb") { return }
    $rel = $_.FullName.Substring($releaseBin.Length).TrimStart('\', '/')
    if ($rel -match "^(osx|arm64)(\\|/|$)") { return }
    $dest = Join-Path $packTemp $rel
    if ($_.PSIsContainer) {
        if (!(Test-Path $dest)) { New-Item -ItemType Directory -Path $dest | Out-Null }
    } else {
        $destDir = Split-Path -Parent $dest
        if (!(Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir | Out-Null }
        Copy-Item $_.FullName $dest -Force
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($packTemp, $zipOut, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item $packTemp -Recurse -Force -ErrorAction SilentlyContinue

$sha256 = (Get-FileHash -Path $zipOut -Algorithm SHA256).Hash.ToLowerInvariant()
$tag    = "v$targetVer"
$dlUrl  = "https://github.com/mehmethalitay/nmdraw/releases/download/$tag/NMDRAW-Release.zip"

# 3. version.json manifestini yaz
$manifestObj = [ordered]@{
    version     = $targetVer
    publishedAt = (Get-Date).ToString("yyyy-MM-ddTHH:mm:ssK")
    downloadUrl = $dlUrl
    sha256      = $sha256
    notes       = $Notes
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
$manifestPath = Join-Path $repoRoot "version.json"
[System.IO.File]::WriteAllText($manifestPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))

# 4. Git commit & push + GitHub Release yayinla
$gitExe = if (Get-Command git -ErrorAction SilentlyContinue) { "git" } else { "$env:LOCALAPPDATA\Programs\MinGit\cmd\git.exe" }
$ghExe  = if (Get-Command gh -ErrorAction SilentlyContinue)  { (Get-Command gh).Source } else { "$env:LOCALAPPDATA\Programs\gh\bin\gh.exe" }

if (!(Test-Path $ghExe)) {
    Write-Host "[NMDRAW] Bu cihazda GitHub CLI (gh) bulunamadi; kullanici dizinine otomatik kuruluyor..." -ForegroundColor Cyan
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $relJson = Invoke-RestMethod -Uri "https://api.github.com/repos/cli/cli/releases/latest" -Headers @{ "User-Agent" = "NMDRAW-Publisher" }
    $asset = $relJson.assets | Where-Object { $_.name -match "windows_amd64\.zip$" } | Select-Object -First 1
    if (-not $asset) { throw "Resmi GitHub CLI Windows x64 paketi bulunamadi." }
    $ghZip = Join-Path $env:TEMP "gh_cli_portable.zip"
    $ghDir = "$env:LOCALAPPDATA\Programs\gh"
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $ghZip -UseBasicParsing
    if (Test-Path $ghDir) { Remove-Item $ghDir -Recurse -Force }
    New-Item -ItemType Directory -Path $ghDir -Force | Out-Null
    Expand-Archive -Path $ghZip -DestinationPath $ghDir -Force
    Remove-Item $ghZip -Force -ErrorAction SilentlyContinue
    # Bazi surumlerde alt klasor icinde cikar, duzlestir
    if (!(Test-Path (Join-Path $ghDir "bin\gh.exe"))) {
        $foundBin = Get-ChildItem -Path $ghDir -Recurse -Filter "gh.exe" | Select-Object -First 1
        if ($foundBin) { $ghExe = $foundBin.FullName }
    } else {
        $ghExe = Join-Path $ghDir "bin\gh.exe"
    }
}

& $ghExe auth status >$null 2>&1
if ($LASTEXITCODE -ne 0) {
    throw "Bu cihazda GitHub oturumu acik degil. Lutfen once bir kez '$ghExe auth login --web -h github.com -p https' ile giris yapin."
}
& $ghExe auth setup-git >$null 2>&1

$ErrorActionPreference = "Continue"
& $gitExe add -A
$status = & $gitExe status --porcelain
if (![string]::IsNullOrWhiteSpace($status)) {
    & $gitExe commit -m "release: v$targetVer - $Notes"
}
& $gitExe push origin main
if ($LASTEXITCODE -ne 0) { throw "Git push basarisiz oldu." }

# Mevcut ayni tag varsa guncelle, yoksa yeni GitHub Release olustur
& $ghExe release view $tag --repo mehmethalitay/nmdraw >$null 2>&1
$releaseExists = ($LASTEXITCODE -eq 0)

if ($releaseExists) {
    & $ghExe release upload $tag $zipOut --repo mehmethalitay/nmdraw --clobber
    if ($LASTEXITCODE -ne 0) { throw "GitHub Release ZIP yukleme basarisiz oldu." }
    & $ghExe release edit $tag --repo mehmethalitay/nmdraw --title "NMDRAW $tag" --notes $Notes
} else {
    & $ghExe release create $tag $zipOut --repo mehmethalitay/nmdraw --title "NMDRAW $tag" --notes $Notes
}
$ghExit = $LASTEXITCODE
$ErrorActionPreference = "Stop"
if ($ghExit -ne 0) { throw "GitHub Release olusturma basarisiz oldu." }

Remove-Item $zipOut -Force -ErrorAction SilentlyContinue
Write-Host "[NMDRAW] CANLI GUNCELLEME YAYINLANDI: $tag (SHA256: $sha256)" -ForegroundColor Green
Write-Host "  Indirme Adresi: $dlUrl" -ForegroundColor Green
