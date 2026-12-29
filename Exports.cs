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

class PrintTime : Form { public ListView ViewList{get{return list;}}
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
 static long Read(ZipArchive z,out string details){
 details=Loc.T("Нет нарезки","Not sliced");
 if(z.GetEntry("3D/3dmodel.model")==null)throw new InvalidDataException(Loc.T("Нет основной модели 3MF","No main 3MF model"));
 var plates=new SortedDictionary<int,ZipArchiveEntry>();
 foreach(var e in z.Entries){
 var m=Regex.Match(e.FullName,@"^Metadata/plate_(\d+)\.gcode$",RegexOptions.IgnoreCase);
 if(m.Success)plates.Add(int.Parse(m.Groups[1].Value),e);
 }
 if(plates.Count==0)return 0;
 var model=z.GetEntry("3D/3dmodel.model");
 if(model==null)throw new InvalidDataException(Loc.T("Нет основной модели 3MF","No main 3MF model"));
 if(z.Entries.Any(e=>e.FullName.StartsWith("3D/Objects/",StringComparison.OrdinalIgnoreCase))){
 details=Loc.T("Проект с геометрией — экспортируйте G-code заново","Geometry present — export G-code again");return 0;}
 using(var r=Reader(model))while(r.Read())if(r.NodeType==XmlNodeType.Element&&(r.LocalName=="object"||r.LocalName=="item")){
 details=Loc.T("Есть модель — актуальность G-code неизвестна","Model present — G-code freshness unknown");return 0;}
 var times=new Dictionary<int,long>();
 var info=z.GetEntry("Metadata/slice_info.config");
 if(info!=null)using(var r=Reader(info)){
 foreach(var p in XElement.Load(r).Elements("plate")){
 int id;long sec;
 if(!int.TryParse(Field(p,"index"),out id))throw new InvalidDataException(Loc.T("Нет номера пластины","Missing plate number"));
 long.TryParse(Field(p,"prediction"),out sec);
 times.Add(id,sec);
 }}
 var parts=new List<string>();long total=0;bool ok=true;
 foreach(int id in plates.Keys.Union(times.Keys).OrderBy(i=>i)){
 long s=0,pred; times.TryGetValue(id,out pred);
 ZipArchiveEntry g;string source=Loc.T("нет G-code","no G-code");
 if(plates.TryGetValue(id,out g)&&g.Length>0){
 s=Estimate(g);source="G-code";
 if(s==0){source=pred>0?Loc.T("только prediction ","prediction only ")+Duration(pred):Loc.T("нет оценки","no estimate");}
 else if(pred>0&&Math.Abs(s-pred)>1){source=Loc.T("G-code, расходится с prediction ","G-code differs from prediction ")+Duration(pred);}
 }
 if(s<=0||s>315360000){ok=false;s=0;}
 parts.Add("№"+id+"  "+(s>0?Duration(s):"?")+" ("+source+")");total+=s;
 }
 details=String.Join("   ·   ",parts);return ok?total:0;
 }
 class Result{
 public string path, time="—", detail="", status="";
 public bool retry;
 public Result(string file,bool apply,string expected=null){
 path=file;
 try{
 if(!TreeScan.Safe(file))throw new IOException(Loc.T("Недоступный путь","Path unavailable"));var f=new FileInfo(file);
 if(!file.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)|| (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException(Loc.T("Требуется обычный файл 3MF","A regular 3MF file is required"));
 using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,apply?FileShare.Delete:FileShare.Read)){
 string stamp=Stamp(file);
 if(expected!=null&&stamp!=expected)throw new IOException(Loc.T("Файл изменился","File changed"));
 long s;
 using(var z=new ZipArchive(fs,ZipArchiveMode.Read,true))s=Read(z,out detail);
 if(s>0){time=Duration(s);detail+=PrintIndex.Record(fs,file,s,3);}
 string ext=Regex.Match(f.Name,@"(?:\.gcode)?\.3mf$",RegexOptions.IgnoreCase).Value;
 string stem=Regex.Replace(f.Name.Substring(0,f.Name.Length-ext.Length),@"(?: \[PT[-~]\d+h\d{2}m(?:\d{2}s)?\])+$","");
 string name=stem+(s>0?" [PT-"+time+"]":"")+ext;
 if(name==f.Name){status=s>0?Loc.T("Актуально","Current"):Loc.T("Без времени","No time");return;}
 if(stem.TrimEnd(' ','.')!=stem||stem.Length==0)throw new IOException(Loc.T("Проверьте имя","Check name"));
 if(!apply){status="→ "+name;return;}
 string dest=Path.Combine(f.DirectoryName,name);
 if(File.Exists(dest)){status=Loc.T("Имя занято","Name taken");return;}
 if(Stamp(file)!=stamp)throw new IOException(Loc.T("Файл изменился","File changed"));
 File.Move(file,dest);path=dest;status=s>0?Loc.T("Обновлено","Updated"):Loc.T("Метка снята","Tag removed");
 }}
 catch(Exception ex){status=Loc.T("Пропуск: ","Skipped: ")+ex.Message;retry=true;}
 }
 public override string ToString(){return path+"\t"+time+"\t"+detail+"\t"+status;}
 }
 static string Stamp(string path){var f=new FileInfo(path);return f.LastWriteTimeUtc.Ticks+":"+f.Length;}
 [STAThread] static int Main(string[] args){
 if(args.Length>0&&(args[0]=="--read"||args[0]=="--apply")){
 var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};int code=0;
 foreach(string file in args.Skip(1)){var row=new Result(Path.GetFullPath(file),args[0]=="--apply");output.WriteLine(row);if(row.retry||row.status==Loc.T("Имя занято","Name taken"))code=1;}
 return args.Length<2?2:code;}
 Application.EnableVisualStyles();Application.Run(new PrintTime(args));return 0;
 }

 ListView list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,GridLines=true,HideSelection=false,ShowItemToolTips=true};
 FlowLayoutPanel bar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=54,Padding=new Padding(6),AutoSize=true};
 Label note=new Label{Dock=DockStyle.Bottom,Height=54,Padding=new Padding(8)};
 CheckBox watch=new CheckBox{Text=Loc.T("Автоимя при сохранении","Auto-rename on save"),AutoSize=true,Enabled=false,Margin=new Padding(10)};
 Timer timer=new Timer{Interval=2500};
 string folder;bool busy;
 Dictionary<string,Result> cache=new Dictionary<string,Result>();
 string[] files=new string[0];
 Dictionary<string,string> done=new Dictionary<string,string>(),pending=new Dictionary<string,string>();
 void ButtonFor(string name,Action action){
 var b=new Button{Text=name,AutoSize=true,Height=32};b.Click+=(o,e)=>action();bar.Controls.Add(b);}

 public Action<string,string> Renamed;
 public string Chosen{get{return list.SelectedItems.Count==1?(string)list.SelectedItems[0].Tag:null;}}
 bool photoBusy;
 public bool PhotoBusy{set{photoBusy=value;bar.Enabled=!busy&&!value;}}
 public void OwnPhoto(string f){
 if(watch.Checked&&folder!=null&&TreeScan.Files(folder).Any(p=>String.Equals(f,p,StringComparison.OrdinalIgnoreCase))){
 done[f]=Stamp(f);pending.Remove(f);}
 cache.Remove(f);
 }
 public bool Working{get{return busy;}}
 public PrintTime(string[] args){
 Text=Loc.T("3MF  /  Время печати   1.0","3MF / Print time");Font=new Font("Segoe UI",10);ClientSize=new Size(1110,480);MinimumSize=new Size(820,360);
 Controls.AddRange(new Control[]{list,bar,note});
 list.Columns.Add(Loc.T("Файл","File"),300);list.Columns.Add(Loc.T("Итого","Total"),105);list.Columns.Add(Loc.T("Пластины пакета","Plates"),360);list.Columns.Add(Loc.T("Результат / новое имя","Result / new name"),310);
 ButtonFor(Loc.T("Обновить","Refresh"),()=>RefreshRows(false,false));
 ButtonFor(Loc.T("Переименовать выбранные","Rename selected"),()=>{
 if(list.SelectedItems.Count>0&&MessageBox.Show(Loc.T("Обновить имена выбранных файлов (","Update selected file names (")+list.SelectedItems.Count+Loc.T(")? При отсутствии оценки метка PT будет снята.",")? PT tags will be removed where no estimate is available."),Loc.T("Имена","File names"),MessageBoxButtons.YesNo)==DialogResult.Yes)RefreshRows(true,false);});
 bar.Controls.Add(watch);
 watch.CheckedChanged+=(o,e)=>{
 if(watch.Checked){
 if(MessageBox.Show(Loc.T("Менять имена новых и изменённых .gcode.3mf в ","Rename new and changed .gcode.3mf files in ")+folder+(TreeScan.Deep?Loc.T(" с подпапками"," including subfolders"):"")+Loc.T(" до отключения? При потере оценки метка PT снимается. Используйте отдельную папку экспорта."," until disabled? PT tags are removed when estimates are lost. Use a dedicated export folder."),Loc.T("Автоимя","Auto-rename"),MessageBoxButtons.YesNo)==DialogResult.No){watch.Checked=false;return;}
 try{done=Snapshot();pending.Clear();timer.Start();note.Text=Loc.T("Автоимя включено   •   ","Auto-rename on   •   ")+folder;}
 catch(Exception ex){watch.Checked=false;note.Text=ex.Message;}
 }else{timer.Stop();note.Text=Loc.T("Автоимя выключено","Auto-rename off");}};
 timer.Tick+=(o,e)=>RefreshRows(false,true);
 FormClosing+=(o,e)=>e.Cancel=busy;
 list.DoubleClick+=(o,e)=>{if(list.SelectedItems.Count==1)note.Text=list.SelectedItems[0].ToolTipText;};
 Shown+=(o,e)=>{if(chosen)return;if(args.Length==1&&Directory.Exists(args[0]))Choose(null,args[0]);else Choose(args,null);};
 }
 bool chosen;
 public string[] Group;
 public void Rescan(){
 if(folder!=null)Choose(null,folder);
 else if(Group!=null){var sources=Group;Choose(TreeScan.Expand(sources),null);Group=sources;}
 }
 public void Choose(string[] paths,string dir){Group=null;chosen=true;
 cache.Clear();watch.Checked=false;folder=dir;files=paths==null?null:paths.Where(f=>f.EndsWith(".gcode.3mf",StringComparison.OrdinalIgnoreCase)).ToArray();watch.Enabled=dir!=null;RefreshRows(false,false);}
 Dictionary<string,string> Snapshot(){
 var snap=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
 foreach(string f in TreeScan.Files(folder))if(f.EndsWith(".gcode.3mf",StringComparison.OrdinalIgnoreCase))try{snap[f]=Stamp(f);}catch(IOException){}catch(UnauthorizedAccessException){}
 return snap;}
 async void RefreshRows(bool manual,bool tick){
 if(busy||photoBusy)return;busy=true;bar.Enabled=false;
 try{
 var selected=new HashSet<string>(list.SelectedItems.Cast<ListViewItem>().Select(i=>(string)i.Tag));
 var snap=folder==null?null:Snapshot();
 var paths=snap==null?files:snap.Keys.ToArray();
 if(tick&&snap.Count==done.Count&&snap.All(x=>done.ContainsKey(x.Key)&&done[x.Key]==x.Value)){pending.Clear();return;}
 note.Text=Loc.T("Чтение…","Reading…");
 var rows=await Task.Run(()=>paths.Select(f=>{
 string old,prev;
 bool change=tick&&(!done.TryGetValue(f,out old)||old!=snap[f]);
 bool apply=manual&&selected.Contains(f)||change&&pending.TryGetValue(f,out prev)&&prev==snap[f];
 Result cached;
 if(tick&&!change&&cache.TryGetValue(f,out cached)&&!cached.retry)return cached;
 var row=new Result(f,apply,apply&&snap!=null?snap[f]:null);
 if(tick){
 if(change&&(!apply||row.retry))row.retry=true;
 else done[f]=snap[f];
 }
 return row;}).ToArray());
 if(tick){pending=snap;foreach(var key in done.Keys.Except(paths).ToArray())done.Remove(key);}
 for(int k=0;k<rows.Length;k++)if(paths[k]!=rows[k].path&&Renamed!=null)Renamed(paths[k],rows[k].path);
 if(folder==null)files=rows.Select(x=>x.path).ToArray();
 cache.Clear();foreach(var entry in rows)cache[entry.path]=entry;
 list.BeginUpdate();list.Items.Clear();
 foreach(var row in rows){
 var item=new ListViewItem(new[]{TreeScan.Display(row.path,folder),row.time,row.detail,row.status}){Tag=row.path,ToolTipText=row.ToString().Replace("\t","\n")};
 if(row.time=="—")item.ForeColor=Color.SaddleBrown;
 list.Items.Add(item);}
 list.EndUpdate();
 note.Text=(watch.Checked?Loc.T("Автоимя включено","Auto-rename on"):Loc.T("Ручной режим","Manual mode"))+"   •   "+rows.Length+Loc.T(" файлов   •   "," files   •   ")+(folder??Loc.T("Только .gcode.3mf • выберите файлы или папку","Only .gcode.3mf • select files or a folder"))+Loc.T("\nДвойной щелчок — подробности. Без оценки при переименовании снимается только метка PT.","\nDouble-click for details. Without an estimate, renaming only removes the PT tag.");
 }catch(Exception ex){note.Text=ex.Message;}
 finally{busy=false;bar.Enabled=true;}
 }
}













