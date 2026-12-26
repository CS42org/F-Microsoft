# Builds SysPilot.exe with the C# compiler that ships with Windows (.NET Framework 4.8).
# No SDK or installation needed.  Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Test] [-Out <path>]
param([switch]$Test, [string]$Out)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
if (-not $Out) { $Out = Join-Path $root 'SysPilot.exe' }
$tmp  = Join-Path ([IO.Path]::GetTempPath()) ('syspilot-build-' + [guid]::NewGuid())
New-Item -ItemType Directory -Force $tmp | Out-Null

# ---- icon ----
$ico = Join-Path $src 'app.ico'
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $sizes = 256, 64, 48, 32, 16
    $pngs = @()
    foreach ($s in $sizes) {
        $bmp = New-Object Drawing.Bitmap $s, $s
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
        $r = [single]($s * 0.22); $d = $r * 2
        $path = New-Object Drawing.Drawing2D.GraphicsPath
        $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($s - $d - 1, 0, $d, $d, 270, 90)
        $path.AddArc($s - $d - 1, $s - $d - 1, $d, $d, 0, 90); $path.AddArc(0, $s - $d - 1, $d, $d, 90, 90); $path.CloseFigure()
        $brush = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 0), (New-Object Drawing.Point $s, $s), ([Drawing.Color]::FromArgb(59, 130, 246)), ([Drawing.Color]::FromArgb(29, 78, 216))
        $g.FillPath($brush, $path)
        $fontName = if ((New-Object Drawing.Text.InstalledFontCollection).Families.Name -contains 'Segoe Fluent Icons') { 'Segoe Fluent Icons' } else { 'Segoe MDL2 Assets' }
        $font = New-Object Drawing.Font $fontName, ([single]($s * 0.52)), ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
        $fmt = New-Object Drawing.StringFormat; $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
        $g.DrawString([string][char]0xEA18, $font, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, ([single]($s * 0.03)), $s, $s), $fmt)
        $ms = New-Object IO.MemoryStream
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
        $pngs += , $ms.ToArray()
        $g.Dispose(); $bmp.Dispose()
    }
    $fs = [IO.File]::Create($ico); $bw = New-Object IO.BinaryWriter $fs
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
        $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $bw.Write($p) }
    $bw.Close()
}

# ---- manifest ----
$level = if ($Test) { 'asInvoker' } else { 'requireAdministrator' }
$manifest = Join-Path $tmp 'app.manifest'
(Get-Content (Join-Path $src 'app.manifest') -Raw).Replace('__LEVEL__', $level) | Set-Content $manifest -Encoding UTF8

# ---- compile ----
$defines = if ($Test) { '/define:SNAPSHOT' } else { '' }
$sources = Get-ChildItem $src -Filter *.cs | ForEach-Object { '"' + $_.FullName + '"' }
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/langversion:5', '/warn:3',
    "/out:`"$Out`"",
    "/win32manifest:`"$manifest`"",
    "/win32icon:`"$ico`"",
    "/lib:`"$wpf`"",
    "/resource:`"$(Join-Path $src 'MainWindow.xaml')`",SysPilot.MainWindow.xaml",
    '/r:PresentationFramework.dll', '/r:PresentationCore.dll', '/r:WindowsBase.dll', '/r:System.Xaml.dll',
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Xml.dll', '/r:System.Management.dll', '/r:System.Drawing.dll',
    '/r:System.ServiceProcess.dll', '/r:Microsoft.CSharp.dll'
)
if ($defines) { $cscArgs += $defines }
$cscArgs += $sources

$p = Start-Process -FilePath $csc -ArgumentList $cscArgs -NoNewWindow -Wait -PassThru -RedirectStandardOutput (Join-Path $tmp 'out.txt')
Get-Content (Join-Path $tmp 'out.txt')
Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
if ($p.ExitCode -ne 0) { Write-Host "BUILD FAILED" -ForegroundColor Red; exit 1 }
Write-Host ("Built " + $Out + "  (" + [math]::Round((Get-Item $Out).Length / 1KB) + " KB)") -ForegroundColor Green
