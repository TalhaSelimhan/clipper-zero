<#
.SYNOPSIS
Installs the app, updates it to a second version and uninstalls it, for real. Meant for a CI machine.
.PARAMETER Setup
The installer of the first version.
.PARAMETER Feed
A folder with the packages of the second version.
#>
param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $Feed,
    [Parameter(Mandatory)] [string] $FirstVersion,
    [Parameter(Mandatory)] [string] $SecondVersion
)
$ErrorActionPreference = 'Stop'

$installed = "$env:LOCALAPPDATA\TSelim.ClipperZero"
$exe = "$installed\current\ClipperZero.exe"
$data = "$env:LOCALAPPDATA\Clipper Zero"
$shortcut = "$([Environment]::GetFolderPath('Programs'))\Clipper Zero.lnk"
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\TSelim.ClipperZero'
if (-not $env:CI) { throw 'This replaces the installed app and its data. Run it on a CI machine.' }

function Wait-For([string] $what, [scriptblock] $condition, [int] $seconds = 60) {
    $end = (Get-Date).AddSeconds($seconds)
    while (-not (& $condition)) {
        if ((Get-Date) -gt $end) { throw "Did not happen in $seconds seconds: $what" }
        Start-Sleep -Milliseconds 250
    }
    "OK  $what"
}

function Invoke-Program([string] $path, [string[]] $arguments) {
    $process = Start-Process $path -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit(120000)) { throw "$path is still running after two minutes." }
    if ($process.ExitCode -ne 0) { throw "$path stopped with code $($process.ExitCode)." }
}

function Get-Running { Get-Process ClipperZero -ErrorAction Ignore | Where-Object Path -eq $exe }
function Get-Log { (Get-Content "$data\log.txt" -Raw -ErrorAction Ignore) ?? '' }
function Get-FileVersion { if (Test-Path $exe) { (Get-Item $exe).VersionInfo.FileVersion } }

try {
    Invoke-Program $Setup '--silent'
    Wait-For "version $FirstVersion is installed" { (Get-FileVersion) -eq "$FirstVersion.0" }
    Wait-For 'it is in the Start menu' { Test-Path $shortcut }

    New-Item -ItemType Directory $data -Force | Out-Null
    '{ "HasCompletedOnboarding": true, "HistoryLimit": 321 }' | Set-Content "$data\settings.json"
    $env:CLIPPERZERO_UPDATE_FEED = $Feed
    Start-Process $exe
    Wait-For 'the app found and downloaded the update by itself' { (Get-Log) -match "Version $([regex]::Escape($SecondVersion)) is ready to install" }
    Start-Sleep 2
    if ((Get-Log) -match 'did not work') { throw 'The app reported an update error.' }

    $first = Get-Running
    Start-Process $exe
    Start-Sleep 5
    if ($first.HasExited -or (Get-FileVersion) -ne "$FirstVersion.0") { throw 'A second start installed the update under the running app.' }
    'OK  a second start leaves the running app alone'

    Stop-Process $first
    Wait-For 'the app stopped' { -not (Get-Running) }
    Start-Process $exe
    Wait-For "the next start installed version $SecondVersion" { (Get-FileVersion) -eq "$SecondVersion.0" }
    Wait-For 'the new version is running' { Get-Running }
    Start-Sleep 5
    if (-not (Get-Running)) { throw 'The new version did not keep running.' }

    if (-not (Test-Path $runKey)) { New-Item $runKey | Out-Null }
    Set-ItemProperty $runKey 'Clipper Zero' "`"$exe`""
    $uninstall = (Get-ItemProperty $uninstallKey).QuietUninstallString
    if ($uninstall -notmatch '^"([^"]+)"\s*(.*)$') { throw "Unexpected uninstall command: $uninstall" }
    Invoke-Program $Matches[1] $Matches[2]
    Wait-For 'the app is gone' { -not (Test-Path $exe) -and -not (Get-Running) }
    Wait-For 'it is no longer in the Start menu' { -not (Test-Path $shortcut) }
    if ((Get-ItemProperty $runKey).'Clipper Zero') { throw 'The app would still start at sign-in.' }
    'OK  it does not start at sign-in any more'
    if ((Get-Content "$data\settings.json" -Raw) -notmatch '321' -or -not (Test-Path "$data\clips.db")) { throw 'The data of the user is gone.' }
    'OK  the history and settings are still there'
}
catch {
    "--- $data\log.txt"
    Get-Log
    Get-ChildItem $installed, $env:TEMP -Filter '*elopack*.log' -ErrorAction Ignore | ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 80 }
    throw
}
