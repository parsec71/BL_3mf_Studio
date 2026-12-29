# BL_3mf_Studio 2.5

[Русский](README.ru.md) · Windows x64 · .NET Framework 4.8 · release candidate

Manage existing 3MF libraries. Read plate estimates, calculate on a project copy, add a photo of the finished object, or open toolpaths in a separate viewer. No upload or printer commands.

[Download for Windows x64](https://github.com/parsec71/BL_3mf_Studio/releases/tag/v2.5) · [.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) · [MIT](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES)

## Find a print that fits your schedule

1. Download **portable** for a first run. Use **setup** for a per-user installation and optional Explorer components. Verify the ZIP against SHA256SUMS before extracting it.
2. Drop a test folder of existing exports. Compare individual plates and total estimates without slicing. For unsliced projects, select the matching printer and calculate on a copy.
3. With the optional Time DLL installed, read the files once in Studio. In Explorer choose Details, right-click the column header and select More → Print time and Print time source. Sort by duration to find short jobs. A blank value means unknown.
4. Add a finished photo to a copy for visual browsing. To inspect toolpaths, open a G-code file or choose a plate in a sliced package.

### Downloads by task

The base app needs the Windows runtime linked above. Reading sliced estimates needs no external slicer. Install only the tools you use.

* Project calculation — [OrcaSlicer 2.5.5](https://github.com/OrcaSlicer/OrcaSlicer/releases) — Anycubic Kobra S1 Max
* Layer preview — [PrusaSlicer 2.9.4](https://github.com/prusa3d/PrusaSlicer/releases/tag/version_2.9.4) · [G-code Viewer](https://help.prusa3d.com/article/prusaslicer-g-code-viewer_193152)
* Photo — [Python 3.12 x64](https://www.python.org/downloads/release/python-31210/) · [Pillow 11.3.0](https://pypi.org/project/Pillow/11.3.0/) · [PySide6 6.8.3](https://pypi.org/project/PySide6/6.8.3/)

For Photo, run beside the EXE and select .venv\Scripts\python.exe in Settings.

~~~powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
~~~

![Studio](ui-en.png)

### Getting started

Extract portable to a trusted writable folder and start BL_3mf_Studio.exe. No installation, indexing or automatic folder actions on first start. The language menu at bottom right saves language.txt on selection. Restart to apply. Russian is the default. System dialogs and external tool output can use other languages.

Drop files or folders. Include subfolders is optional. Read .gcode.3mf estimates directly from embedded G-code. A prediction by itself is insufficient. PT- denotes a slicer estimate, PT~ a compatibility estimate. Neither is measured elapsed time. Rounding is to the nearest minute, minimum one. Recalculate after editing. Close editors before renaming. Names can retain obsolete tags after external edits. Review collisions and stale results. Enable monitoring, automatic slicing and renaming only on dedicated trusted folders. Manual Calculate starts work immediately. Slicing can be expensive. The app checks presets and rejects post-processing. Approve any legacy correction on a copy only.

### Optional tools

Use Settings in the lower right or edit the files directly. Use trusted absolute paths in one-line UTF-8 files beside the EXE. Do not run as administrator. Keep this folder private. Runs and ViewerData can contain models, profiles and logs. Remove them after use with all processes closed.

* workdir.txt selects an existing writable work directory. Default is the application folder.
* orca.txt points to [orca-slicer.exe](https://github.com/OrcaSlicer/OrcaSlicer). The toolbar also allows session selection. printer.txt must match the embedded printer_model exactly. Default Anycubic Kobra S1 Max. Prior workflow validated with OrcaSlicer 2.5.5 on that model only. Other models are experimental. Selecting a name does not convert a preset.
* viewer.txt points to [prusa-gcodeviewer.exe 2.9.4](https://github.com/prusa3d/PrusaSlicer/releases/tag/version_2.9.4) in its complete distribution. Select a plate to launch the external viewer.
* Photo requires Python 3.12 x64 with requirements.txt. Run the first two build commands below beside the EXE or point python.txt to a prepared environment's python.exe. Use JPG or PNG. Default output is a copy. Overwriting requires confirmation and backup. A Windows thumbnail depends on the installed 3MF provider and its cache.

### Installation and removal

Extract the setup ZIP. Use ordinary x64 PowerShell from the extracted folder. Check release integrity before elevation. Each command is independent. Append -DryRun to check files and basic conflicts without changes. Use the same -Destination and -Language for removal. Omit -Destination for the per-user Programs folder.

~~~powershell
.\Setup.ps1 -Action Install -Language en
.\Setup.ps1 -Action Menu -Language en
.\Setup.ps1 -Action Time -Language en
.\Setup.ps1 -Action Thumbnail -Language en
~~~

Menu adds current-user .3mf and .gcode commands only. Time and Thumbnail each request UAC for their own x64 component under Program Files. Time adds numeric Print time and Print time source for indexed .3mf files including .gcode.3mf. Select these columns in Details. Thumbnail reads embedded PNG blocks in .gcode. Existing 3MF previews are left alone. Existing handlers or another Studio menu block installation. Keep 2.4 or remove conflicting components with their original installers before migration. No automatic migration of old index records.

Restart Studio after Time registration. Read or recalculate files to populate %LOCALAPPDATA%\BL_3mf_Studio\Index. A bounded ZIP header and directory fingerprint detects routine saves. This is a local cache, not full archive authentication. Missing entries, ZIP64 and oversized directories can appear blank. Explorer may cache results or run handlers under a different account.

To undo, close applications and use the same kit with actions RemoveThumbnail, RemoveTime, RemoveMenu, Remove for components actually installed. Configuration, work files and index are retained. If Explorer locks a DLL, retry after sign-out. Do not remove another application's keys. This candidate's system registration requires validation on a clean Windows machine.

### Build and tests

Use Windows x64, Python 3.12 and Zig with Windows GNU target support. From source run

~~~powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\Build.ps1 -Python "$PWD\.venv\Scripts\python.exe"
.\Native\Build.ps1 -Zig zig
.\Package.ps1 -Out "$PWD\out"
~~~

Build runs six synthetic archive tests. See Test.ps1 for isolated GUI and COM checks. External tools and Python runtimes are not bundled. MIT covers original owned code only. See THIRD_PARTY_NOTICES.
