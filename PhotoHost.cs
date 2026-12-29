using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;
partial class ProjectTime {
 readonly TabPage photo=new TabPage(Loc.T("   Фото   •   3MF Photo Thumbnail   ","   Photo   •   3MF Photo Thumbnail   "));
 readonly Panel surface=new Panel{Location=Point.Empty};
 readonly Timer ipc=new Timer{Interval=200};
 readonly JavaScriptSerializer codec=new JavaScriptSerializer();
 string channel,lastOutput;
 Process module;
 bool writing,decided;
 TabControl pages;
 string Channel(string name){return Path.Combine(channel,name);}
 void Send(string name,params string[] values){
 if(module==null||module.HasExited)return;
 string file=Channel(name);
 File.WriteAllText(file+".new",codec.Serialize(values),new UTF8Encoding(false));
 if(File.Exists(file))File.Delete(file);
 File.Move(file+".new",file);
 }
 void Launch(){
 if(module!=null&&!module.HasExited)return;
 channel=Path.Combine(Loc.Work,"Runs","Photo-"+Guid.NewGuid().ToString("N"));
 Directory.CreateDirectory(channel);
 var file=Loc.Setting("python",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@".venv\Scripts\python.exe"));
 if(!Path.IsPathRooted(file)||!File.Exists(file)||!Path.GetFileName(file).Equals("python.exe",StringComparison.OrdinalIgnoreCase))throw new IOException(Loc.T("Укажите путь к Python в python.txt","Set Python path in python.txt"));
 var psi=new ProcessStartInfo(file,"-B -E -s \""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"photo_start.py")+"\" \""+channel+"\" "+surface.Handle.ToInt64()){UseShellExecute=false,WorkingDirectory=channel,CreateNoWindow=true};
 foreach(var key in new[]{"TEMP","TMP","APPDATA","LOCALAPPDATA","USERPROFILE"})psi.EnvironmentVariables[key]=channel;
 psi.EnvironmentVariables["STUDIO_LANG"]=Loc.English?"en":"ru";module=Process.Start(psi);
 hint.Text=Loc.T("Открывается 3MF Photo Thumbnail…","Opening 3MF Photo Thumbnail…");
 ipc.Start();
 }
 void PickPhoto(string path,string picture){
 try{pages.SelectedTab=photo;Launch();Send("select",path,picture);}
 catch(Exception e){hint.Text=e.Message;}
 }
 void PhotoTab(TabControl tabs){
 pages=tabs;tabs.TabPages.Add(photo);
 var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};photo.Controls.Add(scroll);scroll.Controls.Add(surface);
 Action resize=()=>surface.Size=new Size(Math.Max(910,scroll.ClientSize.Width-2),Math.Max(735,scroll.ClientSize.Height-2));
 scroll.SizeChanged+=(o,e)=>resize();resize();
 var top=new FlowLayoutPanel{Dock=DockStyle.Top,Height=41};
 var back=new Button{AutoSize=true,Text=Loc.T("Результат → Время","Result → Time")};
 back.Click+=(o,e)=>{
 if(writing||active!=null||quick.Working||jobs.Any(j=>j.queued)){hint.Text=Loc.T("Дождитесь завершения операций.","Wait for operations to finish.");return;}
 if(lastOutput==null||!File.Exists(lastOutput)){hint.Text=Loc.T("Сначала сохраните фото или выберите готовый 3MF в списке.","Save a photo or select a completed 3MF first.");return;}
 if(Valid(lastOutput)){
 var row=jobs.FirstOrDefault(j=>Same(j.path,lastOutput));if(row==null){Open(null,new[]{lastOutput});}else{table.SelectedItems.Clear();row.row.Selected=true;row.row.EnsureVisible();}
 pages.SelectedIndex=0;
 }else{quick.Choose(new[]{lastOutput},null);pages.SelectedIndex=1;}
 };
 top.Controls.Add(back);top.Controls.Add(new Label{AutoSize=true,Padding=new Padding(6),Text=Loc.T("Перетащите сюда 3MF и JPG/PNG или выберите их в полях ниже.","Drop a 3MF and JPG/PNG here or select them below.")});photo.Controls.Add(top);
 tabs.SelectedIndexChanged+=(o,e)=>{if(tabs.SelectedTab==photo)try{Launch();}catch(Exception ex){hint.Text=ex.Message;}};
 ipc.Tick+=(o,e)=>PollPhoto();
 FormClosed+=(o,e)=>{ipc.Stop();try{
 if(module!=null){if(!module.HasExited){Send("close");module.WaitForExit(3500);}
 }
 }catch{}};
 }
 static bool Same(string x,string y){return String.Equals(x,y,StringComparison.OrdinalIgnoreCase);}
 void Receive(string[] data){
 string src=data[0],dest=data[1],before=data[2],after=data[3];
 foreach(string f in new[]{dest,data[4]}){
 if(String.IsNullOrEmpty(f)||!TreeScan.Safe(f))continue;
 string expected=Same(f,dest)?after:before;
 using(var fs=File.Open(f,FileMode.Open,FileAccess.Read,FileShare.Read)){
 string digest=Hash(fs);
 if(!Same(digest.Replace("-",""),expected))continue;
 if(Same(f,dest)){lastOutput=f;PrintIndex.Photo(fs,f,before,after);}
 if(!Valid(f)){quick.OwnPhoto(f);continue;}
 var j=jobs.FirstOrDefault(v=>Same(v.path,f));
 if(j==null){
 if(monitor.Checked&&folder!=null&&TreeScan.Files(folder).Any(p=>Same(p,f)))Add(f,false);
 continue;
 }
 if(Same(f,src)&&j.hash!=null&&Same(j.hash.Replace("-",""),before)){
 j.hash=digest;j.Show(j.approximate?Loc.T("Фото обновлено • PT~","Photo updated • PT~"):Loc.T("Фото обновлено • расчёт сохранён","Photo updated • estimate retained"));
 }else j.Clear(Loc.T("Фото записано • время не проверено","Photo saved • time not verified"));
 j.stamp=Stamp(f);if(j.row.Selected)Details();
 }}
 hint.Text=Loc.T("Обложка записана • ","Cover saved • ")+dest;
 }
 void Gate(bool value){
 writing=value;tools.Enabled=!value;bar.Enabled=!value;deep.Enabled=!value;quick.PhotoBusy=value;
 }
 void PollPhoto(){
 try{
 if(File.Exists(Channel("ready"))){
 File.Delete(Channel("ready"));hint.Text=Loc.T("Фото • оригинальный модуль R02. Сохранение по умолчанию в новый файл.","Photo • original R02 module. Saves a new file by default.");}
 if(File.Exists(Channel("pending"))&&!decided){
 decided=true;
 if(quick.Working||active!=null||jobs.Any(j=>j.queued))Send("deny");
 else{Gate(true);Send("permit");}}
 if(File.Exists(Channel("finished"))||module.HasExited){
 try{if(File.Exists(Channel("receipt")))Receive(codec.Deserialize<string[]>(File.ReadAllText(Channel("receipt"))));}
 finally{
 foreach(var n in new[]{"pending","receipt","finished","permit","deny"})File.Delete(Channel(n));
 decided=false;Gate(false);
 if(module.HasExited){ipc.Stop();hint.Text=Loc.T("Модуль фото закрыт. Откройте вкладку повторно.","Photo module closed. Reopen the tab.");}}
 }
 }catch(Exception ex){hint.Text=ex.Message;}
 }
}




