using System;
using System.Reflection;
using System.Linq;
using System.IO;
using System.Windows.Forms;
class Gui{
 const BindingFlags priv=BindingFlags.NonPublic|BindingFlags.Instance;
 static object Get(object o,string n){return o.GetType().GetField(n,priv).GetValue(o);}
 static void Check(bool b,string m){if(!b){Console.WriteLine("FAIL "+m);Environment.Exit(1);}}
 static void Drop(Control c,params string[] files){
 Check(c.AllowDrop,"AllowDrop");
 var d=new DataObject(DataFormats.FileDrop,files);
 var e=new DragEventArgs(d,1,5,5,DragDropEffects.Copy|DragDropEffects.Move,DragDropEffects.None);
 typeof(Control).GetMethod("OnDragEnter",priv).Invoke(c,new object[]{e});Check(e.Effect==DragDropEffects.Copy,"copy");
 typeof(Control).GetMethod("OnDragDrop",priv).Invoke(c,new object[]{e});
 }
 static void Audit(Form f){
 var b=Flatten(f).Where(c=>c.Visible&&c is Button).Select(c=>c.Text).ToArray();
 Console.WriteLine(String.Join(" • ",b));
 Check(b.Distinct().Count()==b.Length&&b.Contains("Files…")&&b.Contains("Folder…")&&b.Contains("Photo for selection…"),"unique toolbar");
 Check(f.ShowInTaskbar&&f.ShowIcon&&f.Icon!=null,"icon");
 Check(Flatten(f).Count(c=>c.ContextMenuStrip!=null)==2,"menus");
 }
 static System.Collections.Generic.IEnumerable<Control> Flatten(Control c){foreach(Control x in c.Controls){yield return x;foreach(var y in Flatten(x))yield return y;}}
 [STAThread]static int Main(){
 var asm=Assembly.LoadFrom("BL_3mf_Studio.exe");
 foreach(string name in new[]{"ProjectTime","PrintTime"}){
 var m=asm.GetType(name).GetMethod("Duration",BindingFlags.Static|BindingFlags.NonPublic);
 long[] times={1,29,30,89,90,3569,3570,86400};
 string[] expect={"00h01m","00h01m","00h01m","00h01m","00h02m","00h59m","01h00m","24h00m"};
 for(int i=0;i<times.Length;i++)Check((string)m.Invoke(null,new object[]{times[i]})==expect[i],name+" "+times[i]);}
 string root=Directory.CreateDirectory("DnD-"+Guid.NewGuid().ToString("N").Substring(0,6)).FullName;
 string a=Directory.CreateDirectory(root+@"\Разное [1]").FullName,b=Directory.CreateDirectory(root+@"\Ещё").FullName;
 string p=a+@"\Проба.3mf",x=a+@"\Кот [PT~12h00m55s] [PT-02h03m].gcode.3mf";
 File.Copy("0.3mf",p);File.Copy(p,b+@"\Второй.3mf");
 File.Copy("1.3mf",x);
 var timer=new Timer{Interval=300};int n=0,step=0;
 int runs=Directory.GetDirectories("Runs").Length;
 timer.Tick+=(o,e)=>{
 Check(++n<50,"timeout");
 var f=Application.OpenForms.Cast<Form>().FirstOrDefault(t=>t.GetType().Name=="ProjectTime");if(f==null)return;
 var q=Get(f,"quick");if((bool)Get(q,"busy"))return;
 var l=(ListView)Get(f,"table");var r=(ListView)Get(q,"list");var hint=(Label)Get(f,"hint");
 switch(step++){
 case 0:using(var bmp=new System.Drawing.Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,f.ClientRectangle);using(var clip=bmp.Clone(new System.Drawing.Rectangle(0,0,Math.Min(bmp.Width,1190),185),bmp.PixelFormat))clip.Save("ui-"+File.ReadAllText("language.txt").Trim()+".png");}if(File.ReadAllText("language.txt").Trim()=="ru"){Environment.Exit(0);}Audit(f);Drop(l,a,b,p,x,Path.GetFullPath("Test.cs"));Console.WriteLine(hint.Text);break;
 case 1:Check(l.Items.Count==2&&r.Items.Count==1&&r.Items[0].SubItems[1].Text=="00h01m","mixed");Drop(f,x);break;
 case 2:Audit(f);Check(r.Visible,"export tab");Drop(r,a);break;
 case 3:Check(l.Items.Count==1&&r.Items.Count==1&&((CheckBox)Get(f,"monitor")).Enabled&&((CheckBox)Get(q,"watch")).Enabled,"folder");
 Drop(r,p);break;
 case 4:Check(l.Visible&&l.Items.Count==1,"project tab");Drop(l,Path.GetFullPath("Test.cs"));Check(hint.Text.Contains("No accessible"),"bad");
 var type=q.GetType().GetNestedType("Result",BindingFlags.NonPublic);
 var result=Activator.CreateInstance(type,new object[]{x,true,null});
 Console.WriteLine(result);Check(File.Exists(a+@"\Кот [PT-00h01m].gcode.3mf"),"export name");
 Check(Directory.GetDirectories("Runs").Length==runs&&Get(f,"active")==null,"no slice");
 timer.Stop();Console.WriteLine("GUI PASS");f.Close();break;
 }};
 timer.Start();asm.EntryPoint.Invoke(null,new object[]{new string[0]});return step==5?0:1;
 }}





