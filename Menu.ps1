param([switch]$DryRun,[switch]$Remove,[ValidateSet('ru','en')][string]$Language)
$ErrorActionPreference='Stop'
if(!$Language){
 $Language='ru'
 if((Test-Path -LiteralPath "$PSScriptRoot\language.txt") -and (Get-Content -LiteralPath "$PSScriptRoot\language.txt" -Raw).Trim() -eq 'en'){$Language='en'}
}
$en=$Language -eq 'en'
$cu=[Microsoft.Win32.Registry]::CurrentUser
$base='Software\Classes\SystemFileAssociations\'
$icon='"'+$PSScriptRoot+'\BL_3mf_Studio.exe",0'
$cmd='"'+$PSScriptRoot+'\OpenStudio.exe" "%1"'
$labels=@{'.3mf'=@('Открыть в BL_3mf_Studio','Open in BL_3mf_Studio');'.gcode'=@('Просмотреть G-code','View G-code')}
$keys=@{'.3mf'='Paula3MFStudio';'.gcode'='PaulaGCodeView'}
function FailMenu($ru,$eng){if($en){throw $eng};throw $ru}
if(!$Remove -and (!(Test-Path -LiteralPath "$PSScriptRoot\OpenStudio.exe") -or !(Test-Path -LiteralPath "$PSScriptRoot\BL_3mf_Studio.exe"))){FailMenu 'Сначала соберите Studio.' 'Build Studio first.'}
foreach($ext in $keys.Keys){
 $path=$base+$ext+'\shell\'+$keys[$ext]
 $k=$cu.OpenSubKey($path)
 if([Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($path)){FailMenu 'Конфликт системной команды.' 'Machine-wide command conflict.'}
 if(!$k){continue}
 $c=$k.OpenSubKey('command')
 try{
 if(!$c -or $c.ValueCount -ne 1 -or $c.SubKeyCount -or $k.ValueCount -ne 3 -or $k.SubKeyCount -ne 1 -or $labels[$ext] -notcontains $k.GetValue('MUIVerb') -or $k.GetValue('MultiSelectModel') -ne 'Player' -or $k.GetValue('Icon') -ne $icon -or $c.GetValue('') -ne $cmd){FailMenu 'Пункт уже принадлежит другой установке. Изменения отменены.' 'Another installation owns this command. No changes made.'}
 }finally{if($c){$c.Close()};$k.Close()}
}
if($DryRun){return}
foreach($ext in $keys.Keys){
 $path=$base+$ext+'\shell\'+$keys[$ext]
 if($Remove){if($cu.OpenSubKey($path)){$cu.DeleteSubKey("$path\command");$cu.DeleteSubKey($path)};continue}
 $k=$cu.CreateSubKey($path)
 try{$k.SetValue('MUIVerb',$labels[$ext][[int]$en]);$k.SetValue('Icon',$icon);$k.SetValue('MultiSelectModel','Player');$c=$k.CreateSubKey('command');$c.SetValue('',$cmd);$c.Close()}finally{$k.Close()}
}
if($en){'Explorer commands updated.'}else{'Команды Проводника обновлены.'}

