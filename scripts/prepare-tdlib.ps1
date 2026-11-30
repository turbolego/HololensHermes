param(
    [string]$TdRoot = (Join-Path $PSScriptRoot '..\.tdlib-build\td'),
    [string]$VcpkgRoot = (Join-Path $PSScriptRoot '..\.tdlib-build\vcpkg')
)

$ErrorActionPreference = 'Stop'
$TdRoot = (Resolve-Path $TdRoot).Path
$VcpkgRoot = (Resolve-Path $VcpkgRoot).Path

function Assert-Revision([string]$Path, [string]$Revision) {
    $actual = & git -C $Path rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $actual -ne $Revision) {
        throw "The checkout at $Path must be at revision $Revision."
    }
    $changes = & git -C $Path status --porcelain
    if ($LASTEXITCODE -ne 0 -or $changes) {
        throw "The checkout at $Path must be clean."
    }
}

Assert-Revision $TdRoot 'fb93d53452290a7d3baa471e0e527e2a81e3411d'
Assert-Revision $VcpkgRoot 'c3867e714dd3a51c272826eea77267876517ed99'

$env:VCPKG_DISABLE_METRICS = '1'
$env:VCPKG_MAX_CONCURRENCY = '3'
$env:CMAKE_BUILD_PARALLEL_LEVEL = '3'
& "$VcpkgRoot\bootstrap-vcpkg.bat" -disableMetrics
if ($LASTEXITCODE -ne 0) { throw 'vcpkg bootstrap failed.' }
& "$VcpkgRoot\vcpkg.exe" install gperf:x86-windows openssl:x86-uwp zlib:x86-uwp --disable-metrics
if ($LASTEXITCODE -ne 0) { throw 'TDLib dependency installation failed.' }
$env:PATH = "$VcpkgRoot\installed\x86-windows\tools\gperf;$env:PATH"

Push-Location "$TdRoot\example\uwp"
try {
    foreach ($mode in @('prepare', 'config', 'build')) {
        & .\build.ps1 -vcpkg_root $VcpkgRoot -arch x86 -mode $mode -release_only
    }
} finally {
    Pop-Location
}

$output = Join-Path $TdRoot 'example\uwp\build-uwp\x86\RelWithDebInfo'
$files = @('Telegram.Td.winmd', 'Telegram.Td.dll', 'libcrypto-3.dll', 'libssl-3.dll', 'zlib1.dll')
foreach ($file in $files) {
    if (-not (Test-Path (Join-Path $output $file) -PathType Leaf)) {
        throw "The TDLib build did not produce $file."
    }
}
$destination = Join-Path $PSScriptRoot '..\.tdlib-build\lib\x86'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
foreach ($file in $files) {
    Copy-Item -Path (Join-Path $output $file) -Destination (Join-Path $destination $file) -Force
}
Write-Host "TDLib x86 output: $((Resolve-Path $destination).Path)"
