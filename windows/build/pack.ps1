<#
.SYNOPSIS
Builds the app and packs it as an installer and an update package.
.DESCRIPTION
If the output folder already has the package of an earlier version, a small update from that version is made too.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Output
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$windows = Split-Path $PSScriptRoot
$app = Join-Path $windows 'src/ClipperZero.App'
$publish = Join-Path $windows "artifacts/publish/$Version"
if (Test-Path $publish) { Remove-Item $publish -Recurse }

dotnet publish $app -c Release -r win-x64 --self-contained -p:Version=$Version -p:DebugType=embedded -o $publish

Push-Location $windows # where the version of vpk is set
try {
    dotnet tool restore
    # The id is also the name of the folder that the app is installed in. It must differ from the data folder "Clipper Zero",
    # because uninstalling deletes it.
    dotnet vpk pack --packId TSelim.ClipperZero --packVersion $Version --packDir $publish --mainExe ClipperZero.exe `
        --runtime win10.0.19041-x64 `
        --packTitle 'Clipper Zero' --packAuthors 'Talha Selimhan' --icon (Join-Path $app 'Assets/app.ico') `
        --shortcuts StartMenuRoot --noPortable --outputDir $Output
}
finally { Pop-Location }
