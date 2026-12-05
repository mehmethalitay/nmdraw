param(
    [switch]$AutoInstallSdk = $true
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$slnPath  = Join-Path $repoRoot "NMDRAW.sln"

function Resolve-DotnetSdk {
    $candidates = @(
        "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe",
        "C:\Program Files\dotnet\dotnet.exe"
    )
    foreach ($cmd in $candidates) {
        if (Test-Path $cmd) {
            $sdks = & $cmd --list-sdks 2>$null
            if ($sdks) { return $cmd }
        }
    }

    $inPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($inPath) {
        $sdks = & $inPath.Source --list-sdks 2>$null
        if ($sdks) { return $inPath.Source }
    }

    if (-not $AutoInstallSdk) {
        throw ".NET SDK bulunamadi. Lutfen .NET 8 SDK kurun veya -AutoInstallSdk ile calistirin."
    }

    Write-Host "[NMDRAW] Bu cihazda .NET SDK bulunamadi; kullanici dizinine otomatik kuruluyor..." -ForegroundColor Cyan
    $installDir = "$env:LOCALAPPDATA\Microsoft\dotnet"
    New-Item -ItemType Directory -Force -Path $installDir | Out-Null
    $installScript = Join-Path $env:TEMP "dotnet-install.ps1"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri "https://dot.net/v1/dotnet-install.ps1" -OutFile $installScript -UseBasicParsing
    & powershell -NoProfile -ExecutionPolicy Bypass -File $installScript -Channel 8.0 -InstallDir $installDir | Out-Host
    return (Join-Path $installDir "dotnet.exe")
}

$dotnet = Resolve-DotnetSdk
Write-Host "[NMDRAW] Derleyici: $dotnet" -ForegroundColor Green

# Eski yedek dosyalari temizle ve acik NMDRAW.exe varsa gecici olarak kenara al
Get-ChildItem (Join-Path $repoRoot "src\NMDRAW\bin") -Recurse -Filter "*.old_bak" -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue

$procs = @(Get-Process -Name "NMDRAW*" -ErrorAction SilentlyContinue)
foreach ($p in $procs) {
    if ($p.Path -and (Test-Path $p.Path)) {
        $bak = "$($p.Path).$($p.Id).old_bak"
        Move-Item -Path $p.Path -Destination $bak -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "[NMDRAW] Debug derleniyor..." -ForegroundColor Cyan
& $dotnet build $slnPath -c Debug --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[NMDRAW] Release derleniyor..." -ForegroundColor Cyan
& $dotnet build $slnPath -c Release --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[NMDRAW] Derleme basarili!" -ForegroundColor Green
Write-Host "  Debug  : $repoRoot\src\NMDRAW\bin\Debug\net48\NMDRAW.exe"
Write-Host "  Release: $repoRoot\src\NMDRAW\bin\Release\net48\NMDRAW.exe"
