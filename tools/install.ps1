# Builds Pivot and puts it into the installed app, with the optimised, precompiled program files: pages open about twice as
# fast the first time, and the app starts about a third faster than a Debug build. Visual Studio's own Start (F5) puts a
# Debug build back; run this again afterwards. Close Pivot first. The database and pictures are not touched.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'src\Pivot.App'
$build = Join-Path $app 'bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64'
$installed = Join-Path $build 'AppX'
$fast = Join-Path $app 'bin\fast'

if (Get-Process Pivot.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($installed) }) { throw 'Pivot is open. Close it and run this again.' }
if (-not (Test-Path (Join-Path $installed 'AppxManifest.xml'))) { throw 'Pivot is not installed yet: start it once from Visual Studio.' }

$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
& $dotnet build $app -p:Platform=x64 -v q -nologo
if ($LASTEXITCODE) { throw 'The build failed.' }
& $dotnet publish $app -c Release -p:Platform=x64 -p:PublishReadyToRun=true -p:PublishTrimmed=false -o $fast -v q -nologo
if ($LASTEXITCODE) { throw 'The optimised build failed.' }

robocopy $build $installed /E /R:2 /W:1 /XD $installed /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying failed ($LASTEXITCODE)." }

# Only the .NET libraries both builds have; everything that belongs to the package stays as it is.
$swapped = 0
foreach ($file in Get-ChildItem $installed -Filter *.dll) {
    $better = Join-Path $fast $file.Name
    if ((Test-Path $better) -and (Get-FileHash $better).Hash -ne (Get-FileHash $file.FullName).Hash) {
        Copy-Item $better $file.FullName -Force
        $swapped++
    }
}
"Installed. $swapped program files are the optimised ones."
exit 0
