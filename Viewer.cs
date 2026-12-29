using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
partial class ProjectTime {
 readonly TabPage preview=new TabPage(Loc.T("  Просмотр G-code  ","  G-code viewer  "));
 readonly ListView pathsView=new ListView{Dock=DockStyle.Fill,FullRowSelect=true,HideSelection=false,View=View.Details,MultiSelect=false};
 readonly Button launch=new Button{Text=Loc.T("Просмотреть G-code","View G-code"),AutoSize=true,Enabled=false,Padding=new Padding(5,1,5,1)};
 readonly Label statusView=new Label{Dock=DockStyle.Bottom,Height=55,Padding=new Padding(8),Text=Loc.T("Выберите G-code или пакет 3MF. Для каждой пластины появится отдельная строка.","Select G-code or a 3MF package. Each plate appears on its own row.")};
 class Plate {public string file,entry,stamp; public long length;}
 static bool Raw(string path){return path.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase);}
 static string Mark(FileStream f){return f.Length+"|"+File.GetLastWriteTimeUtc(f.Name).Ticks;}
 static List<Plate> Contents(string path){
 if(!TreeScan.Safe(path))throw new IOException(Loc.T("Недоступный путь","Path unavailable"));
 var rows=new List<Plate>();
 using(var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
 string stamp=Mark(f);
 if(Raw(path)){if(f.Length>0)rows.Add(new Plate{file=path,stamp=stamp,length=f.Length});}
 else using(var zip=new ZipArchive(f,ZipArchiveMode.Read)){
 var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 foreach(var e in zip.Entries){
 if(!Regex.IsMatch(e.FullName,@"^Metadata/plate_[0-9]{1,6}\.gcode\z",RegexOptions.IgnoreCase))continue;
 if(!seen.Add(e.FullName)||seen.Count>256)throw new InvalidDataException(Loc.T("Повтор или слишком много пластин","Duplicate or excessive plates"));
 if(e.Length>0)rows.Add(new Plate{file=path,entry=e.FullName,stamp=stamp,length=e.Length});}
 }}
 return rows;}
 void ShowFiles(TabControl tabs,string[] files,bool immediate){
 tabs.SelectedTab=preview;pathsView.Items.Clear();int bad=0;string reason="";
 foreach(string file in files.Distinct(StringComparer.OrdinalIgnoreCase)){
 try{
 var rows=Contents(Path.GetFullPath(file));
 if(rows.Count==0)throw new InvalidDataException(Loc.T("Нет готового G-code. Сначала экспортируйте нарезку.","No ready G-code. Export a sliced file first."));
 foreach(var plate in rows)pathsView.Items.Add(new ListViewItem(new[]{plate.entry==null?"G-code":Path.GetFileNameWithoutExtension(plate.entry).Replace("plate_",Loc.T("Пластина ","Plate ")),String.Format(Loc.T("{0:N1} МБ","{0:N1} MB"),plate.length/1048576.0),plate.file}){Tag=plate});
 }catch(Exception e){bad++;reason=Path.GetFileName(file)+" — "+e.Message;}
 }
 int n=pathsView.Items.Count;
 if(n==1)pathsView.Items[0].Selected=true;
 launch.Enabled=n==1;
 statusView.Text=(n>1?Loc.T("Выберите одну пластину и нажмите «Просмотреть G-code».","Select one plate and click View G-code."):n==1?Loc.T("Готово к просмотру.","Ready to view."):"")+"  "+(bad>0?Loc.T("Пропущено ","Skipped ")+bad+". "+reason:"");
 if(immediate&&n==1&&bad==0)ViewPlate();
 }
 bool opening;
 async void ViewPlate(){
 if(opening||pathsView.SelectedItems.Count!=1)return;
 var plate=(Plate)pathsView.SelectedItems[0].Tag;
 opening=true;launch.Enabled=false;statusView.Text=Loc.T("Подготовка просмотра…","Preparing viewer…");
 try{
 await Task.Run(()=>StartViewer(plate));
 statusView.Text=Loc.T("Передано в отдельное окно PrusaSlicer G-code Viewer. Слои — справа, ход печати — внизу.","Opened in a separate PrusaSlicer G-code Viewer window. Layers on the right, progress below.");
 }catch(Exception ex){statusView.Text=ex.Message;}
 finally{opening=false;launch.Enabled=pathsView.SelectedItems.Count==1;}
 }
 static void StartViewer(Plate p){
 string home=AppDomain.CurrentDomain.BaseDirectory;
 string exe=Loc.Setting("viewer",Path.Combine(home,@"Viewer\PrusaSlicer-2.9.4\prusa-gcodeviewer.exe"));
 if(!Path.IsPathRooted(exe)||!Path.GetFileName(exe).Equals("prusa-gcodeviewer.exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(exe)||!TreeScan.Safe(exe))throw new IOException(Loc.T("Не найден комплект PrusaSlicer 2.9.4 в Viewer.","PrusaSlicer 2.9.4 not found in Viewer."));
 if(!TreeScan.Safe(p.file))throw new IOException(Loc.T("Требуется обычный файл.","A regular file is required."));
 string root=Path.Combine(Loc.Work,"ViewerData");
 Directory.CreateDirectory(root);if(!TreeScan.Safe(root))throw new IOException(Loc.T("Проверьте ViewerData","Check ViewerData"));
 string dir=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
 File.WriteAllLines(Path.Combine(dir,"PrusaSlicerGcodeViewer.ini"),new[]{"translation_language = "+Loc.T("ru_RU","en_US"),"version = 2.9.4","version_check = 0","preset_update = 0","notify_release = none","connect_polling = 0","allow_ip_resolve = 0","associate_gcode = 0","associate_bgcode = 0"});
 string target=p.file;
 using(var f=File.Open(p.file,FileMode.Open,FileAccess.Read,FileShare.Read)){
 if(Mark(f)!=p.stamp)throw new IOException(Loc.T("Файл изменился. Откройте его повторно.","File changed. Reopen it."));
 if(p.entry!=null){
 if(p.length>1073741824)throw new IOException(Loc.T("Пластина больше 1 ГиБ.","Plate exceeds 1 GiB."));
 using(var z=new ZipArchive(f,ZipArchiveMode.Read)){
 var e=z.Entries.Single(x=>x.FullName==p.entry);
 if(e.Length!=p.length)throw new IOException(Loc.T("Изменён размер пластины.","Plate size changed."));
 target=Path.Combine(dir,Path.GetFileNameWithoutExtension(p.file)+" — "+Path.GetFileName(p.entry));
 using(var src=e.Open())using(var dest=File.Open(target,FileMode.CreateNew,FileAccess.Write)){
 byte[] buf=new byte[65536];int n;while((n=src.Read(buf,0,buf.Length))>0){
 if(dest.Length+n>p.length)throw new InvalidDataException();dest.Write(buf,0,n);}
 if(dest.Length!=p.length)throw new InvalidDataException();}
 }}
 }
 var psi=new ProcessStartInfo(exe,"--datadir \""+dir+"\" \""+target+"\""){WorkingDirectory=dir,UseShellExecute=false};
 foreach(var k in new[]{"TEMP","TMP","APPDATA","LOCALAPPDATA","USERPROFILE","HOME"})psi.EnvironmentVariables[k]=dir;
 using(var proc=Process.Start(psi)){if(proc==null)throw new IOException(Loc.T("Не удалось запустить просмотрщик.","Could not launch viewer."));}
 }
 void BuildViewer(TabControl tabs){
 tabs.TabPages.Add(preview);
 var top=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(6)};
 top.Controls.Add(launch);top.Controls.Add(new Label{AutoSize=true,Margin=new Padding(12,9,4,3),Text=Loc.T("PrusaSlicer G-code Viewer 2.9.4   •   Отдельное окно","PrusaSlicer G-code Viewer 2.9.4   •   Separate window")});
 pathsView.Columns.Add(Loc.T("Траектория","Toolpath"),155);pathsView.Columns.Add(Loc.T("Размер","Size"),110);pathsView.Columns.Add(Loc.T("Файл","File"),900);
 preview.Controls.AddRange(new Control[]{pathsView,statusView,top});
 pathsView.SelectedIndexChanged+=(o,e)=>launch.Enabled=!opening&&pathsView.SelectedItems.Count==1;
 launch.Click+=(o,e)=>ViewPlate();pathsView.DoubleClick+=(o,e)=>ViewPlate();
 pathsView.KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;ViewPlate();}};
 Action<ListView> bind=list=>{
 var menu=new ContextMenuStrip();
 list.MouseDown+=(o,e)=>{if(e.Button==MouseButtons.Right){var row=list.GetItemAt(e.X,e.Y);if(row==null)list.SelectedItems.Clear();else if(!row.Selected){list.SelectedItems.Clear();row.Selected=true;}}};
 menu.Opening+=(o,e)=>e.Cancel=list.SelectedItems.Count==0;
 menu.Items.Add(Loc.T("Просмотреть G-code","View G-code"),null,(o,e)=>ShowFiles(tabs,list.SelectedItems.Cast<ListViewItem>().Select(i=>i.Tag is Job?((Job)i.Tag).path:(string)i.Tag).ToArray(),true));
 list.ContextMenuStrip=menu;};
 bind(table);bind(quick.ViewList);
 tabs.SelectedIndexChanged+=(o,e)=>{foreach(Control c in tools.Controls)c.Visible=tabs.SelectedTab!=preview||c==tools.Controls[0];hint.Text=tabs.SelectedTab==preview?Loc.T("Перетащите .gcode или .gcode.3mf. Двойной щелчок открывает пластину без нарезки.","Drop .gcode or .gcode.3mf. Double-click to open a plate without slicing."):Loc.T("Перетащите 3MF, G-code или папку.","Drop 3MF, G-code or a folder.");};
 }
}


