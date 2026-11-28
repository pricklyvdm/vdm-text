# Builds dist\VDM.Text.exe with the C# compiler that ships with Windows (.NET Framework 4.x). Nothing to install.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework C# compiler was not found.' }
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$exe = Join-Path $dist 'VDM.Text.exe'
& $compiler /nologo /optimize+ /target:winexe /codepage:65001 "/out:$exe" "/win32icon:$(Join-Path $root 'icon.ico')" `
    /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll (Join-Path $root 'VDM.Text.cs')
if ($LASTEXITCODE -ne 0) { throw 'VDM Text build failed.' }
$p = Start-Process -FilePath $exe -ArgumentList '--self-test' -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "Self-test failed with code $($p.ExitCode)." }
Write-Host "Built and self-tested: $exe"
