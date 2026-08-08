Add-Type -AssemblyName System.Drawing
foreach ($f in @('ai2.png','h2o2.png','multivitamin.png')) {
    $p = "g:\modmake\TKF_medical\CUTarkovMedicalMod\Framework\Assets\$f"
    $bmp = [System.Drawing.Bitmap]::FromFile($p)
    $minX = $bmp.Width; $minY = $bmp.Height; $maxX = 0; $maxY = 0
    for ($x=0; $x -lt $bmp.Width; $x++) {
        for ($y=0; $y -lt $bmp.Height; $y++) {
            $px = $bmp.GetPixel($x,$y)
            if ($px.A -gt 10) {
                if ($x -lt $minX) { $minX = $x }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    $cw = $maxX - $minX + 1
    $ch = $maxY - $minY + 1
    $padPct = [math]::Round((1 - ($cw*$ch)/($bmp.Width*$bmp.Height)) * 100)
    Write-Host "$f : img=$($bmp.Width)x$($bmp.Height)  content=${cw}x${ch}  range=($minX,$minY)-($maxX,$maxY)  padding=${padPct}%"
    $bmp.Dispose()
}
