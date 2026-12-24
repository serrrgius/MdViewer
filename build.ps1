# Сборка MdViewer.exe встроенным в Windows компилятором C# (ничего ставить не нужно).
# Запуск: правый клик → «Выполнить с помощью PowerShell», или в консоли: .\build.ps1

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# ---------- Иконка (рисуется один раз) ----------
if (-not (Test-Path 'icon.ico')) {
    Add-Type -AssemblyName System.Drawing
    $sizes = 16, 24, 32, 48, 256
    $images = foreach ($size in $sizes) {
        $bmp = New-Object Drawing.Bitmap $size, $size
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $g.TextRenderingHint = 'AntiAliasGridFit'

        $r = [Math]::Max(3, $size * 0.22)
        $rect = New-Object Drawing.RectangleF 0, 0, ($size - 1), ($size - 1)
        $path = New-Object Drawing.Drawing2D.GraphicsPath
        $path.AddArc($rect.X, $rect.Y, $r, $r, 180, 90)
        $path.AddArc($rect.Right - $r, $rect.Y, $r, $r, 270, 90)
        $path.AddArc($rect.Right - $r, $rect.Bottom - $r, $r, $r, 0, 90)
        $path.AddArc($rect.X, $rect.Bottom - $r, $r, $r, 90, 90)
        $path.CloseFigure()
        $brush = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(59, 130, 246)), ([Drawing.Color]::FromArgb(29, 78, 186)), 90
        $g.FillPath($brush, $path)

        # «M↓» — классический значок Markdown
        $font = New-Object Drawing.Font 'Segoe UI', ($size * 0.42), ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
        $sf = New-Object Drawing.StringFormat
        $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
        $g.DrawString('M↓', $font, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, ($size * 0.02), $size, $size), $sf)
        $g.Dispose()

        $ms = New-Object IO.MemoryStream
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , @($size, $ms.ToArray())
    }

    # Формат ICO: заголовок + каталог + PNG-картинки подряд
    $out = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $out
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($img in $images) {
        $s = $img[0]; $data = $img[1]
        $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
        $offset += $data.Length
    }
    foreach ($img in $images) { $w.Write([byte[]]$img[1]) }
    [IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icon.ico'), $out.ToArray())
    Write-Host 'Иконка нарисована: icon.ico'
}

# ---------- Компиляция ----------
# Фоновые наблюдатели держат exe открытым — останавливаем их, иначе файл не перезаписать
Get-Process MdViewer -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq (Join-Path $PSScriptRoot 'MdViewer.exe') } |
    Stop-Process -Force
Start-Sleep -Milliseconds 300

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /optimize+ /codepage:65001 `
    /out:MdViewer.exe /win32icon:icon.ico `
    /resource:template.html,template.html `
    /reference:System.Windows.Forms.dll `
    MdViewer.cs
if ($LASTEXITCODE -ne 0) { throw 'Сборка не удалась' }
Write-Host 'Готово: MdViewer.exe' -ForegroundColor Green
