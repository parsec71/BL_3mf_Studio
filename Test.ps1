param([Parameter(Mandatory)][string]$Python,[string]$Zig='zig')
$ErrorActionPreference='Stop'
$s=$PSScriptRoot
$d=[IO.Directory]::CreateDirectory((Join-Path $s ('tests-'+[guid]::NewGuid()))).FullName
$env:TEMP=$env:TMP=$env:TEST_INDEX=$d
$env:ZIG_LOCAL_CACHE_DIR="$d\zig"
$env:ZIG_GLOBAL_CACHE_DIR="$d\global"
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fx=Split-Path $csc
Copy-Item "$s\*.exe","$s\Native\*.exe","$s\Native\GCodeThumb.dll","$s\*.py" $d
Set-Location $d
New-Item -ItemType Directory Runs|Out-Null
& $Python -B fixtures.py
& $csc /nologo /out:IndexTest.exe "$s\IndexTest.cs"
.\IndexTest.exe
& $Zig cc -target x86_64-windows-gnu -O2 -s -fno-exceptions -fno-rtti -shared -DTEST_INDEX "$s\Native\handler.cpp" -o PrintProperty.dll -lbcrypt -luuid -lole32 -lshell32
$r=.\Probe.exe 600.3mf 60.3mf 5.3mf 99.3mf 0.3mf
$r
if($LASTEXITCODE -or $r -notcontains 'Sorted minutes: 5 60 600' -or !($r -match '^99\.3mf .*vt=0')){throw 'Index'}
$r=.\Test.exe sample.gcode empty.gcode
$r
if($LASTEXITCODE -or !($r -match '64x32') -or !($r -match 'empty.gcode .* empty')){throw 'Thumbnail'}
& $csc /nologo /out:GuiTest.exe "$s\GuiTest.cs"
foreach($lang in 'ru','en'){
 $lang|Set-Content language.txt
 .\GuiTest.exe
 if($LASTEXITCODE){throw 'UI'}
}
$Python|Set-Content python.txt -Encoding UTF8
& $Python -B -c "import test_core as t;t.make_3mf(t.Path('photo.3mf'));t.Path('example.png').write_bytes(t.png_bytes((0,124,170)))"
& $csc /nologo /out:PhotoTest.exe "/r:$fx\WPF\UIAutomationClient.dll" "/r:$fx\WPF\UIAutomationTypes.dll" "/r:$fx\WPF\WindowsBase.dll" "$s\PhotoTest.cs"
.\PhotoTest.exe
if($LASTEXITCODE){throw 'Photo'}
