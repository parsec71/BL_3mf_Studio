param([string]$Python="python")
$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
& $Python -B -m unittest test_core
if($LASTEXITCODE -ne 0){throw "Tests failed"}
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /win32icon:Studio.ico /checked+ /r:System.IO.Compression.dll /r:System.Web.Extensions.dll /target:winexe /main:ProjectTime /platform:x64 /out:BL_3mf_Studio.exe AssemblyInfo.cs Settings.cs Projects.cs Exports.cs PhotoHost.cs Tools.cs PrintIndex.cs Viewer.cs Loc.cs
if($LASTEXITCODE -ne 0){throw "Build failed"}





& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /win32icon:Studio.ico OpenStudio.cs LocLite.cs
if($LASTEXITCODE -ne 0){throw "Launcher build failed"}

