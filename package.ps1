$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
dotnet publish Spartan.csproj -c Release -r win-x64 --self-contained --no-restore -p:DebugType=None -o out\Spartan -v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
Copy-Item README.md,ACCEPTANCE.md,LOCKDOWN.md -Destination out\Spartan
$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$version = ([xml](Get-Content Spartan.csproj -Raw)).Project.PropertyGroup.RuntimeFrameworkVersion
$licenses = 'out\Spartan\licenses'
Copy-Item -LiteralPath "$nuget\microsoft.netcore.app.runtime.win-x64\$version\LICENSE.TXT" -Destination "$licenses\dotnet.txt"
Copy-Item -LiteralPath "$nuget\microsoft.netcore.app.runtime.win-x64\$version\THIRD-PARTY-NOTICES.TXT" -Destination "$licenses\dotnet-notices.txt"
Copy-Item -LiteralPath "$nuget\microsoft.windowsdesktop.app.runtime.win-x64\$version\LICENSE" -Destination "$licenses\windowsdesktop.txt"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$folder = (Resolve-Path 'out\Spartan').Path
$archive = Join-Path $PSScriptRoot 'out\Spartan-win-x64.zip'
$tmp = Join-Path $PSScriptRoot ('out\'+[guid]::NewGuid().ToString()+'.zip')
[System.IO.Compression.ZipFile]::CreateFromDirectory($folder,$tmp,[System.IO.Compression.CompressionLevel]::Fastest,$true)
Move-Item -LiteralPath $tmp -Destination $archive -Force
Compress-Archive -Path *.cs,*.csproj,*.cmd,*.md,package.json,package-lock.json,package.ps1,web,tests,.gitignore -DestinationPath out\Spartan-source.zip -Force
foreach ($zip in Get-ChildItem -Path 'out\Spartan-*.zip') {
    $read = [System.IO.Compression.ZipFile]::OpenRead($zip.FullName)
    try {
        Write-Output "$($zip.Name) contains $($read.Entries.Count) entries."
        if ($zip.FullName -eq $archive) {
            foreach ($item in 'Spartan.exe','Spartan.dll','WebView2Loader.dll','web/pdf/pdf.worker.min.mjs','web/ink/index.mjs','web/board.mjs','web/board-store.mjs','web/signin.js','README.md','ACCEPTANCE.md') {
                if (!$read.GetEntry("Spartan/$item")) {throw "Missing $item"}
            }
        }
    } finally { $read.Dispose() }
}
