# Zips publish\ into installer\Output\TSDispatch-portable-<version>.zip (unpack anywhere and run TSDispatch.exe). Run build.ps1 first.
# Uses System.IO.Compression directly: Compress-Archive can hang for minutes when an antivirus scans every file.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$ver = ([xml](Get-Content "$PSScriptRoot\src\Dispatch\Dispatch.csproj")).Project.PropertyGroup.Version | Select-Object -First 1
$out = Join-Path $PSScriptRoot "installer\Output"; New-Item -ItemType Directory -Force $out | Out-Null
$zip = Join-Path $out "TSDispatch-portable-$ver.zip"; Remove-Item $zip -ErrorAction SilentlyContinue
[System.IO.Compression.ZipFile]::CreateFromDirectory("$PSScriptRoot\publish", $zip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Get-Item $zip | Select-Object Name, @{n="MB";e={[math]::Round($_.Length/1MB,1)}}
