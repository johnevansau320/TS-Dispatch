# Builds the self-contained app into publish\ (TSDispatch.exe and the .NET runtime files beside it: no .NET install needed on the target PC).
# Plain files, not a single self-extracting exe, which security programs trust more. Needs the .NET 8 SDK.
$ErrorActionPreference = "Stop"
Remove-Item "$PSScriptRoot\publish" -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish "$PSScriptRoot\src\Dispatch" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o "$PSScriptRoot\publish"
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
# Whisper.net.Runtime carries natives for several platforms; only win-x64 is needed here.
Get-ChildItem "$PSScriptRoot\publish\runtimes" -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne "win-x64" } | Remove-Item -Recurse -Force
Write-Host "Built: $PSScriptRoot\publish\TSDispatch.exe"
