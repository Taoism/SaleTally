# Builds the installer and the zip in release\ (self-contained: the other computer needs no .NET)
param([string]$Iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$out = Join-Path $PSScriptRoot 'publish\win-x64'
$release = Join-Path $PSScriptRoot 'release'
foreach ($folder in $out, $release) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}
dotnet publish src/SaleTally/SaleTally.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
Get-ChildItem $out -Filter *.pdb | Remove-Item
Copy-Item LICENSE, THIRD-PARTY-NOTICES.txt $out

& $Iscc /Q "/DAppVersion=$version" "/O$release" installer\saletally-setup.iss
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath (Join-Path $release "SaleTally-$version-win-x64.zip")

Get-ChildItem $release -File | Sort-Object Name | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
} | Set-Content (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii
Get-ChildItem $release | Format-Table Name, Length
