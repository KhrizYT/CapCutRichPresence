$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$Script = Join-Path $Root "installer\CapCutRichPresence.iss"

$Candidates = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

if (-not $Candidates) {
    throw "ISCC.exe was not found. Install Inno Setup, then run this script again."
}

& $Candidates $Script
if ($LASTEXITCODE -ne 0) {
    throw "Installer compilation failed."
}
