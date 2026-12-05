param(
    [string]$RepoName = "nmdraw",
    [ValidateSet("private", "public")]
    [string]$Visibility = "private",
    [string]$CommitMessage = "Update NMDRAW"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$gitExe = if (Get-Command git -ErrorAction SilentlyContinue) { (Get-Command git).Source } else { "$env:LOCALAPPDATA\Programs\MinGit\cmd\git.exe" }
$ghExe  = if (Get-Command gh  -ErrorAction SilentlyContinue) { (Get-Command gh).Source  } else { "$env:LOCALAPPDATA\Programs\gh\bin\gh.exe" }

# 1. GitHub oturumu acik degilse tarayicidan giris baslat
& $ghExe auth status 2>$null
if ($LASTEXITCODE -ne 0) {
    Write-Host "[NMDRAW] GitHub hesabiniza giris yapiliyor (tarayicida acilan kodu onaylayin)..." -ForegroundColor Cyan
    & $ghExe auth login --hostname github.com --git-protocol https --web
}

# 2. Yeni degisiklik varsa commit et
$changes = & $gitExe status --porcelain
if ($changes) {
    & $gitExe add .
    & $gitExe commit -m $CommitMessage
}

# 3. Remote origin yoksa GitHub uzerinde repo olustur ve gonder; varsa dogrudan push et
$remotes = & $gitExe remote
if ($remotes -notcontains "origin") {
    $visFlag = if ($Visibility -eq "public") { "--public" } else { "--private" }
    Write-Host "[NMDRAW] GitHub uzerinde '$RepoName' ($Visibility) deposu olusturulup yukleniyor..." -ForegroundColor Cyan
    & $ghExe repo create $RepoName $visFlag --source=. --remote=origin --push
} else {
    Write-Host "[NMDRAW] Degisiklikler GitHub'a gonderiliyor..." -ForegroundColor Cyan
    & $gitExe push -u origin main
}
