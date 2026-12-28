#requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('Player','Tests','Screenshots')][string]$Mode='Player')
$ErrorActionPreference='Stop'
$locator=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $locator)){throw '请安装 Visual Studio 2022 生成工具和 .NET 桌面生成工具。'}
$vs=& $locator -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$compiler=Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
$fx="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$ref=@('System','System.Core','System.Xml','System.Xaml','System.Web.Extensions','System.Drawing','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework') | ForEach-Object {"/r:$fx\$_.dll"}
$ref+=@("/r:$fx\System.Runtime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll")
$ref+=@('Data','Foundation','Media') | ForEach-Object { "/r:$env:SystemRoot\System32\WinMetadata\Windows.$_.winmd" }
$dest=@{Player='App\bluecaster.exe'; Tests='.build\Checks.exe'; Screenshots='.build\Screenshots.exe'}[$Mode]
Push-Location -LiteralPath $PSScriptRoot
try {
    [void][IO.Directory]::CreateDirectory("$PSScriptRoot\.build")
    if($Mode -eq 'Player'){
        if(Test-Path -LiteralPath $dest){throw 'App 中已有播放器。请先另存，或在新的源码目录生成。'}
        [void][IO.Directory]::CreateDirectory("$PSScriptRoot\App")
    }
    & .\Source\Logo.ps1
    $opts=@('/nologo','/noconfig','/target:winexe','/platform:x64','/langversion:latest','/optimize+','/deterministic','/debug-','/warnaserror','/utf8output','/codepage:65001',"/out:$dest",'/win32manifest:Desktop\Aeris.manifest','/resource:Desktop\Shell.xaml,Shell','/resource:Desktop\Studio.xaml,Studio','/win32icon:.build\Aeris.ico','/resource:.build\Aeris.ico,Icon')
    $opts+='/resource:Desktop\Orbit.xaml,Orbit'
    $opts+='/resource:Desktop\Headphones.png,Headphones'
    $opts+='/resource:Source\Audio\Glimmer.wav,Glimmer'
    $files=@(Get-ChildItem -LiteralPath Desktop -Filter '*.cs' -File | ForEach-Object FullName)
    if($Mode -eq 'Tests'){
        $opts+='/define:QA'
        $files+=@('Preview','RoomChecks','WelcomeChecks','MediaTest','OrbitTest','EdgeTest','TransportTest') | ForEach-Object { "Source\Tests\$_.cs" }
    }
    if($Mode -eq 'Screenshots'){
        $opts+='/define:SHOWCASE'
        $files+='Source\Tests\Showcase.cs'
    }
    & $compiler @opts @ref @files
    if($LASTEXITCODE){throw "编译失败 $Mode"}
    Get-Item -LiteralPath $dest | Select-Object Name,Length
} finally {Pop-Location}
