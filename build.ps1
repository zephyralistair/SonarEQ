[CmdletBinding()]
param([switch]$UiSmoke)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) {
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework 4.x compiler missing.' }
    New-Item -ItemType Directory -Path out -Force | Out-Null
    $sources = @(Get-ChildItem -Path 'src\*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
    $flags = @('/nologo','/noconfig','/optimize+','/platform:anycpu','/codepage:65001',
        '/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
        '/r:System.Runtime.Serialization.dll','/r:System.Xml.dll')
    & $compiler @flags /target:winexe /win32icon:src\SonarEQ.ico /out:out\SonarEQ.exe @sources
    if ($LASTEXITCODE) { throw 'Application build failed.' }
    & $compiler @flags /target:exe /main:SonarEQ.Tests /out:out\Test.exe @sources tests\Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed.' }
    & .\out\Test.exe
    if ($LASTEXITCODE) { throw 'Regression tests failed.' }
    if ($UiSmoke) {
        & $compiler @flags /target:exe /main:SonarEQ.UiTest /out:out\UiSmoke.exe @sources tests\UiSmoke.cs
        if ($LASTEXITCODE) { throw 'UI test build failed.' }
        $tmp = Join-Path ([IO.Path]::GetTempPath()) ('SonarEQ-test-' + [guid]::NewGuid().ToString() + '.json')
        try {
            & .\out\UiSmoke.exe $tmp first
            if ($LASTEXITCODE) { throw 'First run failed.' }
            & .\out\UiSmoke.exe $tmp
            if ($LASTEXITCODE) { throw 'Tray startup failed.' }
        } finally {
            if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp }
        }
    }
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath out\SonarEQ.exe).Hash
    "$hash  SonarEQ.exe" | Set-Content -Encoding ASCII -LiteralPath out\SHA256SUMS.txt
    $dist = Join-Path $PSScriptRoot 'out\portable'
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    foreach ($file in @('out\SonarEQ.exe','out\SHA256SUMS.txt','LICENSE','QuickStart.txt','使用说明.txt')) {
        Copy-Item -LiteralPath $file -Destination $dist -Force
    }
    Write-Host "Built out\SonarEQ.exe  SHA256 $hash"
} finally { Pop-Location }
