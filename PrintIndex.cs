using System;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
static class PrintIndex {
 static readonly string Root=Loc.IndexPath();
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern void SHChangeNotify(int e,uint flags,string f,IntPtr unused);
 static byte[] Read(Stream f,long pos,int n){
 byte[] b=new byte[n]; f.Position=pos;
 for(int i=0;i<n;){int r=f.Read(b,i,n-i);if(r<=0)throw new EndOfStreamException();i+=r;}return b;}
 static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","");}
 static string Fingerprint(Stream f){
 long len=f.Length;if(len<52||len>=uint.MaxValue)throw new InvalidDataException("ZIP64");
 byte[] head=Read(f,0,(int)Math.Min(len,4096));
 if(BitConverter.ToUInt32(head,0)!=0x04034b50)throw new InvalidDataException();
 int n=(int)Math.Min(65557,len);byte[] tail=Read(f,len-n,n);
 for(int i=n-22;i>=0;i--){
 if(BitConverter.ToUInt32(tail,i)!=0x06054b50||i+22+BitConverter.ToUInt16(tail,i+20)!=n)continue;
 uint off=BitConverter.ToUInt32(tail,i+16),size=BitConverter.ToUInt32(tail,i+12);
 if(size<46||off<30||len-off>1048576||off+(long)size!=len-n+i||BitConverter.ToUInt32(tail,i+4)!=0)continue;
 byte[] cd=Read(f,off,(int)(len-off));
 if(BitConverter.ToUInt32(cd,0)!=0x02014b50)continue;
 using(var sha=SHA256.Create()){
 var l=BitConverter.GetBytes(len);sha.TransformBlock(l,0,8,l,0);sha.TransformBlock(head,0,head.Length,head,0);
 sha.TransformFinalBlock(cd,0,cd.Length);return Hex(sha.Hash);}
 }
 throw new InvalidDataException(Loc.T("Нет каталога ZIP или индекс больше 1 МиБ","Missing ZIP directory or index over 1 MiB"));}
 static bool Put(string file,byte[] data){
 if(File.Exists(file)&&Convert.ToBase64String(File.ReadAllBytes(file))==Convert.ToBase64String(data))return false;
 string tmp=file+"."+Guid.NewGuid().ToString("N");
 try{File.WriteAllBytes(tmp,data);if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);return true;}
 finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 static string Save(Stream f,string file,byte[] data,string full){

 Directory.CreateDirectory(Root);
 string key=Fingerprint(f);
 if(full==null){f.Position=0;using(var h=SHA256.Create())full=Hex(h.ComputeHash(f));}
 Put(Path.Combine(Root,"F"+full.Replace("-","").ToUpperInvariant()+".ptx"),data);
 if(Put(Path.Combine(Root,key+".ptx"),data))SHChangeNotify(0x2000,5|0x2000,file,IntPtr.Zero);
 return "";
 }
 public static string Record(Stream f,string file,long seconds,int kind,string full=null){
 try{
 if(Root==null||seconds<=0||seconds>315360000)return "";
 var data=new byte[12];BitConverter.GetBytes(0x31585450).CopyTo(data,0);BitConverter.GetBytes((int)seconds).CopyTo(data,4);BitConverter.GetBytes(kind).CopyTo(data,8);
 return Save(f,file,data,full);
 }catch(Exception e){return Loc.T(" • Индекс: "," • Index: ")+e.Message;}}
 public static void Photo(Stream f,string file,string before,string after){
 try{
 if(Root==null||before.Length!=64||after.Length!=64)return;
 string old=Path.Combine(Root,"F"+before.ToUpperInvariant()+".ptx");
 if(!File.Exists(old)||new FileInfo(old).Length!=12)return;
 Save(f,file,File.ReadAllBytes(old),after);
 }catch(IOException){}catch(UnauthorizedAccessException){}
 }
}

