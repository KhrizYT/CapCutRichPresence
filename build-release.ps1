param(
    [string]$DiscordApplicationId = ""
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$Project = Join-Path $Root "src\CapCutRichPresence\CapCutRichPresence.csproj"
$Dist = Join-Path $Root "dist"
$AppOutput = Join-Path $Dist "app"
$PortableStage = Join-Path $Dist "portable"
$PortableZip = Join-Path $Dist "CapCutRichPresence-v1.0.2-win-x64-portable.zip"
$InstallerScript = Join-Path $Root "installer\CapCutRichPresence.iss"

if (Test-Path $Dist) {
    Remove-Item $Dist -Recurse -Force
}

New-Item $AppOutput -ItemType Directory -Force | Out-Null
New-Item (Join-Path $Dist "installer") -ItemType Directory -Force | Out-Null

Write-Host "Building CapCut Rich Presence v1.0.2..." -ForegroundColor Cyan

dotnet publish $Project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $AppOutput `
    /p:PublishSingleFile=true `
    /p:IncludeNativeLibrariesForSelfExtract=true `
    /p:DebugType=None `
    /p:DebugSymbols=false

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed."
}

# Optional public/shared Discord Application ID.
if (-not [string]::IsNullOrWhiteSpace($DiscordApplicationId)) {
    if ($DiscordApplicationId -notmatch '^\d{15,25}$') {
        throw "DiscordApplicationId must be numeric."
    }

    $ConfigPath = Join-Path $AppOutput "config.json"
    $Config = Get-Content $ConfigPath -Raw | ConvertFrom-Json
    $Config.discordApplicationId = $DiscordApplicationId
    $Config | ConvertTo-Json -Depth 10 | Set-Content $ConfigPath -Encoding UTF8

    Write-Host "Bundled shared Discord Application ID." -ForegroundColor Green
} else {
    Write-Host "No shared Discord Application ID supplied; first launch will ask for one." -ForegroundColor Yellow
}

Copy-Item (Join-Path $Root "LICENSE") $AppOutput -Force
Copy-Item (Join-Path $Root "PRIVACY.md") $AppOutput -Force

# Portable ZIP
New-Item $PortableStage -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $AppOutput "*") $PortableStage -Recurse -Force
Compress-Archive -Path (Join-Path $PortableStage "*") -DestinationPath $PortableZip -Force

Write-Host "Portable release: $PortableZip" -ForegroundColor Green

# Installer is optional locally. If Inno Setup's compiler is installed, build it.
$IsccCandidates = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if ($IsccCandidates) {
    Write-Host "Building installer with Inno Setup..." -ForegroundColor Cyan
    & $IsccCandidates $InstallerScript
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup build failed."
    }

    Write-Host "Installer created in dist\\installer." -ForegroundColor Green
} else {
    Write-Host "Inno Setup compiler not found. Portable release is ready; install Inno Setup to build Setup.exe." -ForegroundColor Yellow
}

Write-Host "Done." -ForegroundColor Green
