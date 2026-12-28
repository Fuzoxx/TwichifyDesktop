# Publie l'application puis construit dist\TwichifyDesktop-Setup-4.0.0.exe
# Prérequis : SDK .NET 8 et Inno Setup 6 (https://jrsoftware.org/isdl.php)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (Test-Path publish) { Remove-Item publish -Recurse -Force }

dotnet publish TwichifyDesktop.csproj -c Release -r win-x64 --self-contained true -o publish
if ($LASTEXITCODE -ne 0) { throw 'La publication a échoué.' }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 est introuvable.' }

& $iscc installer.iss
if ($LASTEXITCODE -ne 0) { throw "La création de l'installateur a échoué." }
