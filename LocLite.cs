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

