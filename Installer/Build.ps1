#requires -Version 7.0
# Called with the allowlisted ZIP from Package.ps1. The two EXEs use the
# desktop manifest, compiler and icon. No third-party installer is needed.
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory,ParameterSetName='Build')][string]$Destination,
    [Parameter(Mandatory,ParameterSetName='Test')][switch]$Test,
    [Parameter(ParameterSetName='Test')][string]$WorkDir
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$archive = (Get-Item -LiteralPath $Archive -ErrorAction Stop).FullName
if (!$Test -and (Test-Path -LiteralPath $Destination)) { throw '安装程序已存在。' }
if (!$WorkDir) { $WorkDir = Join-Path $root ('.build\Setup-' + [guid]::NewGuid().ToString('N')) }
if (Test-Path -LiteralPath $WorkDir) { throw '请指定新的测试目录。' }
$work = [IO.Directory]::CreateDirectory($WorkDir).FullName
$locator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $locator -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$compiler = Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
$fx = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$refs = @('System','System.Core','System.Xml','System.Xaml','System.IO.Compression','Microsoft.CSharp',
          'WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework') | ForEach-Object { "/r:$fx\$_.dll" }
$opts = @('/nologo','/noconfig','/target:winexe','/platform:x64','/langversion:latest','/optimize+',
          '/deterministic','/debug-','/warnaserror','/utf8output','/codepage:65001',
          "/win32manifest:$root\Desktop\Aeris.manifest","/win32icon:$root\.build\Aeris.ico",
          "/resource:$root\.build\Aeris.ico,Icon","/resource:$PSScriptRoot\Setup.xaml,Window",
          "$PSScriptRoot\Setup.cs","$PSScriptRoot\Install.cs")
$remove = Join-Path $work 'Uninstall.exe'
$setup = Join-Path $work 'Setup.exe'
$index = Join-Path $work 'Files.txt'
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    # Bake the exact list into both executables. Uninstall never accepts
    # paths from the registry, the filesystem or command-line arguments.
    $lines = foreach ($entry in $zip.Entries) {
        if ($entry.FullName -cnotmatch '^Aeris/([A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+(\.[A-Za-z0-9_-]+)*$' -or
            $entry.FullName -match '^Aeris/(Data/|Uninstall\.exe$)') { throw '意外的压缩包路径。' }
        $stream = $entry.Open()
        try {
            $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
            "$hash $($entry.FullName.Substring(6))"
        } finally { $stream.Dispose() }
    }
    Set-Content -LiteralPath $index -Value $lines -Encoding ascii
} finally { $zip.Dispose() }
$opts += "/resource:$index,Files"
& $compiler @opts @refs "/out:$remove" /define:REMOVE
if ($LASTEXITCODE) { throw '无法构建卸载工具。' }
$opts += @("/out:$setup","/resource:$archive,Archive","/resource:$remove,Uninstall")
if ($Test) { $opts += @('/define:SETUP_QA',"$PSScriptRoot\Tests.cs") }
& $compiler @opts @refs
if ($LASTEXITCODE) { throw '无法构建安装程序。' }
# Verify the published portable ZIP and the embedded resource byte-for-byte.
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($setup))
$embedded = $assembly.GetManifestResourceStream('Archive')
try {
    if ((Get-FileHash -InputStream $embedded).Hash -ne (Get-FileHash -LiteralPath $archive).Hash) {
        throw '安装程序与便携包内容不一致。'
    }
} finally { $embedded.Dispose() }
if ($Test) {
    $session = Start-Process -FilePath $setup -WorkingDirectory $work -WindowStyle Hidden -PassThru
    try {
        if (!$session.WaitForExit(60000)) {
            if (!$session.HasExited) { $session.Kill() }
            throw '安装程序测试超时。'
        }
        Get-Content -LiteralPath "$work\Setup.log" -Encoding utf8
        if ($session.ExitCode) { throw '安装程序测试失败。' }
        "界面图和复测记录保存在 $work"
    } finally { $session.Dispose() }
    [IO.File]::Delete($setup)
    [IO.File]::Delete($remove)
} else {
    [IO.File]::Move($setup,[IO.Path]::GetFullPath($Destination))
    [IO.File]::Delete($remove)
    [IO.File]::Delete($index)
    [IO.Directory]::Delete($work)
}
