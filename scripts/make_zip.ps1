$src = "F:\SteamLibrary\steamapps\common\Casualties Unknown Demo\BepInEx\plugins\CUTarkovMedicalMod"
$staging = "g:\modmake\TKF_medical\Release\.staging"
$zipPath = "g:\modmake\TKF_medical\Release\CUTarkovMedicalMod_v0.4.5.zip"

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging -Force | Out-Null

Copy-Item "$src\CUTarkovMedicalMod.dll" $staging
Copy-Item "$src\Framework" $staging -Recurse
Copy-Item "$src\Lang" $staging -Recurse

Get-ChildItem $staging -Recurse -Include "*.pdb","*.xml" | Remove-Item -Force

if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path "$staging\*" -DestinationPath $zipPath -CompressionLevel Optimal

Remove-Item $staging -Recurse -Force

$size = (Get-Item $zipPath).Length / 1MB
Write-Host "Created: $zipPath ($([math]::Round($size, 2)) MB)"
