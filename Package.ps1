#requires -Version 7.0
# Keep the archive independent of the user's working tree, profiles and logs.
$ErrorActionPreference = 'Stop'
$version = '1.6.1-preview.1'
$stem = "Aeris-$version-Windows-x64"
$output = Join-Path $PSScriptRoot ".build\Release\$version"
$archive = Join-Path $output "$stem.zip"
$checksum = Join-Path $output 'SHA256SUMS.txt'
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $checksum)) {
    throw '已有同版本的发布文件。请先另存。'
}

$files = @(
    'Aeris.cmd','Aeris-Video.cmd','README.md','NOTICE.md','BUILD-notes.md','LICENSE',
    'App/bluecaster.exe','App/bluecaster-core.exe','App/bluecaster-driver.exe',
    'LICENSES/BlueCaster-MIT.txt'
)
$files += @('Apache-2.0.txt','aptx-adaptive-LICENSE.txt','BTstack-LICENSE.txt',
    'lhdcv5-enc-LICENSE.txt','liblc3-LICENSE.txt','libldac-LICENSE.txt','libldac-NOTICE.txt',
    'micro-ecc-LICENSE.txt','opus-COPYING.txt','rust-crates.txt','ssc-enc-LICENSE.txt',
    'THIRD_PARTY_LICENSES.md') | ForEach-Object { "LICENSES/third-party/$_" }
$files += @('device','auto','room','start','pairing','equalizer','flyout-settings','edge') | ForEach-Object { "docs/$_.png" }
$files += 'docs/edge.webp'
foreach ($file in $files) {
    $source = Get-Item -LiteralPath (Join-Path $PSScriptRoot $file)
    if ($source.Length -le 0 -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "文件无效 $file"
    }
}
$player = (Get-Item -LiteralPath "$PSScriptRoot\App\bluecaster.exe").VersionInfo
if ($player.ProductVersion -ne $version) { throw "桌面程序版本不匹配 $($player.ProductVersion)" }
foreach ($name in 'bluecaster-core.exe','bluecaster-driver.exe') {
    $built = Join-Path $PSScriptRoot ".build\target\x86_64-pc-windows-msvc\release\$name"
    if ((Get-FileHash -LiteralPath $built).Hash -ne (Get-FileHash -LiteralPath "$PSScriptRoot\App\$name").Hash) {
        throw "$name 与本次构建不匹配。"
    }
}

[void][IO.Directory]::CreateDirectory($output)
$zip = [IO.Compression.ZipFile]::Open($archive,'Create')
try {
    foreach ($file in $files) {
        $path = Join-Path $PSScriptRoot $file
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,"Aeris/$file",'Optimal')
    }
} finally { $zip.Dispose() }
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath $checksum -Value "$hash  $stem.zip" -Encoding ascii
Get-Item -LiteralPath $archive,$checksum | Select-Object Name,Length
