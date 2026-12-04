# Builds the self-contained release .exe into artifacts\.
# Usage: .\build-release.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\TopZ_AutoClicker\TopZ_AutoClicker.csproj'

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'No <Version> found in the project file.' }

$publishDir = Join-Path $root 'artifacts\publish'
$artifacts = Join-Path $root 'artifacts'
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

dotnet publish $project -c Release -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $artifacts "TopZ_AutoClicker-v$version-win-x64.exe"
Copy-Item (Join-Path $publishDir 'TopZ_AutoClicker.exe') $exe -Force

$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
"$hash  $(Split-Path $exe -Leaf)" | Set-Content -Encoding ascii "$exe.sha256"

$sizeMb = [Math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Built $exe ($sizeMb MB)"
Write-Host "SHA-256 $hash"
