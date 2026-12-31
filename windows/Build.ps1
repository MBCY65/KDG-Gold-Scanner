# Сборка KDG Gold Scanner компилятором, который уже есть в Windows 10 (.NET Framework 4.8). Ничего скачивать не нужно.
#   .\Build.ps1          собрать в dist\KDG_Gold_Scanner.exe
#   .\Build.ps1 -Sign    собрать и подписать подписью Microsoft на имя KDG (нужен вход в Azure)
#   -KeepLogin           не выходить из Azure после подписи (только на время серии сборок)
param([switch]$Sign, [switch]$KeepLogin)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot; $docs = if (Test-Path "$root\LICENSE") { $root } else { Split-Path $root }   # в репозитории лицензия лежит уровнем выше
$src = "$root\src"; $obj = "$root\obj"; $dist = "$root\dist"
$az = "$env:ProgramFiles\Microsoft SDKs\Azure\CLI2\wbin"
try {
New-Item -ItemType Directory -Force $obj, $dist | Out-Null

# база производителей -> сжатый ресурс
$in = [IO.File]::ReadAllBytes("$src\oui.txt")
$fs = [IO.File]::Create("$obj\oui.gz"); $gz = New-Object IO.Compression.GZipStream $fs, ([IO.Compression.CompressionLevel]::Optimal)
$gz.Write($in, 0, $in.Length); $gz.Dispose(); $fs.Dispose()
# открытые базы признаков (собирает tools\make_library.py)
$in = [IO.File]::ReadAllBytes("$src\library.txt")
$fs = [IO.File]::Create("$obj\library.gz"); $gz = New-Object IO.Compression.GZipStream $fs, ([IO.Compression.CompressionLevel]::Optimal)
$gz.Write($in, 0, $in.Length); $gz.Dispose(); $fs.Dispose()

# значок: три узла сети (PNG внутри ICO)
Add-Type -AssemblyName System.Drawing
$pngs = foreach ($n in 16, 20, 24, 32, 40, 48, 64, 256) {
  $b = New-Object Drawing.Bitmap $n, $n; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.ScaleTransform($n / 32, $n / 32)
  $pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(165, 165, 165)), 3
  $at = (16, 7.2), (24.8, 24.4), (7.2, 24.4); $r = 6; $ring = 7; $rgb = (226, 46, 44), (232, 164, 0), (22, 158, 64)   # по яркости на глаз близки: ярко-жёлтый казался больше и ниже зелёного
  # мелкие размеры (заголовок окна, панель задач): кружки точно по пикселям и без ободка, иначе жёлтый кажется больше и ниже зелёного
  if ($n -le 24) { $u = 32 / $n; $at = @(foreach ($q in $at) { , @(([Math]::Round($q[0] / $u) * $u), ([Math]::Round($q[1] / $u) * $u)) }); if ($n -eq 16) { $at = (16, 6), (26, 24), (6, 24) }; $r = [Math]::Floor(6 / $u + 0.5) * $u; $ring = 0; $rgb = (240, 66, 62), (236, 168, 0), (40, 185, 80); $pen.Color = [Drawing.Color]::FromArgb(200, 200, 200) }
  foreach ($q in (0, 2), (0, 1), (2, 1)) { $g.DrawLine($pen, [single]$at[$q[0]][0], [single]$at[$q[0]][1], [single]$at[$q[1]][0], [single]$at[$q[1]][1]) }
  # как светофор: по часовой стрелке красный, жёлтый, зелёный; белый ободок отделяет их от синего заголовка и тёмной панели задач
  foreach ($i in 0, 1, 2) {
    $c = $at[$i]; if ($ring) { $g.FillEllipse([Drawing.Brushes]::White, [single]($c[0] - $ring), [single]($c[1] - $ring), [single](2 * $ring), [single](2 * $ring)) }
    $fill = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb($rgb[$i][0], $rgb[$i][1], $rgb[$i][2])); $g.FillEllipse($fill, [single]($c[0] - $r), [single]($c[1] - $r), [single](2 * $r), [single](2 * $r)); $fill.Dispose()
  }
  $g.Dispose(); $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , @($n, $ms.ToArray())
}
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$obj\app.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count); $off = 6 + 16 * $pngs.Count
foreach ($p in $pngs) { $s = [byte]($p[0] % 256); $w.Write($s); $w.Write($s); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$p[1].Length); $w.Write([uint32]$off); $off += $p[1].Length }
foreach ($p in $pngs) { $w.Write([byte[]]$p[1]) }
$w.Dispose()

# Переводы: lang\lang.XX.txt -> сжатые ресурсы lang.XX.gz
$langs = @(); foreach ($f in Get-ChildItem "$root\lang" -Filter 'lang.*.txt' -ErrorAction SilentlyContinue) {
  $code = $f.BaseName.Substring(5); $gz = "$obj\lang.$code.gz"; $bytes = [IO.File]::ReadAllBytes($f.FullName)
  # Проверка файла: в паре совпадают места подстановки, у слова по числу столько форм, сколько нужно языку, в переводе нет кириллицы
  $forms = @{ ru = 3; pl = 3; tr = 1; hy = 1; zh = 1; tw = 1 }; $need = if ($forms.ContainsKey($code)) { $forms[$code] } else { 2 }; $bad = @()
  $blocks = ([IO.File]::ReadAllText($f.FullName) -replace "`r", '') -split "`n`n"
  foreach ($bl in $blocks) { $l = @($bl.Split("`n") | Where-Object { $_ -ne '' -and -not $_.StartsWith('#') }); if ($l.Count -lt 2) { continue }
    $k = @([regex]::Matches($l[0], '\{[#%]?(\d)\}') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique) -join ','
    $v = @([regex]::Matches($l[1], '\{(\d)(?:\|[^{}]*)?\}') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique) -join ','
    if ($k -ne $v) { $bad += "места {$k} / {$v}: $($l[0])" }
    foreach ($m in [regex]::Matches($l[1], '\{\d\|([^{}]*)\}')) { if ($m.Groups[1].Value.Split('|').Count -lt $need) { $bad += "мало форм: $($l[1])" } }
    if ($code -ne 'ru' -and $l[1] -match '[А-Яа-яЁё]') { $bad += "кириллица: $($l[1])" } }
  if ($bad.Count) { throw "lang.$code.txt:`n" + (($bad | Select-Object -First 20) -join "`n") }
  $fs = [IO.File]::Create($gz); $z = New-Object IO.Compression.GZipStream($fs, [IO.Compression.CompressionLevel]::Optimal); $z.Write($bytes, 0, $bytes.Length); $z.Dispose(); $fs.Dispose()
  $langs += "/resource:$gz,lang.$code.gz" }

$exe = "$dist\KDG_Gold_Scanner.exe"
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /warn:4 `
  "/out:$exe" "/win32icon:$obj\app.ico" "/resource:$obj\app.ico,app.ico" "/resource:$src\yes.png,yes.png" "/resource:$src\no.png,no.png" "/win32manifest:$src\app.manifest" "/resource:$obj\oui.gz,oui.gz" "/resource:$obj\library.gz,library.gz" "/resource:$docs\LICENSE,LICENSE" "/resource:$docs\NOTICE,NOTICE" "/resource:$docs\THIRD-PARTY-NOTICES.txt,THIRD-PARTY-NOTICES.txt" `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Management.dll /r:System.Security.dll /r:Microsoft.CSharp.dll `
  "/r:$env:windir\System32\WinMetadata\Windows.Devices.winmd" "/r:$env:windir\System32\WinMetadata\Windows.Foundation.winmd" "/r:$env:windir\System32\WinMetadata\Windows.Storage.winmd" "/r:$env:windir\System32\WinMetadata\Windows.Media.winmd" "/r:$env:windir\System32\WinMetadata\Windows.Graphics.winmd" "/r:$env:windir\System32\WinMetadata\Windows.Globalization.winmd" "/r:$env:windir\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll" `
  /r:System.Runtime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll `
  $langs "$src\Lang.cs" "$src\Core.cs" "$src\Inventory.cs" "$src\WakeCheck.cs" "$src\Local*.cs" "$src\Routes.cs" "$src\SubnetsForm.cs" "$src\Library.cs" "$src\People.cs" "$src\Answers.cs" "$src\Methods.cs" "$src\Printers.cs" "$src\Updates.cs" "$src\Near.cs" "$src\Flag.cs" "$src\Deep.cs" "$src\Dhcp.cs" "$src\Theme.cs" "$src\Frame.cs" "$src\Tabs.cs" "$src\Air.cs" "$src\Bluetooth.cs" "$src\AppleModel.cs" "$src\Usb.cs" "$src\Receivers.cs" "$src\Story.cs" "$src\Card.cs" "$src\Answer.cs" "$src\AnswerForm.cs" "$src\Photo.cs" "$src\PhotoRead.cs" "$src\PhotoForm.cs" "$src\Watch.cs" "$src\ReportPdf.cs" "$src\WatchForm.cs" "$src\PowerLogin.cs" "$src\UpdateBar.cs" "$src\Medals.cs" "$src\Share.cs" "$src\Unsent.cs" "$src\Offer.cs" "$src\OfferForm.cs" "$src\ShareForm.cs" "$src\Feedback.cs" "$src\Scanner.cs" "$src\Setup.cs" "$src\Compare.cs" "$src\Baseline.cs" "$src\Register.cs" "$src\RegisterPdf.cs" "$src\RegisterDesk.cs" "$src\RegisterForm.cs" "$src\IpPlan.cs" "$src\IpPlanForm.cs" "$src\CompareForm.cs" "$src\Map.cs" "$src\MapForm.cs" "$src\Why*.cs" "$src\Quality*.cs" "$src\Security.cs" "$src\Igd.cs" "$src\SecurityForm.cs" "$src\Advice.cs" "$src\AdviceForm.cs" "$src\Hints.cs" "$src\Snmp.cs" "$src\SwitchForm.cs" "$src\SwitchPorts.cs" "$src\Pace.cs" "$src\Speedo.cs" "$src\Hold.cs" "$src\SpeedWhy.cs" "$src\MainForm.cs" "$src\DeviceArt.cs" "$src\VmHere.cs" "$src\Mcp*.cs"
if ($LASTEXITCODE) { throw "Ошибка компиляции ($LASTEXITCODE)" }

if ($Sign) {
  # Подпись Microsoft (Azure Artifact Signing). Ключ хранит Microsoft, на этом ПК его нет. Вход: az login --tenant supportkdggold.onmicrosoft.com
  $st = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
  $dlib = "$env:LOCALAPPDATA\Microsoft\MicrosoftArtifactSigningClientTools\Azure.CodeSigning.Dlib.dll"; $az = "$env:ProgramFiles\Microsoft SDKs\Azure\CLI2\wbin"
  if (-not $st -or -not (Test-Path $dlib) -or -not (Test-Path "$az\az.cmd")) { throw 'Нет программ для подписи: winget install Microsoft.Azure.ArtifactSigningClientTools и Microsoft.AzureCLI' }
  $q = Get-AuthenticodeSignature $st.FullName; if ($q.Status -ne 'Valid' -or $q.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') { throw "signtool не от Microsoft: $($st.FullName)" }
  # Сам Dlib Microsoft не подписывает, подписан его установщик. Поэтому хеш файла из проверенного установщика 1.0.0; после обновления программы сверить и заменить
  if ((Get-FileHash $dlib).Hash -ne '8EBDE9E4EC117C6F984B10E0FBCD00FDF28505A5C0D86E68FA41FF26E01EB753') { throw "Файл для подписи изменился: $dlib" }
  $env:Path = "$az;$env:Path"      # первым, чтобы не взялся чужой az; помощник подписи берёт вход у Azure CLI
  & $st.FullName sign /v /fd SHA256 /tr http://timestamp.acs.microsoft.com /td SHA256 /dlib $dlib /dmdf "$root\signing.json" $exe | Out-Host
  $code = $LASTEXITCODE
  if ($code) { throw "Не подписано ($code). Если просит вход: az login --tenant supportkdggold.onmicrosoft.com" }
  & $st.FullName verify /pa $exe | Out-Host; if ($LASTEXITCODE) { throw 'Подпись не прошла проверку' }
  $r = Get-AuthenticodeSignature $exe
  if ($r.Status -ne 'Valid' -or $r.SignerCertificate.Subject -notmatch 'O=KDG GOLD & SILVER COIN PARTNERS LTD' -or -not $r.TimeStamperCertificate) { throw "Подпись не наша или без отметки времени: $($r.Status) $($r.SignerCertificate.Subject)" }
}
Get-Item $exe | Select-Object FullName, Length, LastWriteTime
(Get-FileHash $exe).Hash
} finally {
  # Вход в Azure и есть ключ подписи: закрываем его всегда, даже если сборка упала
  if ($Sign -and -not $KeepLogin -and (Test-Path "$az\az.cmd")) { $ErrorActionPreference = 'Continue'; & "$az\az.cmd" logout 2>&1 | Out-Null; & "$az\az.cmd" account clear 2>&1 | Out-Null; $null = & "$az\az.cmd" account show 2>&1; "Вход в Azure закрыт: $($LASTEXITCODE -ne 0)" | Out-Host }
}
