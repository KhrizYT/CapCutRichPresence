$ErrorActionPreference = "Stop"

$Project = Join-Path $PSScriptRoot "src\CapCutRichPresence\CapCutRichPresence.csproj"
dotnet run --project $Project
