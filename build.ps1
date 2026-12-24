param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/unsafe+','/resource:assets\hit.wav,Hit.wav',
           '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Core.dll')
$files = (Get-ChildItem -LiteralPath 'src' -Filter '*.cs').FullName
& $compiler @flags /target:winexe /out:PianoRush.exe /win32manifest:app.manifest @files
if ($LASTEXITCODE) { throw 'Build failed' }
if ($Test) {
    & $compiler @flags /target:exe /main:Checks /out:tests\Checks.exe @files tests\*.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\tests\Checks.exe
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
