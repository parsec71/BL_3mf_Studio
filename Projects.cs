using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Xml;
using System.Xml.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;
using System.Threading.Tasks;

using System.Diagnostics;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
partial class ProjectTime : Form {
 static string Duration(long s){long m=Math.Max(1,s/60+(s%60>=30?1:0));return String.Format("{0:00}h{1:00}m",m/60,m%60);}
 static XmlReader Reader(ZipArchiveEntry entry){
 return XmlReader.Create(entry.Open(),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,CloseInput=true,MaxCharactersInDocument=16000000});}
 static string Field(XElement p,string key){
 return p.Elements("metadata").Where(x=>(string)x.Attribute("key")==key).Select(x=>(string)x.Attribute("value")).SingleOrDefault();}
 static long Estimate(ZipArchiveEntry e){
 using(var s=new StreamReader(e.Open())){
 long seconds=0; int lines=0;
 while(!s.EndOfStream){
 string line=s.ReadLine();
 if(++lines>10000000)throw new InvalidDataException(Loc.T("Слишком большой G-code","G-code too large"));
 if(!line.StartsWith("; estimated printing time",StringComparison.OrdinalIgnoreCase))continue;
 var m=Regex.Match(line,@"^; estimated printing time(?: \(normal mode\))?\s*=\s*(?:(\d+)d\s*)?(?:(\d+)h\s*)?(?:(\d+)m\s*)?(?:(\d+)s)?\s*$",RegexOptions.IgnoreCase);
 if(!m.Success)continue;
 long n=0;
 for(int i=1;i<=4;i++)if(m.Groups[i].Success)n+=long.Parse(m.Groups[i].Value)*new[]{0,86400,3600,60,1}[i];
 if(seconds!=0&&seconds!=n)throw new InvalidDataException(Loc.T("Разные оценки в G-code","Conflicting estimates in G-code"));
 seconds=n;
 }
 return seconds;
 }}

 string orca=Loc.Setting("orca",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"OrcaSlicer\orca-slicer.exe"));
 static string Hash(Stream s){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s));}
 static string Profile(ZipArchive z){
 var entry=z.GetEntry("Metadata/project_settings.config");
 if(entry==null||entry.Length>4000000)throw new Exception(Loc.T("Нет встроенного профиля. Откройте модель в Orca, выберите принтер, процесс и материал, сохраните проект.","No embedded preset. Open the model in Orca, choose a printer, process and filament, then save the project."));
 string json;
 using(var r=new StreamReader(entry.Open()))json=r.ReadToEnd();
 var js=new JavaScriptSerializer();
 var c=js.Deserialize<Dictionary<string,object>>(json);
 string model=Loc.Setting("printer","Anycubic Kobra S1 Max");
 if(model.Length==0||!c.ContainsKey("printer_model")||Convert.ToString(c["printer_model"])!=model)throw new Exception(Loc.T("Модель должна совпадать с printer.txt: ","Printer must match printer.txt: ")+model);
 foreach(var p in c)if(p.Key.IndexOf("post_process",StringComparison.OrdinalIgnoreCase)>=0&&!new[]{"[]","\"\"","[\"\"]"}.Contains(js.Serialize(p.Value)))throw new Exception(Loc.T("Постобработка запрещена.","Post-processing is disabled for safety."));
 return json;
 }
 volatile bool cancelled;
 static string Value(Dictionary<string,object> c,string key){
 if(!c.ContainsKey(key))return null;
 return new JavaScriptSerializer().Serialize(c[key]);
 }
 static Dictionary<string,object> Config(string json){return new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);}
 string Calculate(string file,out string hash,out string label,out bool approximate,Func<string,bool> confirm){
 approximate=false;hash=label=null;
 if(!Path.IsPathRooted(orca)||!File.Exists(orca)||!String.Equals(Path.GetFileName(orca),"orca-slicer.exe",StringComparison.OrdinalIgnoreCase))throw new IOException(Loc.T("Укажите Orca CLI в настройках.","Choose Orca CLI in Settings."));
 string root=Path.Combine(Loc.Work,"Runs",Guid.NewGuid().ToString("N"));
 Directory.CreateDirectory(root);
 string copy=Path.Combine(root,"input.3mf");
 string profile; int count;
 using(var src=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
 using(var dst=File.Create(copy))src.CopyTo(dst);
 src.Position=0;hash=Hash(src);}
 using(var z=new ZipArchive(File.OpenRead(copy))){
 if(z.Entries.Any(e=>e.FullName.Contains("..")||e.FullName.Contains("\\")||e.FullName.StartsWith("/")||e.FullName.Contains(":"))||z.Entries.Select(e=>e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=z.Entries.Count)throw new Exception(Loc.T("Неоднозначная структура ZIP","Ambiguous ZIP layout"));
 profile=Profile(z);
 var meta=z.GetEntry("Metadata/model_settings.config");
 if(meta==null||!z.Entries.Any(e=>e.FullName.EndsWith(".model")))throw new Exception(Loc.T("Нет структуры проекта","Missing project data"));
 using(var r=Reader(meta))count=XElement.Load(r).Elements("plate").Count();
 if(count==0)throw new Exception(Loc.T("Нет пластин","No plates"));
 if(z.Entries.Any(e=>e.FullName.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase)))throw new Exception(Loc.T("В проекте уже есть G-code. Сохраните обычный проект без нарезки.","This project already contains G-code. Save an unsliced project first."));
 }
 var original=Config(profile);
 string fix=null,summary="",version=null;
 File.WriteAllText(Path.Combine(root,"engine.txt"),orca);
 for(int attempt=0;attempt<2;attempt++){
 string extra=fix==null?"":"--retraction-distances-when-cut "+fix+" ";
 var psi=new ProcessStartInfo(orca,extra+"--datadir data --slice 0 --export-3mf result.3mf --outputdir . input.3mf"){
 WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
 foreach(var k in new[]{"TEMP","TMP","LOCALAPPDATA","APPDATA","USERPROFILE"})psi.EnvironmentVariables[k]=root;
 if(cancelled)throw new OperationCanceledException();
 using(var proc=Process.Start(psi)){
 var err=proc.StandardError.ReadToEndAsync();var output=proc.StandardOutput.ReadToEndAsync();
 var elapsed=Stopwatch.StartNew();
 while(!proc.WaitForExit(150)){
 if(cancelled||elapsed.Elapsed.TotalMinutes>30){proc.Kill();proc.WaitForExit();throw new Exception(Loc.T("Остановлено","Stopped"));}
 }
 string msg=err.Result+"\n"+output.Result;
 File.WriteAllText(Path.Combine(root,"cli.txt"),msg);
 if(proc.ExitCode==0)break;
 var range=Regex.Match(msg,@"(?m)^\s*retraction_distances_when_cut:\s*0(?:\.0+)?\s+not in range\s*\[(\d{1,3}),\s*(\d{1,3})\]");
 if(attempt==0&&proc.ExitCode==-18&&range.Success&&
 Value(original,"printer_model")=="\"Anycubic Kobra S1 Max\""&&
 original.ContainsKey("printer_settings_id")&&!String.IsNullOrWhiteSpace(original["printer_settings_id"] as string)&&
 Value(original,"nozzle_diameter")=="[\"0.4\"]"&&
 (!original.ContainsKey("enable_long_retraction_when_cut")||Value(original,"enable_long_retraction_when_cut")=="\"0\"")&&
 Value(original,"retraction_distances_when_cut")=="[\"0\"]"&&
 Value(original,"long_retractions_when_cut")=="[\"0\"]"&&
 Value(original,"filament_long_retractions_when_cut")=="[\"nil\"]"&&
 Value(original,"filament_retraction_distances_when_cut")=="[\"nil\"]"){
 string low=range.Groups[1].Value,high=range.Groups[2].Value;
 if(int.Parse(low)<1||int.Parse(low)>int.Parse(high))throw new Exception(Loc.T("Некорректный диапазон Orca","Invalid range reported by Orca"));
 string note=Path.GetFileName(file)+Loc.T("\r\nOrca требует ","\r\nOrca requires ")+low+"–"+high+Loc.T(" мм. Изменить retraction_distances_when_cut с 0 на "," mm. Change retraction_distances_when_cut from 0 to ")+low+Loc.T(" мм только на копии?"," mm on the copy only?");
 File.WriteAllText(Path.Combine(root,"validation.txt"),msg+"\r\n"+note);
 if(confirm==null)throw new Exception(Loc.T("Выберите проект и нажмите «Рассчитать в Orca», чтобы подтвердить повтор на копии. ","Select the project and click Calculate in Orca to approve a retry on a copy. ")+note);
 if(cancelled||!confirm(note))throw new Exception(Loc.T("Повтор отменён. Для новой попытки нажмите «Рассчитать в Orca».","Retry cancelled. Click Calculate in Orca to try again."));
 fix=low;continue;
 }
 if(range.Success&&proc.ExitCode==-18)throw new Exception(Loc.T("Orca отклонила дистанцию ретракта. ","Orca rejected the retraction distance. ")+(attempt==0?Loc.T("Проверьте модель Kobra S1 Max, сопло 0,4 мм, отключение длинного ретракта и настройки материала.","Check the Kobra S1 Max model, 0.4 mm nozzle, long retraction setting (off) and filament."):Loc.T("Повтор с допустимой дистанцией не помог.","Retry with a valid distance failed."))+Loc.T(" Подробности: "," Details: ")+root);
 if(proc.ExitCode!=0)throw new Exception("Orca "+proc.ExitCode+"  "+msg.Substring(0,Math.Min(350,msg.Length))+"\n"+root);
 }
 }
 long sum=0;var lines=new List<string>();
 using(var z=new ZipArchive(File.OpenRead(Path.Combine(root,"result.3mf")))){
 string converted=Profile(z);
 if(fix!=null||converted!=profile){
 approximate=true;
 var result=Config(converted);
 foreach(string k in new[]{"printer_model","printer_settings_id","print_settings_id","filament_settings_id","layer_height","nozzle_diameter","long_retractions_when_cut"}){
 if(Value(original,k)==null||Value(original,k)!=Value(result,k))throw new Exception(Loc.T("Изменён ключевой параметр ","Critical parameter changed: ")+k+Loc.T(". Оценка отклонена.",". Estimate rejected."));}
 if(original.ContainsKey("enable_long_retraction_when_cut")&&Value(result,"enable_long_retraction_when_cut")!=Value(original,"enable_long_retraction_when_cut"))throw new Exception(Loc.T("Изменён режим длинного ретракта. Оценка отклонена.","Long retraction mode changed. Estimate rejected."));
 if(fix!=null&&Value(result,"retraction_distances_when_cut")!="[\""+fix+"\"]")throw new Exception(Loc.T("Orca не подтвердила дистанцию.","Orca did not confirm the distance."));
 var diffs=original.Keys.Union(result.Keys).Where(k=>Value(original,k)!=Value(result,k)).OrderBy(k=>k).Select(k=>k+" : "+(Value(original,k)??"—")+" → "+(Value(result,k)??"—")).ToArray();
 File.WriteAllLines(Path.Combine(root,"changes.txt"),diffs,Encoding.UTF8);
 if(fix==null){
 var additions=new[]{"compatible_machine_expression_group","compatible_process_expression_group","plugins"};
 bool emptyOnly=original.Keys.Union(result.Keys).Where(k=>Value(original,k)!=Value(result,k)).All(k=>
 additions.Contains(k)&&!original.ContainsKey(k)&&result.ContainsKey(k)&&Regex.IsMatch(Value(result,k),@"^\[(?:""""(?:,"""")*)?\]$"));
 if(emptyOnly){
 summary=Loc.T("Справочно • Orca добавила только пустые служебные поля или обновила формат настроек. См. changes.txt. Метка PT~.\r\n","Approximate • Orca added empty internal fields or migrated the settings format. See changes.txt. PT~ tag.\r\n");
 }else{
 bool legacy=Value(original,"printer_model")=="\"Anycubic Kobra S1 Max\""&&Value(original,"version")=="\"2.0.0.3\""&&Value(original,"retraction_distances_when_cut")=="[\"0\"]"&&Value(result,"retraction_distances_when_cut")=="[\"0\"]"&&Value(result,"long_retractions_when_cut")=="[\"0\"]";
 if(!legacy)throw new Exception(Loc.T("Orca изменила настройки. Оценка отклонена. Сравнение: ","Orca changed the settings. Estimate rejected. Compare: ")+root+@"\changes.txt");
 string note=Loc.T("Импорт старого профиля Anycubic • ","Imported legacy Anycubic profile • ")+diffs.Length+Loc.T(" отличий. Проверьте "," differences. Check ")+root+@"\changes.txt";
 summary=Loc.T("Справочно • ","Approximate • ")+note+"\r\n";
 }
 }else summary=Loc.T("Справочно • совместимость Orca. Дистанция 0 → ","Approximate • Orca compatibility. Distance 0 → ")+fix+Loc.T(" мм, длинный ретракт выключен. Изменённых, новых или удалённых полей: "," mm, long retraction off. Fields changed, added or removed: ")+diffs.Length+Loc.T(". См. changes.txt. Для записи PT~ нажмите «Записать в имя».\r\n",". See changes.txt. Click Add time to name to write PT~.\r\n");
 }

 var plates=z.Entries.Where(e=>Regex.IsMatch(e.FullName,@"^Metadata/plate_\d+\.gcode$")).OrderBy(e=>e.Name).ToList();
 if(plates.Count!=count)throw new Exception(Loc.T("Нарезаны не все пластины.","Some plates were not sliced."));
 foreach(var entry in plates){
 string path=Path.Combine(root,entry.Name);
 if(!File.Exists(path))throw new Exception(Loc.T("Нет нового G-code","No new G-code"));
 string header=File.ReadLines(path).Take(20).FirstOrDefault(v=>v.StartsWith("; generated by OrcaSlicer "));
 if(header==null)throw new Exception(Loc.T("Не удалось подтвердить версию Orca по G-code.","Cannot verify the Orca version from G-code."));
 string vnum=header.Substring("; generated by OrcaSlicer ".Length).Split(' ')[0];
 if(version!=null&&version!=vnum)throw new Exception(Loc.T("Разные версии Orca в пластинах.","Different Orca versions across plates."));
 version=vnum;
 long s=Estimate(entry);
 if(s<=0)throw new Exception(Loc.T("Нет времени ","Time unavailable for ")+entry.Name);
 sum+=s;lines.Add(entry.Name+"    "+Duration(s));
 }}
 using(var src=File.OpenRead(file)){if(Hash(src)!=hash)throw new Exception(Loc.T("Проект изменён. Повторите расчёт.","Project changed. Recalculate."));
 if(!cancelled)summary+=PrintIndex.Record(src,file,sum,approximate?2:1,hash);}
 label=Duration(sum);
 string log=Path.Combine(root,"00000.log");
 string warning=File.Exists(log)&&File.ReadAllText(log).Contains("Could not find vendor")?Loc.T("Внимание! Orca не нашла поставщика пресета. Сверьте оценку с GUI.\r\n","Warning! Orca could not find the preset vendor. Check the estimate in the GUI.\r\n"):"";
 File.AppendAllText(Path.Combine(root,"engine.txt"),"\r\nOrcaSlicer "+version);
 return summary+warning+Loc.T("Итого  ","Total  ")+label+"\r\n"+String.Join("\r\n",lines)+(!approximate?Loc.T("\r\nproject_settings.config совпал. ","\r\nproject_settings.config matches. "):"\r\n")+"OrcaSlicer "+version+" • "+orca+"\r\n"+root;
 }
 static string TimeSuffix(string label,bool approximate){return label==null?"":" [PT"+(approximate?"~":"-")+label+"]";}
 static string Apply(string file,string hash,string label,bool approximate){
 if(!TreeScan.Safe(file))throw new Exception(Loc.T("Ссылка пропущена","Link skipped"));
 if(Process.GetProcessesByName("orca-slicer").Length>0)throw new Exception(Loc.T("Закройте Orca перед переименованием.","Close Orca before renaming."));
 using(var src=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Delete)){
 if(label!=null&&Hash(src)!=hash)throw new Exception(Loc.T("Проект изменён. Повторите расчёт.","Project changed. Recalculate."));
 string stem=Regex.Replace(Path.GetFileNameWithoutExtension(file),@"(?: \[PT[-~]\d+h\d{2}m(?:\d{2}s)?\])+$","");
 string dest=Path.Combine(Path.GetDirectoryName(file),stem+TimeSuffix(label,approximate)+Path.GetExtension(file));
 if(stem.TrimEnd(' ','.')!=stem||stem.Length==0)throw new Exception(Loc.T("Проверьте имя файла.","Check the file name."));
 if(label!=null&&hash==null)throw new Exception(Loc.T("Нет подтверждённого расчёта.","No verified calculation."));
 if(dest!=file){if(File.Exists(dest))throw new IOException(Loc.T("Имя уже занято. Файлы оставлены на месте.","Name already taken. Files left unchanged."));File.Move(file,dest);}return dest;}
 }

 class Job {
 public string path,stamp,hash,time,report;
 public DateTime due;
 public int revision;
 public bool queued,manual,approximate;
 public ListViewItem row;
 public void Clear(string note){
 revision++;approximate=false;time=hash=null;queued=false;report=note;Show(note);}
 public void Show(string state){row.SubItems[1].Text=time==null?"—":(approximate?"~ ":"")+time;row.SubItems[2].Text=state;}
 }
 List<Job> jobs=new List<Job>();
 Timer pulse=new Timer{Interval=700};
 ListView table=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false};
 TextBox info=new TextBox{Dock=DockStyle.Bottom,Height=135,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical};
 FlowLayoutPanel bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(6)};
 Label line=new Label{Dock=DockStyle.Top,Height=32};
 CheckBox monitor=new CheckBox{Text=Loc.T("Следить за папкой","Watch folder"),AutoSize=true,Enabled=false,Margin=new Padding(8)};
 CheckBox auto=new CheckBox{Text=Loc.T("Авторасчёт изменений","Recalculate changes"),AutoSize=true,Enabled=false,Margin=new Padding(8)};
 string folder;
 Job active;
 PrintTime quick;
 static bool Valid(string p){return p.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)&&!p.EndsWith(".gcode.3mf",StringComparison.OrdinalIgnoreCase);}
 static string Stamp(string p){if(!TreeScan.Safe(p))throw new IOException(Loc.T("Недоступный путь","Path unavailable"));var f=new FileInfo(p);return f.Length+":"+f.LastWriteTimeUtc.Ticks+":"+f.CreationTimeUtc.Ticks;}
 Job[] Selected(){return table.SelectedItems.Cast<ListViewItem>().Select(i=>(Job)i.Tag).ToArray();}
 void Details(){var j=Selected().FirstOrDefault();info.Text=j==null?Loc.T("Выберите проект. Предыдущая метка в имени может устареть.","Select a project. An existing time tag may be outdated."):j.path+"\r\n"+j.report;}
 void Add(string path,bool change){
 if(!Valid(path)||jobs.Any(x=>String.Equals(x.path,path,StringComparison.OrdinalIgnoreCase)))return;
 var j=new Job{path=path,row=new ListViewItem(new[]{TreeScan.Display(path,folder),"—",""})};
 j.row.Tag=j;table.Items.Add(j.row);jobs.Add(j);j.Clear(Loc.T("Не проверено","Not checked"));
 try{j.stamp=Stamp(path);if(change&&auto.Checked)Queue(j,5);}catch{j.Clear(Loc.T("Недоступен","Unavailable"));}
 }
 void Queue(Job j,int delay){
 j.Clear(delay>0?Loc.T("Изменён • ожидание 5 с","Changed • waiting 5 s"):Loc.T("В очереди","Queued"));j.manual=delay==0;j.queued=true;j.due=DateTime.UtcNow.AddSeconds(delay);}
 void Scan(){
 if(monitor.Checked)try{var known=new HashSet<string>(jobs.Select(x=>x.path),StringComparer.OrdinalIgnoreCase);foreach(var f in TreeScan.Files(folder))if(!known.Contains(f))Add(f,true);}
 catch(Exception e){monitor.Checked=false;info.Text=e.Message;}
 foreach(var j in jobs){
 try{
 string s=Stamp(j.path);if(j.stamp==s)continue;
 j.stamp=s;j.Clear(Loc.T("Изменён • оценка устарела","Changed • estimate outdated"));
 if(auto.Checked)Queue(j,5);
 if(j.row.Selected)Details();
 }catch{if(j.stamp!=null){j.stamp=null;j.Clear(Loc.T("Недоступен • оценка снята","Unavailable • estimate cleared"));if(j.row.Selected)Details();}}
 }
 }
 async void Tick(){if(writing)return;
 Scan();
 line.Text="  "+(active==null?Loc.T("Ожидание","Waiting"):Loc.T("Расчёт • ","Calculating • ")+active.row.Text)+Loc.T("    |    В очереди ","    |    Queued ")+jobs.Count(j=>j.queued)+"    |    "+folder;
 if(active!=null)return;
 var job=jobs.Where(j=>j.queued&&j.due<=DateTime.UtcNow).OrderBy(j=>j.due).FirstOrDefault();
 if(job==null)return;
 active=job;cancelled=false;job.queued=false;int rev=job.revision;
 job.Show(Loc.T("Расчёт…","Calculating…"));job.report=Loc.T("Нарезка копии • ","Slicing a copy • ")+orca;if(job.row.Selected)Details();
 try{
 string hash=null,time=null;bool approx=false;
 string report=await Task.Run(()=>{
 if(!TreeScan.Safe(job.path))throw new Exception(Loc.T("Ссылка пропущена","Link skipped"));
 Func<string,bool> ask=null;
 if(job.manual)ask=note=>(bool)Invoke(new Func<bool>(()=>!cancelled&&job.revision==rev&&MessageBox.Show(this,note,Loc.T("Повтор расчёта Orca","Retry in Orca"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes));
 return Calculate(job.path,out hash,out time,out approx,ask);});
 Scan();if(cancelled||rev!=job.revision)return;
 job.approximate=approx;job.hash=hash;job.time=time;job.report=report;
 job.Show(approx?Loc.T("Справочно • PT~","Approximate • PT~"):report.StartsWith(Loc.T("Внимание","Warning"))?Loc.T("Проверьте пресет в Orca","Check preset in Orca"):Loc.T("Готово","Ready"));
 }catch(Exception e){if(rev==job.revision)job.Clear(cancelled?Loc.T("Остановлено","Stopped"):e.Message);}
 finally{active=null;if(job.row.Selected)Details();}
 }
 void Stop(){
 cancelled=true;foreach(var j in jobs)if(j.queued||j==active)j.Clear(Loc.T("Остановлено","Stopped"));
 if(auto.Checked)auto.Checked=false;Details();}
 void Open(string dir,string[] files){
 if(active!=null||jobs.Any(j=>j.queued)){hint.Text=Loc.T("Сначала остановите очередь.","Stop the queue first.");return;}
 group=null;monitor.Checked=false;folder=dir;monitor.Enabled=dir!=null;
 jobs.Clear();table.Items.Clear();
 foreach(string file in files)Add(Path.GetFullPath(file),false);
 if(jobs.Count>0)jobs[0].row.Selected=true;Details();}
 void ButtonFor(string title,Action action){
 var b=new Button{Text=title,AutoSize=true};b.Click+=(o,e)=>{try{action();}catch(Exception ex){info.Text=ex.Message;}};bar.Controls.Add(b);}
 void Save(bool remove){
 if(active!=null||jobs.Any(x=>x.queued))throw new Exception(Loc.T("Дождитесь завершения очереди.","Wait for the queue to finish."));
 if(Selected().Length!=1)throw new Exception(Loc.T("Выберите один проект.","Select one project."));
 var j=Selected()[0];
 if(!remove&&(j.hash==null||j.time==null))throw new Exception(Loc.T("Сначала рассчитайте проект.","Calculate the project first."));
 string hash=remove?null:j.hash,time=remove?null:j.time;
 bool approx=!remove&&j.approximate;
 int revision=j.revision;
 string question=remove?Loc.T("Снять метку PT с имени?","Remove the PT tag from the name?"):Loc.T("Записать время в имя файла?","Add print time to the file name?");
 if(MessageBox.Show(this,j.row.Text+"\r\n"+question+Loc.T("\r\nПеред записью закройте редакторы.","\r\nClose all editors before renaming."),Loc.T("Имя проекта","Project name"),MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
 if(j.revision!=revision||active!=null||jobs.Any(x=>x.queued)||Stamp(j.path)!=j.stamp)throw new Exception(Loc.T("Проект или очередь изменились. Проверьте расчёт.","Project or queue changed. Check the estimate."));
 string old=j.path;j.path=Apply(j.path,hash,time,approx);if(old!=j.path)Send("rename",old,j.path);j.row.Text=TreeScan.Display(j.path,folder);j.stamp=Stamp(j.path);
 j.Show(remove?Loc.T("Без метки","No tag"):approx?Loc.T("Записано PT~ • справочно","PT~ saved • approximate"):Loc.T("Имя обновлено","Name updated"));Details();}

 string[] group;
 CheckBox deep=new CheckBox{Text=Loc.T("Включая подпапки","Include subfolders"),Dock=DockStyle.Top,Height=33,Padding=new Padding(8,0,0,0)};
 void ChangeDepth(){
 if(deep.Checked==TreeScan.Deep)return;
 if(active!=null||jobs.Any(j=>j.queued)||quick.Working){deep.Checked=TreeScan.Deep;hint.Text=Loc.T("Сначала дождитесь чтения или остановите очередь.","Wait for reading to finish or stop the queue.");return;}
 TreeScan.Deep=deep.Checked;
 try{
 if(folder!=null)Open(folder,TreeScan.Files(folder));
 else if(group!=null){var sources=group;Open(null,TreeScan.Expand(sources));group=sources;}
 quick.Rescan();
 hint.Text=(TreeScan.Deep?Loc.T("Включены подпапки","Subfolders included"):Loc.T("Только верхний уровень","Top level only"))+Loc.T(" • наблюдение выбранных папок выключено. Ссылки, Runs и недоступные пути пропускаются."," • folder monitoring is off. Links, Runs and inaccessible paths are skipped.");
 }catch(Exception ex){hint.Text=ex.Message;}
 }
 Label hint=new Label{Dock=DockStyle.Bottom,Height=32,Padding=new Padding(6),AutoEllipsis=true,Text=Loc.T("Перетащите сюда файлы 3MF или папки • проекты и экспорт распределятся по вкладкам","Drop 3MF files or folders here • projects and exports go to separate tabs")};
 void EnableDrops(Control target,TabControl tabs){
 target.AllowDrop=true;
 target.DragEnter+=(o,e)=>{e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?e.AllowedEffect&DragDropEffects.Copy:DragDropEffects.None;};
 target.DragDrop+=(o,e)=>{
 try{
 var paths=e.Data.GetData(DataFormats.FileDrop) as string[];ImportPaths(paths,tabs);}
 catch(Exception ex){hint.Text=ex.Message;}};
 foreach(Control child in target.Controls)EnableDrops(child,tabs);
 }
 void ImportPaths(string[] paths,TabControl tabs){try{
 if(writing||paths==null||paths.Length==0)return;
 if((tabs.SelectedTab==preview||paths.Any(Raw))&&paths.All(p=>Raw(p)||p.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))){ShowFiles(tabs,paths,false);return;}var photos=paths.Where(picture=>File.Exists(picture)&&Regex.IsMatch(picture,@"\.(png|jpe?g)$",RegexOptions.IgnoreCase)).ToArray();
 if(photos.Length>0||tabs.SelectedTab==photo&&paths.Length==1&&File.Exists(paths[0])&&paths[0].EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)){
 var models=paths.Where(model=>File.Exists(model)&&model.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)).ToArray();
 if(photos.Length>1||models.Length>1||models.Length+photos.Length!=paths.Length){hint.Text=Loc.T("Для фото выберите один 3MF и одно изображение.","Select one 3MF and one image for the cover.");return;}
 PickPhoto(models.FirstOrDefault(),photos.FirstOrDefault());return;
 }
 if(active!=null||jobs.Any(j=>j.queued)||quick.Working){hint.Text=Loc.T("Список сохранён. Дождитесь чтения или остановите очередь и повторите перенос.","List retained. Wait for reading to finish or stop the queue and drop again.");return;}
 var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 int skipped=0;
 foreach(var p in paths){
 try{
 if(Directory.Exists(p)){
 foreach(string f in TreeScan.Files(p))if(f.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))unique.Add(Path.GetFullPath(f));}
 else if(File.Exists(p)&&TreeScan.Safe(p)&&p.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))unique.Add(Path.GetFullPath(p));
 else skipped++;
 }catch(Exception){skipped++;}}
 string dir=paths.Length==1&&Directory.Exists(paths[0])&&skipped==0?paths[0]:null;
 if(unique.Count==0&&dir==null&&!paths.Any(Directory.Exists)){hint.Text=Loc.T("Нет доступных файлов .3mf или .gcode.3mf. Проверьте выбор папки и флажок подпапок.","No accessible .3mf or .gcode.3mf files. Check the folder and subfolder option.");return;}
 string[] regular=unique.Where(Valid).ToArray(),exports=unique.Where(f=>!Valid(f)).ToArray();
 if(regular.Length>0||dir!=null||paths.Any(Directory.Exists)){Open(dir,regular);if(dir==null&&paths.Any(Directory.Exists))group=paths;}
 if(exports.Length>0||dir!=null||paths.Any(Directory.Exists)){quick.Choose(exports,dir);if(dir==null&&paths.Any(Directory.Exists))quick.Group=paths;}
 if(regular.Length==0&&exports.Length>0)tabs.SelectedIndex=1;
 else if(exports.Length==0&&regular.Length>0)tabs.SelectedIndex=0;
 hint.Text=Loc.T("Проекты ","Projects ")+regular.Length+Loc.T("    •    Экспорт ","    •    Exports ")+exports.Length+Loc.T("    •    Пропущено (формат или доступ) ","    •    Skipped (format or access) ")+skipped+
 (dir!=null?Loc.T("    •    Папка выбрана, наблюдение выключено","    •    Folder selected, monitoring off"):Loc.T("    •    Списки обновлены, нарезка не запущена","    •    Lists updated, no slicing started"));
 }catch(Exception ex){hint.Text=Loc.T("Не удалось открыть файлы. ","Could not open files. ")+ex.Message;}
 }
 ProjectTime(string[] args){
 Icon=System.Drawing.Icon.ExtractAssociatedIcon(typeof(ProjectTime).Assembly.Location);ShowIcon=true;ShowInTaskbar=true;
 Text="BL_3mf_Studio 2.5";Font=new Font("Segoe UI",10);ClientSize=new Size(1200,900);MinimumSize=new Size(840,470);
 var tabs=new TabControl{Dock=DockStyle.Fill};Controls.Add(tabs);
 var page=new TabPage(Loc.T("   Проекты .3mf   •   OrcaSlicer   ","   Projects .3mf   •   OrcaSlicer   "));var fast=new TabPage(Loc.T("   Экспорт .gcode.3mf   •   Быстрое чтение   ","   Exports .gcode.3mf   •   Quick read   "));
 tabs.TabPages.Add(page);tabs.TabPages.Add(fast);
 page.Controls.AddRange(new Control[]{table,info,line,bar});
 table.Columns.Add(Loc.T("Проект","Project"),420);table.Columns.Add(Loc.T("Итого","Total"),140);table.Columns.Add(Loc.T("Состояние","Status"),550);
 table.SelectedIndexChanged+=(o,e)=>Details();
 ButtonFor(Loc.T("Рассчитать в Orca","Calculate in Orca"),()=>{
 var selection=Selected();foreach(var j in selection)if(j!=active)Queue(j,0);});
 ButtonFor(Loc.T("Записать в имя","Add time to name"),()=>Save(false));ButtonFor(Loc.T("Снять метку","Remove tag"),()=>Save(true));ButtonFor(Loc.T("Стоп","Stop"),Stop);
 ButtonFor("Orca CLI…",()=>{
 if(active!=null||jobs.Any(j=>j.queued))throw new Exception(Loc.T("Дождитесь завершения очереди.","Wait for the queue to finish."));
 using(var d=new OpenFileDialog{Title=Loc.T("Выберите доверенный orca-slicer.exe • ","Select a trusted orca-slicer.exe • ")+orca,FileName="orca-slicer.exe",InitialDirectory=Path.GetDirectoryName(orca),Filter="OrcaSlicer|orca-slicer.exe"}){
 if(d.ShowDialog()!=DialogResult.OK)return;
 if(!String.Equals(Path.GetFileName(d.FileName),"orca-slicer.exe",StringComparison.OrdinalIgnoreCase))throw new Exception(Loc.T("Выберите orca-slicer.exe","Choose orca-slicer.exe"));
 if(active!=null||jobs.Any(j=>j.queued))return;
 if(!Same(d.FileName,orca)){auto.Checked=false;orca=d.FileName;foreach(var job in jobs)job.Clear(Loc.T("Смена CLI • повторите расчёт","CLI changed • recalculate"));Details();}
 hint.Text=Loc.T("CLI до закрытия окна • ","CLI for this session • ")+orca;
 }});
 bar.Controls.Add(monitor);bar.Controls.Add(auto);
 monitor.CheckedChanged+=(o,e)=>{auto.Enabled=monitor.Checked;if(!monitor.Checked)auto.Checked=false;else Scan();};
 auto.AutoCheck=false;auto.Click+=(o,e)=>{if(auto.Checked){auto.Checked=false;return;}if(MessageBox.Show(Loc.T("Нарезать все новые и изменённые проекты в ","Slice all new and modified projects in ")+folder+(TreeScan.Deep?Loc.T(" с подпапками"," including subfolders"):"")+Loc.T("? Только доверенная папка. Возможна высокая нагрузка и рост Runs. Имена проектов не меняются.","? Use a trusted folder only. May use substantial CPU and disk space in Runs. File names stay unchanged."),Loc.T("Авторасчёт","Auto calculation"),MessageBoxButtons.YesNo)==DialogResult.Yes)auto.Checked=true;};
 auto.CheckedChanged+=(o,e)=>{if(!auto.Checked)Stop();};
 var exports=args.Where(a=>a.EndsWith(".gcode.3mf",StringComparison.OrdinalIgnoreCase)).ToArray();
 quick=new PrintTime(exports){TopLevel=false,FormBorderStyle=FormBorderStyle.None,Dock=DockStyle.Fill,MinimumSize=Size.Empty};fast.Controls.Add(quick);quick.Show();quick.Renamed=(a,b)=>Send("rename",a,b);
 PhotoTab(tabs);Controls.Add(hint);BuildTools(tabs);BuildViewer(tabs);BuildLanguage();deep.CheckedChanged+=(sender,ev)=>ChangeDepth();EnableDrops(this,tabs);if(exports.Length>0)tabs.SelectedTab=fast;
 Shown+=(o,e)=>{if(args.Length==1&&Directory.Exists(args[0]))Open(args[0],TreeScan.Files(args[0]));else Open(null,args.Where(Valid).ToArray());if(args.Any(Raw))ShowFiles(tabs,args,false);pulse.Tick+=(a,b)=>Tick();pulse.Start();};
 FormClosing+=(o,e)=>{if(writing){e.Cancel=true;hint.Text=Loc.T("Дождитесь записи фото.","Wait for the photo to finish saving.");return;}if(active!=null||quick.Working){Stop();e.Cancel=true;line.Text=Loc.T("Дождитесь остановки и закройте окно повторно.","Wait until stopped, then close again."); }else pulse.Stop();};
 }
 [STAThread]static void Main(string[] args){Loc.Init();Application.EnableVisualStyles();Application.Run(new ProjectTime(args));}
}











static class TreeScan {
 public static bool Deep;
 public static bool Safe(string path){
 try{
 string p=Path.GetFullPath(path);
 while(p!=null){
 if(String.Equals(Path.GetFileName(p.TrimEnd('\\')),"Runs",StringComparison.OrdinalIgnoreCase))return false;
 if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return false;
 p=Path.GetDirectoryName(p);
 }
 return true;
 }catch{return false;}
 }
 public static string[] Files(string root){
 var result=new List<string>();
 var todo=new Stack<string>();todo.Push(Path.GetFullPath(root));
 var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 while(todo.Count>0){
 string d=todo.Pop();
 if(!seen.Add(d)||!Safe(d))continue;
 try{
 foreach(string f in Directory.EnumerateFiles(d,"*.3mf"))
 try{if(f.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)&&(File.GetAttributes(f)&FileAttributes.ReparsePoint)==0)result.Add(f);}catch(IOException){}catch(UnauthorizedAccessException){}
 }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
 if(Deep)try{foreach(string sub in Directory.EnumerateDirectories(d))todo.Push(sub);}
 catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
 }
 return result.ToArray();
 }
 public static string[] Expand(string[] paths){
 return paths.SelectMany(p=>Directory.Exists(p)?Files(p):File.Exists(p)&&Safe(p)&&p.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)?new[]{p}:new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}
 public static string Display(string f,string dir){
 if(dir!=null){string start=Path.GetFullPath(dir).TrimEnd('\\')+"\\";
 if(f.StartsWith(start,StringComparison.OrdinalIgnoreCase))return f.Substring(start.Length);}
 return f;}
}













