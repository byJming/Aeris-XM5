# Build only the offline showcase entry point. Never open the UI or its IPC client.
param([switch]$Cover)
$ErrorActionPreference='Stop'
$src=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out=[IO.Directory]::CreateDirectory("$src\.build\Media").FullName
$desktop="$src\Desktop"
$locator=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $locator -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$csc=Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
$fx="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$ref=@('System','System.Core','System.Xml','System.Xaml','System.Web.Extensions','System.Drawing','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework','System.Runtime','System.Runtime.InteropServices.WindowsRuntime') | ForEach-Object { "/r:$fx\$_.dll" }
$ref+=@('Data','Foundation','Media') | ForEach-Object { "/r:$env:SystemRoot\System32\WinMetadata\Windows.$_.winmd" }
$files=@(Get-ChildItem $desktop -Filter *.cs | ForEach-Object FullName)
$opts=@('/nologo','/noconfig','/langversion:latest','/optimize+','/platform:x64','/deterministic','/utf8output','/codepage:65001','/target:winexe','/main:Aeris.Reel',"/win32manifest:$desktop\Aeris.manifest","/resource:$desktop\Orbit.xaml,Orbit")
$opts+="/resource:$desktop\Headphones.png,Headphones"
& $csc @opts @ref "/out:$out\Reel.exe" @files "$PSScriptRoot\Reel.cs"
if($LASTEXITCODE){throw 'Showcase compilation failed.'}
$p=Start-Process -FilePath "$out\Reel.exe" -ArgumentList $(if($Cover){'cover'}else{'all'}) -WorkingDirectory $out -WindowStyle Hidden -PassThru
try {
    if (!$p.WaitForExit(150000)) {
        if (!$p.HasExited) { $p.Kill($true) }
        throw 'Showcase timed out.'
    }
    if ($p.ExitCode) { throw 'Showcase failed.' }
} finally { $p.Dispose() }
Get-Item "$out\cover.png" | Select-Object Name,Length
if (!$Cover) {
    & ffmpeg.exe -v error -y -i "$out\master.mkv" -an -vf "fps=25,scale=1168:-2:flags=lanczos" -vcodec libwebp_anim -lossless 0 -quality 88 -loop 0 -compression_level 4 -threads 3 "$out\edge.webp"
    if($LASTEXITCODE){throw 'WebP encoding failed.'}
}
