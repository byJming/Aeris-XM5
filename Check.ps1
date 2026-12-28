#requires -Version 7.0
# Uses only simulated headset, player and IPC state. No running audio service is contacted.
$ErrorActionPreference='Stop'
$base=Join-Path $PSScriptRoot '.build'
$locator=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $locator -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
$compiler=Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
$fx="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
function Invoke-WpfCheck([string]$Program,[string]$Argument,[string]$Report) {
    $params=@{FilePath="$base\$Program.exe";WindowStyle='Hidden';WorkingDirectory=$base;PassThru=$true}
    if($Argument){$params.ArgumentList=$Argument}
    $session=Start-Process @params
    try {
        if(!$session.WaitForExit(20000)){
            if(!$session.HasExited){$session.Kill(); $session.WaitForExit()}
            throw "Timed out running $Program $Argument"
        }
        if($session.ExitCode){throw "WPF test failed $Program $Argument. See .build\$Report"}
    } finally { $session.Dispose() }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    [void][IO.Directory]::CreateDirectory($base)
    foreach($test in 'Listening','Bridge'){
        $files=@('Desktop\Headset.cs',"Desktop\$test.cs","Source\Tests\$($test)Test.cs")
        if($test -eq 'Bridge'){
            $files+=@('Desktop\SetupBridge.cs','Desktop\EngineHost.cs',
                "/reference:$fx\System.Runtime.dll","/reference:$env:SystemRoot\System32\WinMetadata\Windows.Data.winmd",
                "/reference:$env:SystemRoot\System32\WinMetadata\Windows.Foundation.winmd")
        }
        & $compiler /nologo /langversion:latest /platform:x64 /codepage:65001 /warnaserror /reference:System.Web.Extensions.dll "/out:$base\$test.exe" @files
        if($LASTEXITCODE){throw "Compilation failed $test"}
        & "$base\$test.exe"
        if($LASTEXITCODE){throw "Regression failed $test"}
    }
    & .\Build.ps1 -Mode Tests
    Invoke-WpfCheck Checks '' 'preview-error.txt'
    Invoke-WpfCheck Checks '--orbit' 'OrbitTest.log and preview-error.txt'
    & .\Build.ps1 -Mode Screenshots
    Invoke-WpfCheck Screenshots '' 'preview-error.txt'
    foreach($name in 'auto','start','room','device','equalizer','pairing','welcome','first','flyout-settings'){
        if(!(Test-Path -LiteralPath "$base\$name.png" -PathType Leaf)){throw "Missing screenshot $name"}
    }
    'Listening, mock IPC, offline SMTC, flyout, WPF and screenshot checks passed.'
} finally {Pop-Location}
