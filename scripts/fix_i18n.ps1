# 修复 i18n 与实际数值不一致的条目
$zh = 'g:\modmake\TKF_medical\CUTarkovMedicalMod\Lang\zh_CN.json'
$en = 'g:\modmake\TKF_medical\CUTarkovMedicalMod\Lang\EN.json'

function FixFile($path, $pairs) {
    $txt = [System.IO.File]::ReadAllText($path)
    foreach ($pair in $pairs) {
        $old = $pair[0]; $new = $pair[1]
        if ($txt.Contains($old)) {
            $txt = $txt.Replace($old, $new)
            Write-Host "OK   [$old] -> [$new]"
        } else {
            Write-Host "MISS [$old]"
        }
    }
    [System.IO.File]::WriteAllText($path, $txt, [System.Text.UTF8Encoding]::new($false))
}

Write-Host "=== zh_CN.json ==="
FixFile $zh @(
    # 1. mule.neg.0 每秒肌肉-0.2 -> -0.1
    ,@('每秒肌肉-0.2', '每秒肌肉-0.1')
    # 2. afak.desc 5s消毒 -> 60s消毒
    ,@('5s消毒和中量阿片影响', '60s消毒和中量阿片影响')
    # 3. ifak.desc 5s消毒 -> 40s消毒
    ,@('5s消毒和微量阿片影响', '40s消毒和微量阿片影响')
    # 4. salewa.desc 3s消毒 -> 30s消毒
    ,@('中幅止血，3s消毒', '中幅止血，30s消毒')
    # 5. libatine.desc 6分钟左右 -> 5分钟
    ,@('服用6分钟左右过后概率呕吐', '服用5分钟左右过后概率呕吐')
    # 6. pnb.neg.0 每秒-0.3饱食/水分 -> 力量经验-200永久
    ,@('"pnb.neg.0": "每秒-0.3饱食/水分"', '"pnb.neg.0": "力量经验-200永久"')
    # 7. blueblood.desc 添加前30秒肌肉+0.25
    ,@('立即辐射-10gy。</color>', '立即辐射-10gy；前30秒每秒肌肉健康+0.25。</color>')
)

Write-Host "=== EN.json ==="
FixFile $en @(
    # 5. libatine.desc 6 min -> 5 min
    ,@('chance of vomiting after about 6 min', 'chance of vomiting after about 5 min')
    # 6. pnb.neg.0
    ,@('"pnb.neg.0": "-0.3 hunger/hydration/sec"', '"pnb.neg.0": "Strength exp -200 permanent"')
)

Write-Host "Done"
