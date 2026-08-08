$log = 'F:\SteamLibrary\steamapps\common\Casualties Unknown Demo\BepInEx\LogOutput.log'
if (-not (Test-Path $log)) { Write-Host "LOG NOT FOUND"; exit }
$tmp = [System.IO.Path]::GetTempFileName()
Copy-Item -LiteralPath $log -Destination $tmp -Force
$txt = [System.IO.File]::ReadAllText($tmp)
$lines = $txt -split "`n"
Write-Host "=== 所有 Aquapeps 行 ==="
$lines | Where-Object { $_ -match 'Aquapeps|aquapeps' } | ForEach-Object { Write-Host $_ }
Write-Host ""
Write-Host "=== EtgStimRegistry 注册完成行 ==="
$lines | Where-Object { $_ -match 'EtgStimRegistry' } | Select-Object -Last 10 | ForEach-Object { Write-Host $_ }
Write-Host ""
Write-Host "=== CUCoreLib 注册行 ==="
$lines | Where-Object { $_ -match 'CUCoreLib.*registered|CUCoreLib.*fallback|CUCoreLib.*Item' } | Select-Object -Last 10 | ForEach-Object { Write-Host $_ }
Remove-Item $tmp -Force
