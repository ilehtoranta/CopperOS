[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/copperbench/68000'),
    [string]$CopperStartRoot = (Join-Path $PSScriptRoot '../../CopperStart'),
    [string]$CopperSharpRoot = (Join-Path $PSScriptRoot '../../CopperSharp68k'),
    [string]$Python = 'python',
    [switch]$ReuseRom,
    [switch]$Verify
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$output = [IO.Path]::GetFullPath($OutputDirectory)
$start = (Resolve-Path -LiteralPath $CopperStartRoot).Path
$sdk = (Resolve-Path -LiteralPath $CopperSharpRoot).Path
$null = New-Item -ItemType Directory -Force -Path $output
if (!$ReuseRom) {
    & (Join-Path $start 'build/Build-DiskBootRom.ps1') -CopperBench -FileSystemProfile Classic -ArtifactRoot $output -CopperSharpRoot $sdk
    if ($LASTEXITCODE) { throw 'CopperBench ROM build failed.' }
}
$manifest = Get-Content -Raw -LiteralPath (Join-Path $output 'disk-boot-manifest.json') | ConvertFrom-Json
if ($manifest.bootServices -ne 'CopperBench' -or $manifest.fileSystemProfile -ne 'Classic') {
    throw 'The target directory does not contain a Classic CopperBench build.'
}
foreach ($rom in @('CopperStart-DiskBoot.rom', 'CopperStart-DesktopExtension.rom')) {
    $file = Get-Item -LiteralPath (Join-Path $output $rom)
    $expected = if ($rom -eq 'CopperStart-DiskBoot.rom') { $manifest.sha256 } else { $manifest.extensionRom.sha256 }
    if ($file.Length -ne 524288 -or (Get-FileHash -LiteralPath $file.FullName).Hash -ne $expected) {
        throw "Unexpected ROM bank or checksum for $rom"
    }
}

$command = Join-Path $PSScriptRoot '../src/Commands/LoadWB'
$bin = Join-Path $output 'C'
$null = New-Item -ItemType Directory -Force -Path $bin
dotnet publish $command -c Release -p:CopperSharpCilica=false "-p:CopperSharp68kRoot=$sdk" `
    "-p:CopperOSPythonExecutable=$Python" "-p:CopperOSCDirectory=$bin/"
if ($LASTEXITCODE) { throw 'LoadWB build failed.' }
$load = Join-Path $bin 'LoadWB'
$async = Join-Path $output 'Libs/asyncio.library'
dotnet run --project (Join-Path $PSScriptRoot 'AsyncIO.LibraryBuilder') -c Release `
    -p:CopperOSUseLocalCopperSharp=true "-p:CopperSharp68kRoot=$sdk" -- $async
if ($LASTEXITCODE) { throw 'asyncio.library build failed.' }
$editor = Join-Path $bin 'CopperInfo'
if (!(Test-Path -LiteralPath $editor)) { throw 'Rebuild the extension to generate C:CopperInfo.' }
$disk = Join-Path $output 'CopperBench.adf'
& $Python -B (Join-Path $PSScriptRoot 'ImageBuilder/build_copperbench.py') --loadwb $load --asyncio $async --information $editor --output $disk
if ($LASTEXITCODE) { throw 'FFS image build or verification failed.' }
if ($Verify) {
    $saved = @{}
    $settings = @{
        COPPERSTART_COPPERBENCH_ROM = $output
        COPPERSTART_COPPERBENCH_DISK = $disk
        COPPERSTART_FLOPPY_ARTIFACT_ROOT = $output
        COPPERSTART_LOADWB_FILE = $load
        COPPERSTART_ASYNCIO_FILE = $async
        COPPERSTART_INFO_FILE = $editor
    }
    try {
        foreach ($key in $settings.Keys) {
            $saved[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $settings[$key])
        }
        dotnet test (Join-Path $start 'tests/CopperStart.Floppy.Native.Tests') -c Release `
            --filter 'FullyQualifiedName~NativeCopperBenchRomTests|FullyQualifiedName~NativeCopperBenchAsyncTests' --logger 'console;verbosity=detailed'
        if ($LASTEXITCODE) { throw 'CopperBench boot or interaction tests failed.' }
    } finally {
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
    }
}
Write-Output "Built $disk"
