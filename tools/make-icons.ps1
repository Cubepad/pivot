# Makes every icon file in src/Pivot.App/Assets from the two drawings beside this script: icon.svg, and icon-small.svg with
# a simpler ball for 32 pixels and below. Microsoft Edge does the drawing, out of sight.
$assets = (Resolve-Path (Join-Path $PSScriptRoot '..\src\Pivot.App\Assets')).Path
$ico = 16, 20, 24, 32, 40, 48, 64, 128, 256

# name, width, height, size of the mark in the middle
$jobs = @(
    , @('SplashScreen.scale-200.png', 1240, 600, 240)
    , @('LockScreenLogo.scale-200.png', 48, 48, 48)
    , @('Square150x150Logo.scale-200.png', 300, 300, 180)
    , @('Square44x44Logo.scale-200.png', 88, 88, 88)
    , @('StoreLogo.png', 50, 50, 50)
    , @('Wide310x150Logo.scale-200.png', 620, 300, 180)
    , @('TitleBarIcon.png', 72, 72, 72)
)
foreach ($s in $ico) { $jobs += , @("ico-$s", $s, $s, $s) }
foreach ($s in 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256) { $jobs += , @("size-$s", $s, $s, $s) }

$page = @'
<pre id="out"></pre><script>
const drawings = [BIG, SMALL], jobs = JOBS;
Promise.all(jobs.map(([name, w, h, mark]) => new Promise((done, fail) => {
  const small = mark <= 32 || name.startsWith('TitleBar');
  const image = new Image();
  image.onerror = fail;
  image.onload = () => {
    const c = document.createElement('canvas'); c.width = w; c.height = h;
    c.getContext('2d').drawImage(image, (w - mark) / 2, (h - mark) / 2, mark, mark);
    done(name + ' ' + c.toDataURL('image/png').split(',')[1]);
  };
  const svg = drawings[small ? 1 : 0].replace('width="96" height="96"', `width="${mark}" height="${mark}"`);
  image.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg);
}))).then(lines => out.textContent = '\n' + lines.join('\n') + '\n');
</script>
'@
$read = { param($f) ConvertTo-Json ([IO.File]::ReadAllText((Join-Path $PSScriptRoot $f))) }
$page = $page.Replace('BIG', (& $read 'icon.svg')).Replace('SMALL', (& $read 'icon-small.svg')).Replace('JOBS', (ConvertTo-Json $jobs -Compress))

$work = Join-Path ([IO.Path]::GetTempPath()) "pivot-icons-$PID"
New-Item -ItemType Directory $work | Out-Null
try {
    [IO.File]::WriteAllText("$work\page.html", $page)
    $edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
    $run = Start-Process $edge -PassThru -RedirectStandardOutput "$work\out.txt" -RedirectStandardError "$work\err.txt" -ArgumentList '--headless=new', '--disable-gpu', '--no-first-run', "--user-data-dir=`"$work\profile`"", '--virtual-time-budget=5000', '--dump-dom', "`"file:///$($work -replace '\\', '/')/page.html`""
    if (-not $run.WaitForExit(30000)) { Stop-Process -Id $run.Id -Confirm:$false; throw 'Edge took too long.' }
    $made = @{}
    # Edge's helpers can hold the output a moment longer, so wait for its last line.
    for ($i = 0; $i -lt 40; $i++) {
        $lines = @(Get-Content "$work\out.txt")
        if ($lines -match '</html>') { break }
        Start-Sleep -Milliseconds 250
    }
    foreach ($line in $lines) {
        if ($line -match '^([\w.-]+) (iVBOR[\w+/=]+)$') { $made[$Matches[1]] = [Convert]::FromBase64String($Matches[2]) }
    }
    if ($made.Count -ne $jobs.Count) { throw "Made $($made.Count) of $($jobs.Count) pictures." }

    foreach ($name in $made.Keys) {
        if ($name -like '*.png') { [IO.File]::WriteAllBytes("$assets\$name", $made[$name]) }
        elseif ($name -like 'size-*') {
            foreach ($kind in '', '_altform-unplated', '_altform-lightunplated') {
                [IO.File]::WriteAllBytes("$assets\Square44x44Logo.target$name$kind.png", $made[$name])
            }
        }
    }

    # The .ico: a small header that lists the pictures, then the pictures themselves.
    $out = New-Object IO.BinaryWriter ([IO.File]::Create("$assets\AppIcon.ico"))
    $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$ico.Count)
    $at = 6 + 16 * $ico.Count
    foreach ($s in $ico) {
        $side = [byte]($s % 256); $length = $made["ico-$s"].Length
        $out.Write($side); $out.Write($side); $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]32)
        $out.Write([uint32]$length); $out.Write([uint32]$at); $at += $length
    }
    foreach ($s in $ico) { $out.Write([byte[]]$made["ico-$s"]) }
    $out.Close()
    "Made $($made.Count) pictures."
}
finally { Start-Sleep -Milliseconds 500; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
