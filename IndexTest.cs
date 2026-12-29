using System;
using System.IO;
using System.Reflection;
class IndexTest{
 static void Main(){
 var t=Assembly.LoadFrom("BL_3mf_Studio.exe").GetType("PrintIndex");
 t.GetField("Root",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,Path.GetFullPath(@"BL_3mf_Studio\Index"));
 foreach(int n in new[]{600,60,5,99}){
 string file=Path.GetFullPath(n+".3mf");
 using(var f=File.OpenRead(file)){
 var err=(string)t.GetMethod("Record").Invoke(null,new object[]{f,file,(long)n*60,n==60?2:n==5?3:1,null});
 if(err!="")throw new Exception(err);}
 }
 File.Copy("0.3mf","99.3mf",true);
 }
}
