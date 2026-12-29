using System.Windows.Automation;
using System.Threading;
using System;
using System.Reflection;
using System.Linq;
using System.IO;
using System.Windows.Forms;
class Gui{
 const BindingFlags priv=BindingFlags.NonPublic|BindingFlags.Instance;
 static object Get(object o,string n){return o.GetType().GetField(n,priv|BindingFlags.Public).GetValue(o);}
 static void Check(bool b,string m){if(!b){Console.WriteLine("FAIL "+m);Environment.Exit(1);}}
 static void Drop(Control c,params string[] files){
 Check(c.AllowDrop,"AllowDrop");
 var d=new DataObject(DataFormats.FileDrop,files);
 var e=new DragEventArgs(d,1,5,5,DragDropEffects.Copy|DragDropEffects.Move,DragDropEffects.None);
 typeof(Control).GetMethod("OnDragEnter",priv).Invoke(c,new object[]{e});Check(e.Effect==DragDropEffects.Copy,"copy");
 typeof(Control).GetMethod("OnDragDrop",priv).Invoke(c,new object[]{e});
 }

 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,int cmd);

 static volatile int phase;
 static void Click(AutomationElement el){((InvokePattern)el.GetCurrentPattern(InvokePattern.Pattern)).Invoke();}

 [STAThread]static int Main(){
 Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
 var asm=Assembly.LoadFrom("BL_3mf_Studio.exe");
 string d=Directory.CreateDirectory("Dialog-"+Guid.NewGuid().ToString("N").Substring(0,6)).FullName;
 string model=d+@"\Проект [PT~01h02m33s].3mf",pic=Path.GetFullPath("example.png");File.Copy("photo.3mf",model);
 var timer=new System.Windows.Forms.Timer{Interval=300};int n=0,step=0;
 timer.Tick+=(o,e)=>{
 if(++n>110){Console.WriteLine("TIMEOUT "+step);Environment.Exit(1);}
 var f=Application.OpenForms.Cast<Form>().FirstOrDefault(t=>t.GetType().Name=="ProjectTime");if(f==null)return;
 var q=Get(f,"quick");if((bool)Get(q,"busy"))return;
 var panel=(Panel)Get(f,"surface");
 if(step==0){Drop(f,model,pic);step++;return;}
 IntPtr h=GetWindow(panel.Handle,5);if(h==IntPtr.Zero)return;
 if(step==1&&n>24){
 step++;new Thread(()=>{
 var w=AutomationElement.FromHandle(h);
 var ok=w.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"3MF verified. Ready to create a new file."));
 Check(ok!=null,"preview");Click(w.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"Create 3MF")));
 }).Start();return;}
 if(step==2&&Get(f,"lastOutput")!=null){
 string output=(string)Get(f,"lastOutput");Console.WriteLine("APP SAVED "+output);
 Check(File.Exists(output)&&output.EndsWith("_photo [PT~01h02m33s].3mf"),"output");
 Check(!(bool)Get(f,"writing"),"released");step++;timer.Stop();f.Close();}
 };
 timer.Start();asm.EntryPoint.Invoke(null,new object[]{new string[0]});return step==3?0:1;
 }}


