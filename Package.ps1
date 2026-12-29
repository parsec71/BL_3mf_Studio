param([string]$Out)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if(!$Out -or (Test-Path -LiteralPath $Out)){throw 'Specify a new output folder'}
$dir=[IO.Directory]::CreateDirectory($Out).FullName
$kit="$dir\Setup"
$app=[IO.Directory]::CreateDirectory("$kit\App").FullName
$files='BL_3mf_Studio.exe','OpenStudio.exe','bridge.py','bridge_en.py','photo_start.py','qt_gui.py','qt_gui_en.py','three_mf_thumbnail.py','three_mf_thumbnail_en.py','requirements.txt','LICENSE','THIRD_PARTY_NOTICES','README.md','README.ru.md','Menu.ps1','ui-en.png','ui-ru.png'
foreach($file in $files){Copy-Item -LiteralPath "$PSScriptRoot\$file" -Destination $app}
'BL_3mf_Studio-2.5'|Set-Content "$app\index.optin" -Encoding ASCII
$hashes=[ordered]@{}
Get-ChildItem $app -File|ForEach-Object {$hashes[$_.Name]=(Get-FileHash -LiteralPath $_.FullName).Hash}
Copy-Item Native\Shell-ru.dll,Native\Shell-en.dll,README.md,README.ru.md $kit
$script=(Get-Content Setup.ps1.in -Raw).Replace('@MANIFEST@',($hashes|ConvertTo-Json -Compress)).Replace('@RU@',(Get-FileHash "$kit\Shell-ru.dll").Hash).Replace('@EN@',(Get-FileHash "$kit\Shell-en.dll").Hash)
[IO.File]::WriteAllText("$kit\Setup.ps1",$script,[Text.Encoding]::UTF8)
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app,"$dir\BL_3mf_Studio-2.5-win-x64-portable.zip")
[IO.Compression.ZipFile]::CreateFromDirectory($kit,"$dir\BL_3mf_Studio-2.5-win-x64-setup.zip")
Get-FileHash "$dir\*.zip"|ForEach-Object {$_.Hash+'  '+[IO.Path]::GetFileName($_.Path)}|Set-Content "$dir\SHA256SUMS" -Encoding ASCII
