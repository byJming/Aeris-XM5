#requires -Version 7.0
# The two WPF fixtures only use simulated state, never a running audio service.
$ErrorActionPreference='Stop'
$base=Join-Path $PSScriptRoot '.build'
$locator=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $locator -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$compiler=Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
Push-Location -LiteralPath $PSScriptRoot
try {
    [void][IO.Directory]::CreateDirectory($base)
    foreach($test in 'Listening','Bridge'){
        $files=@('Desktop\Headset.cs',"Desktop\$test.cs","Source\Tests\$($test)Test.cs")
        if($test -eq 'Bridge'){$files+=@('Desktop\SetupBridge.cs','Desktop\EngineHost.cs')}
        & $compiler /nologo /langversion:latest /platform:x64 /codepage:65001 /warnaserror /reference:System.Web.Extensions.dll "/out:$base\$test.exe" @files
        if($LASTEXITCODE){throw "Compilation failed $test"}
        & "$base\$test.exe"
        if($LASTEXITCODE){throw "Regression failed $test"}
    }
    foreach($item in @(@('Tests','Checks'),@('Screenshots','Screenshots'))){
        & .\Build.ps1 -Mode $item[0]
        $session=Start-Process -FilePath "$base\$($item[1]).exe" -WindowStyle Hidden -WorkingDirectory $base -PassThru
        if(!$session.WaitForExit(20000) -or $session.ExitCode){throw "WPF test failed $($item[0]). See .build\preview-error.txt"}
    }
    foreach($name in 'auto','start','room','device','equalizer','pairing','first'){
        if(!(Test-Path -LiteralPath "$base\$name.png" -PathType Leaf)){throw "Missing screenshot $name"}
    }
    'Listening, mock IPC, offline WPF and screenshot checks passed.'
} finally {Pop-Location}
