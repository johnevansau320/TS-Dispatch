# Builds the Android tablet app: runs the unit tests and assembles the debug APK, then copies it to installer\Output\TSDispatch-<version>.apk
# Needs Gradle on PATH (8.x), a JDK and the Android SDK (ANDROID_HOME). Does not touch adb or any device.
$ErrorActionPreference = "Stop"
$gradle = Get-Command gradle -ErrorAction SilentlyContinue
if (-not $gradle) { throw "gradle was not found on PATH (Gradle 8.x is needed)" }
$android = Join-Path $PSScriptRoot "android"
$gradleFile = Get-Content (Join-Path $android "app\build.gradle.kts") -Raw
if ($gradleFile -notmatch 'versionName\s*=\s*"([^"]+)"') { throw "versionName not found in android\app\build.gradle.kts" }
$ver = $Matches[1]
Push-Location $android
try {
    & $gradle.Source testDebugUnitTest assembleDebug
    if ($LASTEXITCODE -ne 0) { throw "gradle build failed" }
} finally { Pop-Location }
$apk = Join-Path $android "app\build\outputs\apk\debug\app-debug.apk"
if (-not (Test-Path $apk)) { throw "APK not found: $apk" }
$out = Join-Path $PSScriptRoot "installer\Output"; New-Item -ItemType Directory -Force $out | Out-Null
$dest = Join-Path $out "TSDispatch-$ver.apk"
Copy-Item $apk $dest -Force
Get-Item $dest | Select-Object Name, @{n="MB";e={[math]::Round($_.Length/1MB,1)}}, LastWriteTime
