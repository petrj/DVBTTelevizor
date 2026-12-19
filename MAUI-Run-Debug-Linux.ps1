<#
.SYNOPSIS
    Starts the specified Android emulator (if not already running), builds the MAUI app in Debug mode, and launches it on the emulator.

.EXAMPLE
    ./MAUI-Run-Debug-Linux.ps1

.EXAMPLE
    ./MAUI-Run-Debug-Linux.ps1 -AvdName Android_Emulator_34 -NoRestore
#>
param(
    [string]$AvdName = "Pixel_33",
    [string]$AndroidSdkDirectory = "",
    [string]$JavaSdkDirectory = "",
    [string]$Configuration = "Debug",
    [string]$Framework = "net10.0-android",
    [string]$ProjectPath = "DVBTTelevizor.MAUI/DVBTTelevizor.MAUI.csproj",
    [int]$BootTimeoutSeconds = 180,
    [switch]$NoRestore,
    [switch]$Headless
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Set-Location $PSScriptRoot

function Resolve-AndroidSdkDirectory {
    param([string]$Requested)

    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        $candidates += $Requested
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ANDROID_SDK_ROOT)) {
        $candidates += $env:ANDROID_SDK_ROOT
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ANDROID_HOME)) {
        $candidates += $env:ANDROID_HOME
    }
    $candidates += (Join-Path $HOME "Android/Sdk")

    foreach ($candidate in $candidates) {
        if ((Test-Path -LiteralPath (Join-Path $candidate "platform-tools/adb") -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $candidate "emulator/emulator") -PathType Leaf)) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    throw "Could not find a valid Android SDK directory containing platform-tools/adb and emulator/emulator. Tried: $($candidates -join ', ')"
}

function Resolve-JavaSdkDirectory {
    param([string]$Requested)

    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        $candidates += $Requested
    }
    if (-not [string]::IsNullOrWhiteSpace($env:JAVA_HOME)) {
        $candidates += $env:JAVA_HOME
    }
    $candidates += "/usr/lib/jvm/java-17-openjdk-amd64"

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath (Join-Path $candidate "bin/java") -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    throw "Could not find a valid Java SDK directory containing bin/java. Tried: $($candidates -join ', ')"
}

function Get-RunningEmulatorForAvd {
    param(
        [string]$AdbExe,
        [string]$TargetAvd
    )

    $lines = & $AdbExe devices 2>$null
    if ($LASTEXITCODE -ne 0) {
        return $null
    }

    foreach ($line in $lines) {
        if ($line -match '^(emulator-\d+)\s+device$') {
            $serial = $Matches[1]
            $nameOutput = & $AdbExe -s $serial emu avd name 2>$null
            if ($LASTEXITCODE -eq 0 -and $null -ne $nameOutput) {
                $firstLine = ($nameOutput | Select-Object -First 1)
                if ($null -ne $firstLine -and $firstLine.Trim() -eq $TargetAvd) {
                    return $serial
                }
            }
        }
    }

    return $null
}

function Wait-ForEmulatorBoot {
    param(
        [string]$AdbExe,
        [string]$TargetAvd,
        [int]$TimeoutSeconds
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $serial = $null

    while ((Get-Date) -lt $deadline) {
        if ($null -eq $serial) {
            $serial = Get-RunningEmulatorForAvd -AdbExe $AdbExe -TargetAvd $TargetAvd
            if ($null -ne $serial) {
                Write-Host "Detected emulator '$TargetAvd' as $serial. Waiting for Android boot completion..." -ForegroundColor Cyan
            }
        }

        if ($null -ne $serial) {
            $bootCompleted = (& $AdbExe -s $serial shell getprop sys.boot_completed 2>$null | Out-String).Trim()
            $bootAnim = (& $AdbExe -s $serial shell getprop init.svc.bootanim 2>$null | Out-String).Trim()
            if ($bootCompleted -eq "1" -and ($bootAnim -eq "stopped" -or [string]::IsNullOrEmpty($bootAnim))) {
                Write-Host "Emulator '$TargetAvd' ($serial) is booted and ready." -ForegroundColor Green
                return $serial
            }
        }

        Start-Sleep -Seconds 2
    }

    throw "Timed out after $TimeoutSeconds seconds waiting for emulator '$TargetAvd' to boot."
}

$AndroidSdkDirectory = Resolve-AndroidSdkDirectory -Requested $AndroidSdkDirectory
$JavaSdkDirectory = Resolve-JavaSdkDirectory -Requested $JavaSdkDirectory

$adbExe = Join-Path $AndroidSdkDirectory "platform-tools/adb"
$emulatorExe = Join-Path $AndroidSdkDirectory "emulator/emulator"
$fullProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path

$env:ANDROID_HOME = $AndroidSdkDirectory
$env:ANDROID_SDK_ROOT = $AndroidSdkDirectory
$env:JAVA_HOME = $JavaSdkDirectory
$env:PATH = "$(Join-Path $JavaSdkDirectory 'bin'):$(Join-Path $AndroidSdkDirectory 'platform-tools'):$env:PATH"

Write-Host "Android SDK: $AndroidSdkDirectory" -ForegroundColor DarkGray
Write-Host "Java SDK:    $JavaSdkDirectory" -ForegroundColor DarkGray
Write-Host "Project:     $fullProjectPath" -ForegroundColor DarkGray

& $adbExe start-server | Out-Null

$deviceSerial = Get-RunningEmulatorForAvd -AdbExe $adbExe -TargetAvd $AvdName

if ($null -eq $deviceSerial) {
    $availableAvds = & $emulatorExe -list-avds 2>$null | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim() }
    if ($availableAvds -notcontains $AvdName) {
        throw "AVD '$AvdName' not found. Available AVDs: $($availableAvds -join ', ')"
    }

    $emulatorArgs = @("-avd", $AvdName)
    if ($Headless) {
        $emulatorArgs += @("-no-window", "-no-audio", "-no-boot-anim")
    }

    $safeAvdName = $AvdName -replace '[^a-zA-Z0-9._-]', '_'
    $logOut = "/tmp/maui-emulator-$safeAvdName.out.log"
    $logErr = "/tmp/maui-emulator-$safeAvdName.err.log"

    Write-Host "Emulator '$AvdName' is not running. Starting it (logs: $logOut, $logErr)..." -ForegroundColor Yellow
    Start-Process -FilePath $emulatorExe -ArgumentList $emulatorArgs -RedirectStandardOutput $logOut -RedirectStandardError $logErr | Out-Null

    $deviceSerial = Wait-ForEmulatorBoot -AdbExe $adbExe -TargetAvd $AvdName -TimeoutSeconds $BootTimeoutSeconds
}
else {
    Write-Host "Emulator '$AvdName' is already running as $deviceSerial." -ForegroundColor Green
    $deviceSerial = Wait-ForEmulatorBoot -AdbExe $adbExe -TargetAvd $AvdName -TimeoutSeconds $BootTimeoutSeconds
}

$dotnetArgs = @(
    "build",
    $fullProjectPath,
    "-t:Run",
    "-f", $Framework,
    "-c", $Configuration,
    "-p:AndroidSdkDirectory=$AndroidSdkDirectory",
    "-p:JavaSdkDirectory=$JavaSdkDirectory",
    "-p:AdbTarget=-s $deviceSerial"
)

if ($NoRestore) {
    $dotnetArgs += "--no-restore"
}

Write-Host "Building and launching $Configuration ($Framework) on $deviceSerial..." -ForegroundColor Cyan
Write-Host "dotnet $($dotnetArgs -join ' ')" -ForegroundColor DarkGray

& dotnet @dotnetArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build -t:Run failed with exit code $LASTEXITCODE"
}

Write-Host "App launched on '$AvdName' ($deviceSerial)." -ForegroundColor Green
