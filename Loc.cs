using System;
using System.IO;
using System.Windows.Forms;
using System.Globalization;
using System.Threading;
internal static class Loc {
 static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
 static readonly string Pref=Path.Combine(Base,"language.txt");
 static bool Read(){try{return File.ReadAllText(Pref).Trim()=="en";}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
 public static readonly bool English=Read();
 public static string T(string ru,string en){return English?en:ru;}
 public static void Init(){
 var ui=new CultureInfo(English?"en-US":"ru-RU");
 Thread.CurrentThread.CurrentUICulture=ui;CultureInfo.DefaultThreadCurrentUICulture=ui;
 }
 public static string Setting(string name,string fallback){
 string f=Path.Combine(Base,name+".txt");return File.Exists(f)?File.ReadAllText(f).Trim():fallback;}
 public static string Work{get{var p=Setting("workdir",Base);if(!Path.IsPathRooted(p)||!Directory.Exists(p))throw new IOException("workdir.txt");return p;}}
 public static string IndexPath(){
 if(!File.Exists(Path.Combine(Base,"explorer.enabled")))return null;
 return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BL_3mf_Studio","Index");}
 public static void Save(bool en){File.WriteAllText(Pref,en?"en":"ru");}
}
partial class ProjectTime {
 void BuildLanguage(){
 var strip=new StatusStrip{SizingGrip=false,Dock=DockStyle.Bottom};
 var label=new ToolStripStatusLabel{Spring=true,TextAlign=System.Drawing.ContentAlignment.MiddleLeft,Text=Loc.T("Язык интерфейса","Interface language")};
 var lang=new ToolStripDropDownButton(Loc.English?"English":"Русский");
 Action<bool> choose=en=>{
 try{
 Loc.Save(en);lang.Text=en?"English":"Русский";
 label.Text=en==Loc.English?Loc.T("Язык интерфейса","Interface language"):(en?"English selected. Restart Studio to apply.":"Русский выбран. Перезапустите Studio для применения.");
 }catch(Exception e){label.Text=Loc.T("Не удалось сохранить язык. ","Cannot save language. ")+e.Message;}
 };
 lang.DropDownItems.Add("Русский",null,(o,e)=>choose(false));
 lang.DropDownItems.Add("English",null,(o,e)=>choose(true));
 strip.Items.Add(label);strip.Items.Add(new ToolStripButton(Loc.T("Настройки…","Settings…"),null,(o,e)=>SettingsWindow()));strip.Items.Add(lang);Controls.Add(strip);strip.SendToBack();
 }
}
