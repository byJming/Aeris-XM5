#requires -Version 7.0
# Compile the patched sources directly. All input samples and application
# sessions are simulated in memory. No device, media file or Cargo is needed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Engine,
    [string]$Rustc = 'rustc'
)
$ErrorActionPreference = 'Stop'
$src = Join-Path (Resolve-Path -LiteralPath $Engine).Path 'app/src'
$pipeline = Join-Path $src 'crates/pipeline/src'
$detector = Join-Path $src 'core/src/scene.rs'
$probe = Join-Path $pipeline 'scene.rs'
$convert = Join-Path $pipeline 'convert.rs'
$fixture = Join-Path $PSScriptRoot 'Measure-Detection.rs'
foreach ($file in $detector, $probe, $convert, $fixture) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Missing $(Split-Path -Leaf $file). Check the source layout and apply the Aeris patch first."
    }
}

# Reuse the production format definition without linking the Bluetooth stack.
$lib = Get-Content -LiteralPath (Join-Path $pipeline 'lib.rs') -Raw -Encoding utf8
$format = [regex]::Match($lib, '(?s)pub struct InputFormat \{.*?impl InputFormat \{.*?\n\}').Value
if (!$format) { throw 'InputFormat declaration changed.' }
$driver = @"
#![allow(dead_code)]
extern crate self as pipeline;
extern crate self as win_sys;
#[path = r"$convert"] mod convert;
#[path = r"$probe"] mod scene;
#[path = r"$detector"] mod detector;
#[path = r"$fixture"] mod bench;
pub use bench::{audio_policy, process};
pub use convert::SampleType;
#[derive(Clone, Copy)]
$format
fn main() { bench::run(); }
"@

$exe = Join-Path ([IO.Path]::GetTempPath()) ("aeris-scene-{0}.exe" -f [guid]::NewGuid().ToString('N'))
try {
    $driver | & $Rustc --edition=2024 --crate-name aeris_scene -O -C debuginfo=0 -o $exe -
    if ($LASTEXITCODE) { throw 'Scene test compilation failed.' }
    & $exe
    if ($LASTEXITCODE) { throw 'Scene regression failed.' }
} finally {
    foreach ($file in $exe, [IO.Path]::ChangeExtension($exe, 'pdb')) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
}
