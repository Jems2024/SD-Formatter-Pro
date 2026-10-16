Add-Type -AssemblyName System.Drawing

function Generate-SdCardIcon {
    param (
        [string]$Path
    )

    $sz = 64
    $bmp = New-Object System.Drawing.Bitmap $sz, $sz, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

    $scale = $sz / 64.0

    # Draw rounded background square (Royal Blue)
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Rectangle 0, 0, $sz, $sz),
        [System.Drawing.Color]::FromArgb(37, 99, 235),
        [System.Drawing.Color]::FromArgb(29, 78, 216),
        [System.Drawing.Drawing2D.LinearGradientMode]::ForwardDiagonal
    )

    $radius = 12 * $scale
    $gPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $gPath.AddArc(0, 0, $radius*2, $radius*2, 180, 90)
    $gPath.AddArc($sz - $radius*2, 0, $radius*2, $radius*2, 270, 90)
    $gPath.AddArc($sz - $radius*2, $sz - $radius*2, $radius*2, $radius*2, 0, 90)
    $gPath.AddArc(0, $sz - $radius*2, $radius*2, $radius*2, 90, 90)
    $gPath.CloseFigure()
    $g.FillPath($bgBrush, $gPath)

    # White SD card silhouette
    $cardPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $x1 = 14 * $scale
    $y1 = 8 * $scale
    $w = 36 * $scale
    $h = 48 * $scale
    $notch = 8 * $scale

    $cardPath.AddLine($x1, $y1 + 4*$scale, $x1, $y1 + $h - 4*$scale)
    $cardPath.AddArc($x1, $y1 + $h - 8*$scale, 8*$scale, 8*$scale, 90, 90)
    $cardPath.AddLine($x1 + 4*$scale, $y1 + $h, $x1 + $w - 4*$scale, $y1 + $h)
    $cardPath.AddArc($x1 + $w - 8*$scale, $y1 + $h - 8*$scale, 8*$scale, 8*$scale, 0, 90)
    $cardPath.AddLine($x1 + $w, $y1 + $h - 4*$scale, $x1 + $w, $y1 + $notch)
    $cardPath.AddLine($x1 + $w, $y1 + $notch, $x1 + $w - $notch, $y1)
    $cardPath.AddLine($x1 + $w - $notch, $y1, $x1 + 4*$scale, $y1)
    $cardPath.AddArc($x1, $y1, 8*$scale, 8*$scale, 180, 90)
    $cardPath.CloseFigure()

    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillPath($whiteBrush, $cardPath)

    # Gold Contact Pins
    $goldBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 158, 11))
    for ($i = 0; $i -lt 3; $i++) {
        $px = ($x1 + 6*$scale) + ($i * 5*$scale)
        $py = $y1 + 3*$scale
        $g.FillRectangle($goldBrush, [float]$px, [float]$py, [float](3*$scale), [float](8*$scale))
    }

    # Inner Navy SD Badge
    $navyBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(15, 23, 42))
    $g.FillRectangle($navyBrush, [float]($x1 + 4*$scale), [float]($y1 + 18*$scale), [float]($w - 8*$scale), [float](22*$scale))

    # "SD" Text
    $font = New-Object System.Drawing.Font("Segoe UI", [float](10 * $scale), [System.Drawing.FontStyle]::Bold)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
    $textRect = New-Object System.Drawing.RectangleF([float]($x1 + 4*$scale), [float]($y1 + 18*$scale), [float]($w - 8*$scale), [float](22*$scale))
    $g.DrawString("SD", $font, $whiteBrush, $textRect, $sf)

    # Convert to Win32 HIcon and save standard Icon stream
    $hIcon = $bmp.GetHicon()
    $icon = [System.Drawing.Icon]::FromHandle($hIcon)
    $fs = [System.IO.File]::Create($Path)
    $icon.Save($fs)
    $fs.Close()

    $icon.Dispose()
    $bmp.Dispose()
    $g.Dispose()
}

New-Item -ItemType Directory -Force -Path "src\SDFormatterPro\Assets", "installer\Assets" | Out-Null
Generate-SdCardIcon -Path "src\SDFormatterPro\Assets\app.ico"
Copy-Item "src\SDFormatterPro\Assets\app.ico" "installer\Assets\app.ico" -Force
Write-Host "Standard Win32 app.ico generated."
