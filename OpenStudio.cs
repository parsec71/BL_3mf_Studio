using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
class OpenStudio {
 static void Main(string[] args){
 try{
 string dir=AppDomain.CurrentDomain.BaseDirectory;
 var paths=args.Where(p=>Path.IsPathRooted(p)&&(p.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase))&&File.Exists(p)).Select(Path.GetFullPath).ToArray();
 if(paths.Length==0)return;
 string name=@"Local\BL_3mf_Studio.25."+WindowsIdentity.GetCurrent().User.Value;
 using(var gate=new Mutex(false,name))
 using(var mem=MemoryMappedFile.CreateOrOpen(name+".files",65536))
 using(var view=mem.CreateViewStream()){
 var w=new BinaryWriter(view);var r=new BinaryReader(view);
 bool owner=false;
 for(;;){
 try{if(!gate.WaitOne(3000))throw new IOException(Loc.T("Меню занято.","Menu busy."));}catch(AbandonedMutexException){}
 try{
 view.Position=0;int len=r.ReadInt32();
 if(len<0||len>63000)throw new IOException(Loc.T("Ошибка списка файлов.","Invalid file list."));
 if(!owner){
 owner=len==0;view.Position=4+len;
 foreach(var p in paths)w.Write(p);
 if(view.Position>63000)throw new IOException(Loc.T("Выберите меньше файлов.","Select fewer files."));
 int total=(int)view.Position-4;view.Position=0;w.Write(total);
 if(!owner)return;
 }else{
 var all=new System.Collections.Generic.List<string>();
 while(view.Position<len+4)all.Add(r.ReadString());
 view.Position=0;w.Write(0);
 if(all.Count==1&&all[0].EndsWith(".gcode",StringComparison.OrdinalIgnoreCase)){
 var t=System.Reflection.Assembly.LoadFrom(Path.Combine(dir,"BL_3mf_Studio.exe")).GetType("ProjectTime");
 var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
 var rows=(System.Collections.IList)t.GetMethod("Contents",flags).Invoke(null,new object[]{all[0]});
 if(rows.Count!=1)throw new IOException(Loc.T("Файл пуст.","File is empty."));
 t.GetMethod("StartViewer",flags).Invoke(null,new object[]{rows[0]});return;
 }
 var cmd=String.Join(" ",all.Distinct(StringComparer.OrdinalIgnoreCase).Select(p=>"\""+p+"\""));
 if(cmd.Length>32000)throw new IOException(Loc.T("Выберите меньше файлов.","Select fewer files."));
 var start=new ProcessStartInfo(Path.Combine(dir,"BL_3mf_Studio.exe"),cmd){UseShellExecute=false,WorkingDirectory=dir};
 start.EnvironmentVariables["TEMP"]=start.EnvironmentVariables["TMP"]=dir;
 Process.Start(start);return;
 }
 }finally{gate.ReleaseMutex();}
 Thread.Sleep(750);
 }
 }
 }catch(Exception e){var f=new Form{Text="BL_3mf_Studio",Width=520,Height=140};f.Controls.Add(new Label{Dock=DockStyle.Fill,Text=e.GetBaseException().Message});Application.Run(f);}
 }
}

