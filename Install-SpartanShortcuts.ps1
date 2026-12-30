param([switch]$IncludeTest)
$ErrorActionPreference = 'Stop'

# Run from an extracted package or the source checkout after publishing.
$appDir = $PSScriptRoot
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Spartan.csproj')) {
    $appDir = Join-Path $PSScriptRoot 'out\Spartan'
}
$app = Join-Path $appDir 'Spartan.exe'
$appIcon = Join-Path $appDir 'Spartan.ico'
if (!(Test-Path -LiteralPath $appIcon -PathType Leaf)) { $appIcon = $app }
if (!(Test-Path -LiteralPath $app -PathType Leaf)) {
    throw 'Publish Spartan with .\package.ps1 or extract the complete portable package first.'
}
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$programs = [Environment]::GetFolderPath('Programs')
$shell = New-Object -ComObject WScript.Shell

function Install-SpartanLink($folder, $name, $target, $description, $icon) {
    $path = Join-Path $folder "$name.lnk"
    $link = $shell.CreateShortcut($path)
    if ((Test-Path -LiteralPath $path) -and $link.TargetPath -ne $target) {
        throw "An existing shortcut at $path points elsewhere. It was left unchanged."
    }
    $link.TargetPath = $target
    $link.WorkingDirectory = Split-Path -Parent $target
    $link.Arguments = ''
    $link.Description = $description
    $link.IconLocation = "$icon,0"
    $link.Save()
    $saved = $shell.CreateShortcut($path)
    if ($saved.TargetPath -ne $target -or $saved.Arguments -or !(Test-Path -LiteralPath $saved.TargetPath -PathType Leaf)) {
        throw "Could not verify $path"
    }
    Write-Output "$path -> $($saved.TargetPath)"
}

foreach ($folder in $desktop, $programs) {
    Install-SpartanLink $folder 'Spartan' $app 'Open Spartan (50 minutes). Focus starts only after confirmation.' $appIcon
}
if ($IncludeTest) {
    $test = Join-Path $PSScriptRoot 'Test Spartan - 5 minutes.cmd'
    if (!(Test-Path -LiteralPath $test -PathType Leaf)) { throw 'The test launcher is available in the source checkout only.' }
    Install-SpartanLink $programs 'Spartan Test - 5 minutes' $test 'Open the five-minute test build with its separate profile.' $appIcon
}
