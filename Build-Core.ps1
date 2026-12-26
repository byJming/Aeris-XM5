#requires -Version 7.0
# Run from the public source tree. Only the local build clone is patched.
param([switch]$Fetch, [switch]$Offline)
$ErrorActionPreference = 'Stop'
$upstream = 'https://github.com/SeiyaFunaokaJP/BlueCaster.git'
$revision = 'c3637d1f645662200b4699cdb5f8833b3dae2eb5'
$patch = Join-Path $PSScriptRoot 'Source\Aeris-Core.patch'
$work = Join-Path $PSScriptRoot '.build'
$source = Join-Path $work 'BlueCaster'
$target = Join-Path $work 'target'
$app = Join-Path $PSScriptRoot 'App'
$programs = 'bluecaster-core.exe','bluecaster-driver.exe'
$triple = 'x86_64-pc-windows-msvc'

if ($Fetch -and $Offline) { throw '请选择 -Fetch 或 -Offline。' }
if (!$IsWindows -or [Environment]::Is64BitProcess -eq $false) { throw '请使用 Windows x64 和 64 位 PowerShell 7。' }
foreach ($name in $programs) {
    if (Test-Path -LiteralPath (Join-Path $app $name)) { throw "App 中已有 $name。请在新的源码目录中构建。" }
}
if (!(Test-Path -LiteralPath $patch -PathType Leaf)) { throw '缺少 Source\Aeris-Core.patch。' }
if ($env:GIT_DIR -or $env:GIT_INDEX_FILE -or $env:GIT_WORK_TREE -or $env:GIT_COMMON_DIR) {
    throw '检测到外部 Git 工作区或索引设置。请使用独立的 PowerShell 会话。'
}
foreach ($tool in 'git.exe','rustc.exe','cargo.exe') {
    if (!(Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue)) { throw "缺少 $tool" }
}
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere -PathType Leaf) -or
    !(& $vswhere -latest -products * -version '[17.0,)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)) {
    throw '请安装 Visual Studio 2022 或更高版本的 C++ 桌面开发工具和 Windows SDK。'
}

function Invoke-AerisGit {
    & git.exe -C $source @args
    if ($LASTEXITCODE) { throw "Git 步骤失败 ($($args[0]))。已有文件保持原位。" }
}

if (!(Test-Path -LiteralPath $source)) {
    if (!$Fetch) { throw '首次构建请阅读 BUILD-notes.md，然后使用 -Fetch 下载依赖。' }
    [void](New-Item -ItemType Directory -Path $source)
    Invoke-AerisGit init --quiet
    Invoke-AerisGit config --local core.autocrlf false
    Invoke-AerisGit remote add origin $upstream
    Invoke-AerisGit fetch --no-tags --depth=1 origin $revision
    Invoke-AerisGit checkout --quiet --detach --no-recurse-submodules $revision
    Invoke-AerisGit submodule update --init --recursive
    Invoke-AerisGit apply --check --index $patch
    Invoke-AerisGit apply --index $patch
    # Record the exact patched tree inside the disposable clone, without a commit.
    $tree = Invoke-AerisGit write-tree
    Invoke-AerisGit config --local aeris.previewTree $tree
}

# A repeat build never resets, cleans or re-patches an existing checkout.
if (!(Test-Path -LiteralPath "$source\.git" -PathType Container) -or
    (Invoke-AerisGit rev-parse HEAD) -ne $revision -or
    (Invoke-AerisGit config --local --get aeris.previewTree) -ne (Invoke-AerisGit write-tree)) {
    throw '构建目录与预期源码不符。请保留原目录，在新的源码目录中重试。'
}
$modules = @(Invoke-AerisGit submodule status --recursive)
if ($modules.Count -ne 7 -or ($modules -match '^[^ ]')) { throw '缺少子模块或子模块版本不符。' }
Invoke-AerisGit diff --quiet --ignore-submodules=none
Invoke-AerisGit apply --check --reverse --index $patch

& "$PSScriptRoot\Source\Logo.ps1"
[IO.File]::Copy("$work\Aeris.ico", "$source\app\resources\aeris.ico", $true)
# Preserve upstream static CRT linkage while replacing build paths in diagnostics.
$homeDir = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { Join-Path $HOME '.cargo' }
$vars = @{
    BLUECASTER_KEEP_OUTPUT_MUTED = '1'
    CARGO_PROFILE_RELEASE_LTO = 'off'
    CARGO_PROFILE_RELEASE_CODEGEN_UNITS = '16'
    CARGO_PROFILE_RELEASE_DEBUG = '0'
    CARGO_PROFILE_RELEASE_STRIP = 'debuginfo'
    CARGO_ENCODED_RUSTFLAGS = @('-C','target-feature=+crt-static',
        "--remap-path-prefix=$homeDir=/cargo","--remap-path-prefix=$source=/bluecaster",
        "--remap-path-prefix=$target=/target") -join [char]31
}
$previous = @{}
Push-Location -LiteralPath $source
try {
    # The mute guard reads this at compile time. Keep output muted on disconnect.
    foreach ($key in $vars.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
        [Environment]::SetEnvironmentVariable($key,$vars[$key],'Process')
    }
    $compiler = & rustc.exe --version
    if ($LASTEXITCODE -or $compiler -notlike 'rustc 1.100.1 *') { throw '请使用上游指定的 Rust 1.100.1。' }
    $extra = @()
    if ($Offline) { $extra += '--offline' }
    & cargo.exe build @extra --release --locked --target $triple --target-dir $target -p bluecaster-core-exe -p bluecaster-driver --bins
    if ($LASTEXITCODE) { throw '核心编译失败。' }
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
    Pop-Location
}
[void][IO.Directory]::CreateDirectory($app)
foreach ($name in $programs) {
    [IO.File]::Copy("$target\$triple\release\$name", "$app\$name", $false)
    Get-FileHash -Algorithm SHA256 -LiteralPath "$app\$name"
}
