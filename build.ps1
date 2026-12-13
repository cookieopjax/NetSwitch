param([string]$OutputPath = 'dist\NetSwitch-1.6.1.exe')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'Windows .NET Framework C# compiler not found.' }
New-Item -ItemType Directory -Force -Path dist | Out-Null
Add-Type -AssemblyName System.Drawing
$frames = @()
foreach ($size in @(16,32,48,64,128)) {
    $bmp = New-Object System.Drawing.Bitmap($size,$size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform([float]($size/64.0),[float]($size/64.0))
    $blue = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(22,102,200))
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillEllipse($blue,1,1,62,62)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White,5.5)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($pen,15,23,47,23)
    $g.DrawLine($pen,39,15,47,23)
    $g.DrawLine($pen,39,31,47,23)
    $g.DrawLine($pen,49,41,17,41)
    $g.DrawLine($pen,25,33,17,41)
    $g.DrawLine($pen,25,49,17,41)
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png)
    $frames += ,@($size,$ms.ToArray())
    $ms.Dispose(); $pen.Dispose(); $blue.Dispose(); $white.Dispose(); $g.Dispose(); $bmp.Dispose()
}
$stream = [System.IO.File]::Create((Join-Path $PSScriptRoot 'src\NetSwitch.ico'))
$writer = New-Object System.IO.BinaryWriter($stream)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $writer.Write([byte]$f[0]); $writer.Write([byte]$f[0]); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$f[1].Length); $writer.Write([uint32]$offset)
    $offset += $f[1].Length
}
foreach ($f in $frames) { $writer.Write([byte[]]$f[1]) }
$writer.Dispose()
$sources = @(Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName)
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xml.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll')
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$OutputPath" /win32manifest:src/app.manifest /win32icon:src/NetSwitch.ico $refs $sources
if ($LASTEXITCODE -ne 0) { throw 'App build failed.' }
& $csc /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /main:Tests /out:tests/NetSwitch.Tests.exe /win32icon:src/NetSwitch.ico $refs $sources (Join-Path $PSScriptRoot 'tests\Tests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
& 'tests\NetSwitch.Tests.exe'
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
