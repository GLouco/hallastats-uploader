# Builds the tray app (needs the .NET 10 SDK: https://dotnet.microsoft.com/download).
#   .\build.ps1              -> dist\HallaStats-Uploader.exe  (one self-contained exe, runs on any Windows 10/11 x64 PC;
#                               this is what the GitHub release ships)
#   .\build.ps1 -Small       -> dist-small\HallaStats-Uploader.exe (~300 KB, needs the .NET 10 Desktop Runtime installed)
param([switch]$Small)
$ErrorActionPreference = "Stop"
$src = Join-Path $PSScriptRoot "src"
if ($Small) {
  $out = Join-Path $PSScriptRoot "dist-small"
  dotnet publish $src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $out
} else {
  $out = Join-Path $PSScriptRoot "dist"
  dotnet publish $src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $out
}
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Move-Item -Force (Join-Path $out "HallaStatsUploader.exe") (Join-Path $out "HallaStats-Uploader.exe")
Get-ChildItem $out -Filter *.pdb | Remove-Item -Force
$exe = Join-Path $out "HallaStats-Uploader.exe"
"{0}  {1}" -f (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower(), "HallaStats-Uploader.exe" | Set-Content -Encoding ascii (Join-Path $out "SHA256SUMS.txt")
Write-Host "Built $exe"
