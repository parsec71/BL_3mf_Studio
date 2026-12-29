using System;
using System.IO;
using System.Windows.Forms;
using System.Linq;
using System.Drawing;
partial class ProjectTime {
 void SettingsWindow(){
 var win=new Form{Text=Loc.T("Настройки","Settings")+" • BL_3mf_Studio",ClientSize=new Size(680,330),Font=Font,StartPosition=FormStartPosition.CenterParent};
 string[] names={"printer","orca","viewer","python","workdir"};
 string[] titles={Loc.T("Модель (точно)","Exact printer model"),"Orca CLI","G-code viewer","Python 3.12",Loc.T("Рабочая папка","Work folder")};
 string[] files={"","orca-slicer.exe","prusa-gcodeviewer.exe","python.exe",""};
 var inputs=new TextBox[5];
 var note=new Label{Left=12,Top=218,Width=650,Height=63,Text=Loc.T("Только доверенные локальные программы. Другие модели принтеров экспериментальные. Изменения сохраняются рядом с EXE.","Use trusted local tools only. Other printers are experimental. Changes are saved beside the EXE.")};
 win.Controls.Add(note);
 for(int n=0;n<5;n++){
 int i=n,y=14+40*i;
 win.Controls.Add(new Label{Text=titles[i],Left=10,Top=y+4,Width=166});
 inputs[i]=new TextBox{Left=181,Top=y,Width=435,Text=Loc.Setting(names[i],i==0?"Anycubic Kobra S1 Max":i==1?orca:"")};
 win.Controls.Add(inputs[i]);if(i==0)continue;
 var pick=new Button{Text="…",Top=y-1,Left=620,Width=44,Height=30};
 pick.Click+=(o,e)=>{if(i==4){using(var d=new FolderBrowserDialog()){if(d.ShowDialog(win)==DialogResult.OK)inputs[i].Text=d.SelectedPath;}}
 else using(var d=new OpenFileDialog{Filter=files[i]+"|"+files[i]}){if(d.ShowDialog(win)==DialogResult.OK)inputs[i].Text=d.FileName;}};
 win.Controls.Add(pick);}
 var save=new Button{Text=Loc.T("Сохранить","Save"),Top=284,Left=529,Width=135,Height=34};
 save.Click+=(o,e)=>{try{
 if(active!=null||jobs.Any(j=>j.queued)||monitor.Checked||writing)throw new IOException(Loc.T("Остановите очередь и наблюдение.","Stop the queue and monitoring."));
 for(int i=0;i<5;i++){
 string v=inputs[i].Text.Trim();
 if(i==0&&v.Length==0)throw new IOException(titles[i]);
 if(i>0&&v.Length>0&&(v.Length<3||v[1]!=':'||v[2]!='\\'||(i==4?!Directory.Exists(v):(!File.Exists(v)||!String.Equals(Path.GetFileName(v),files[i],StringComparison.OrdinalIgnoreCase)))))throw new IOException(titles[i]+" • "+files[i]);
 }
 foreach(var job in jobs)job.Clear(Loc.T("Изменены настройки","Settings changed"));
 for(int i=0;i<5;i++){
 string v=inputs[i].Text.Trim(),p=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,names[i]+".txt");
 if(v.Length>0)File.WriteAllText(p,v);else if(File.Exists(p))File.Delete(p);}
 orca=Loc.Setting("orca",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"OrcaSlicer\orca-slicer.exe"));
 note.Text=Loc.T("Сохранено. Перезапустите программу.","Saved. Restart Studio.");Details();
 }catch(Exception exc){note.Text=exc.Message;}};
 win.Controls.Add(save);win.Show(this);
 }
}
