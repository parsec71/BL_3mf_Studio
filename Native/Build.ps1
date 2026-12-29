param([string]$Zig="zig")
Set-Location $PSScriptRoot
function CompileNative { & $Zig cc -target x86_64-windows-gnu -O2 -s -fno-exceptions -fno-rtti -Wno-dll-attribute-on-redeclaration @args
if($LASTEXITCODE){throw 'Native build failed'}}
CompileNative -shared handler.cpp -o PrintProperty.dll -lbcrypt -luuid -lole32 -lshell32
CompileNative -shared Provider.cpp -o GCodeThumb.dll -lgdi32 -lwindowscodecs -lshlwapi -lcrypt32 -luuid -lole32
CompileNative -municode probe.cpp -o Probe.exe -lshlwapi -luuid -lole32 -lpropsys
CompileNative -municode Test.cpp -o Test.exe -lgdi32 -lshlwapi -luuid -lole32
$ErrorActionPreference='Stop'
foreach($lang in 'ru','en'){
 $xml=if($lang -eq 'ru'){'Print.propdesc'}else{'English.propdesc'}
 foreach($file in 'Time','Thumb'){
 $body=(Get-Content "$file.cs.in" -Raw).Replace('@TIME@',(Get-FileHash PrintProperty.dll).Hash).Replace('@XML@',(Get-FileHash $xml).Hash).Replace('@THUMB@',(Get-FileHash GCodeThumb.dll).Hash)
 $body|Set-Content "$file.g.cs" -Encoding UTF8
 }
 & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:library /out:Shell-$lang.dll /resource:PrintProperty.dll,PrintProperty.dll /resource:GCodeThumb.dll,GCodeThumb.dll "/resource:$xml,Print.propdesc" Time.g.cs Thumb.g.cs
 if($LASTEXITCODE){throw "Installer failed"}
 $a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$PSScriptRoot\Shell-$lang.dll"))
 foreach($t in 'PaulaSetup','GSetup'){$a.GetType($t).GetMethod('Verify').Invoke($null,@())}
}
