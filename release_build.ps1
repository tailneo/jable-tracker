param(
    [string]$AndroidToolsRoot = $(if ($env:ANDROID_TOOLS_DIR) { $env:ANDROID_TOOLS_DIR } else { Join-Path (Split-Path $PSScriptRoot -Parent) "android-tools" }),
    [switch]$Online
)

$ErrorActionPreference = "Stop"
$projDir = $PSScriptRoot

if (Test-Path (Join-Path $AndroidToolsRoot "jdk17")) {
    $env:JAVA_HOME = Join-Path $AndroidToolsRoot "jdk17"
    $env:ANDROID_HOME = Join-Path $AndroidToolsRoot "sdk"
    $env:ANDROID_SDK_ROOT = $env:ANDROID_HOME
    $env:ANDROID_USER_HOME = Join-Path $AndroidToolsRoot "android-home"
    $env:GRADLE_USER_HOME = Join-Path $AndroidToolsRoot "gradle-cache"
    $env:PATH = "$env:JAVA_HOME\bin;$env:PATH"
    $gradleExe = Join-Path $AndroidToolsRoot "gradle\bin\gradle.bat"
    $apksigner = Join-Path $env:ANDROID_HOME "build-tools\34.0.0\apksigner.bat"
} else {
    $gradleExe = "gradle"
    $apksigner = "apksigner"
}

$gradleText = Get-Content (Join-Path $projDir "app\build.gradle") -Raw
$verName = "1.0.0"
if ($gradleText -match 'defaultVersionName\s*=\s*"([^"]+)"') { $verName = $matches[1] }
elseif ($gradleText -match 'versionName\s+"([^"]+)"') { $verName = $matches[1] }

$argsList = @("assembleRelease", "--no-daemon")
if (-not $Online) { $argsList += "--offline" }

Write-Host "=== Building Release APK v$verName ===" -ForegroundColor Cyan
Push-Location $projDir
try {
    & $gradleExe @argsList
    if ($LASTEXITCODE -ne 0) { throw "Gradle build failed (exit $LASTEXITCODE)" }
} finally {
    Pop-Location
}

$apkSrc = Join-Path $projDir "app\build\outputs\apk\release\app-release.apk"
if (-not (Test-Path $apkSrc)) { throw "Release APK not found at $apkSrc" }

$distDir = Join-Path $projDir "dist"
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
$outApk = Join-Path $distDir "JableTop20新片助手-v$verName.apk"
Copy-Item $apkSrc $outApk -Force
Copy-Item $apkSrc (Join-Path $projDir "JableTop20新片助手.apk") -Force

$parentTracker = Join-Path (Split-Path $projDir -Parent) "jable-tracker"
if (Test-Path $parentTracker) {
    Copy-Item $apkSrc (Join-Path $parentTracker "JableTop20新片助手.apk") -Force
}

if (Test-Path $apksigner) {
    Write-Host "`n=== Verifying APK Signature ===" -ForegroundColor Cyan
    & $apksigner verify --print-certs $outApk
    if ($LASTEXITCODE -ne 0) { throw "APK signature verification failed!" }
}

Write-Host "`n=== Release APK Ready ===" -ForegroundColor Green
Get-Item $outApk | Select-Object FullName, Length, LastWriteTime
Write-Host "Next: Upload this APK to GitHub Releases with tag v$verName" -ForegroundColor Yellow
