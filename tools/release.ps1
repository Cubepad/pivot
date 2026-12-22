# Builds Pivot as one .exe that runs on its own: no installer, no .NET or Windows App SDK to install first.
# The result is release\Pivot-<version>-x64.exe and its SHA-256. Nothing is published; attach the file to a GitHub release.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'src\Pivot.App'
$out = Join-Path $root 'release'
$work = Join-Path $app 'bin\standalone\'

# resources.pri: under its default name, Pivot.App.pri, Windows only finds it while the .exe is called Pivot.App.exe, and
# a renamed one ("Pivot (1).exe") closes at once.
$version = ([xml](Get-Content (Join-Path $app 'Pivot.App.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
& $dotnet publish $app -c Release -r win-x64 -p:Platform=x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true `
    -p:SelfContained=true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:PublishReadyToRun=true -p:PublishTrimmed=false -p:ProjectPriFileName=resources.pri -p:DebugType=none "-p:PublishDir=$work" -v q -nologo
if ($LASTEXITCODE) { throw 'The build failed.' }

New-Item -ItemType Directory -Force $out | Out-Null
$exe = Join-Path $out "Pivot-$version-x64.exe"
Copy-Item (Join-Path $work 'Pivot.App.exe') $exe -Force
"{0}`n{1:N0} MB`nSHA-256 {2}" -f $exe, ((Get-Item $exe).Length / 1MB), (Get-FileHash $exe).Hash
