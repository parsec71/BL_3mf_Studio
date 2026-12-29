#include <windows.h>
#include <propsys.h>
#include <thumbcache.h>
#include <wincodec.h>
#include <shlwapi.h>
#include <wincrypt.h>
#include <string.h>
inline void* operator new(size_t,void*p){return p;}
const GUID cls={0x831ca3bf,0xb71f,0x405d,{0x91,0xba,0x54,0x82,0x73,0xe8,0x77,0x45}};
#ifndef TEST
static LONG live;
#define HR HRESULT STDMETHODCALLTYPE
#define REFCOUNT LONG refs=1; ULONG STDMETHODCALLTYPE AddRef(){return InterlockedIncrement(&refs);} ULONG STDMETHODCALLTYPE Release(){LONG r=InterlockedDecrement(&refs);if(!r){HeapFree(GetProcessHeap(),0,this);InterlockedDecrement(&live);}return r;}
template<class T>struct Hold{T*p=nullptr;~Hold(){if(p)p->Release();}};
static UINT big(BYTE*p){return UINT(p[0])<<24|UINT(p[1])<<16|UINT(p[2])<<8|p[3];}
static bool png(BYTE*b,UINT n,UINT w,UINT h){
 if(n<45||memcmp(b,"\x89PNG\r\n\x1a\n",8)||big(b+8)!=13||memcmp(b+12,"IHDR",4)||big(b+16)!=w||big(b+20)!=h)return false;
 for(UINT i=8,k=0;i+12<=n&&k++<256;){
 UINT len=big(b+i);if(len>n-i-12)return false;
 BYTE*t=b+i+4;
 if(!memcmp(t,"iCCP",4)||!memcmp(t,"zTXt",4)||!memcmp(t,"iTXt",4)||!memcmp(t,"acTL",4))return false;
 DWORD c=~0u;for(UINT j=0;j<len+4;j++){c^=t[j];for(int bit=0;bit<8;bit++)c=(c>>1)^((c&1)?0xedb88320u:0);}
 if(~c!=big(t+4+len))return false;
 i+=len+12;if(!memcmp(t,"IEND",4))return len==0&&i==n;}
 return false;
}
static HBITMAP render(BYTE*b,UINT n,UINT cx,UINT width,UINT height){
 Hold<IStream>s;s.p=SHCreateMemStream(b,n);
 Hold<IWICBitmapDecoder>d;Hold<IWICBitmapFrameDecode>fr;Hold<IWICImagingFactory>f;Hold<IWICBitmapScaler>sc;Hold<IWICFormatConverter>cv;
 UINT w,h;
 if(!s.p||FAILED(CoCreateInstance(CLSID_WICPngDecoder,NULL,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&d.p)))||
 FAILED(d.p->Initialize(s.p,WICDecodeMetadataCacheOnDemand))||FAILED(d.p->GetFrame(0,&fr.p))||FAILED(fr.p->GetSize(&w,&h))||w!=width||h!=height||
 FAILED(CoCreateInstance(CLSID_WICImagingFactory,NULL,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&f.p)))||
 FAILED(f.p->CreateFormatConverter(&cv.p))||FAILED(cv.p->Initialize(fr.p,GUID_WICPixelFormat32bppPBGRA,WICBitmapDitherTypeNone,NULL,0,WICBitmapPaletteTypeCustom)))return NULL;
 UINT m=w>h?w:h;IWICBitmapSource*src=cv.p;
 if(cx<m){w=(w*cx+m/2)/m;h=(h*cx+m/2)/m;if(!w)w=1;if(!h)h=1;
 if(FAILED(f.p->CreateBitmapScaler(&sc.p))||FAILED(sc.p->Initialize(src,w,h,WICBitmapInterpolationModeFant)))return NULL;src=sc.p;}
 BITMAPINFO info={};auto&v=info.bmiHeader;v.biSize=sizeof v;v.biWidth=w;v.biHeight=-LONG(h);v.biPlanes=1;v.biBitCount=32;
 void*bits=NULL;auto bm=CreateDIBSection(NULL,&info,DIB_RGB_COLORS,&bits,NULL,0);
 if(bm&&FAILED(src->CopyPixels(NULL,4*w,4*w*h,(BYTE*)bits))){DeleteObject(bm);return NULL;}return bm;
}
static UINT num(char*&p){UINT x=0;while(*p>='0'&&*p<='9'&&x<1000000)x=x*10+(*p++-'0');return x;}
struct Parser{
 char line[1025],base[524288];BYTE raw[393216];UINT used,len,w,h,count,best,bw,bh;BYTE saved[393216];
 bool feed(){
 line[used]=0;used=0;
 char*p=line;if(!*p)return false;
 if(*p!=';')return true;
 p++;while(*p==' ')p++;
 if(!strncmp(p,"thumbnail begin ",16)){
 if(++count>8)return true;
 p+=16;len=0;w=num(p);if(*p++!='x')return false;h=num(p);if(*p++!=' ')return false;
 UINT l=num(p);if(!*p&&w&&w<=1024&&h&&h<=1024&&l&&l<=sizeof base&&!(l%4))len=l;
 pos=0;return false;}
 if(!len)return false;
 if(!strcmp(p,"thumbnail end")){
 DWORD n=sizeof raw;
 if(pos==len&&w*h>best&&CryptStringToBinaryA(base,len,CRYPT_STRING_BASE64|CRYPT_STRING_STRICT,raw,&n,NULL,NULL)&&png(raw,n,w,h)){
 memcpy(saved,raw,n);best=w*h;bw=w;bh=h;bytes=n;}
 len=0;return false;}
 while(*p){char c=*p++;if(pos>=len||!((c>='A'&&c<='Z')||(c>='a'&&c<='z')||(c>='0'&&c<='9')||c=='+'||c=='/'||(c=='='&&pos+2>=len))){len=0;break;}base[pos++]=c;}
 return false;}
 UINT pos,bytes;
 HBITMAP read(IStream*s,UINT cx){
 char buf[8192];ULONG got;
 for(int i=0;i<128;i++){
 if(FAILED(s->Read(buf,sizeof buf,&got))||got>sizeof buf)return NULL;
 if(!got){if(used)feed();break;}
 for(ULONG j=0;j<got;j++){char c=buf[j];if(c=='\n'||c=='\r'){if(feed())goto done;}else if(!c||used==1024)goto done;else line[used++]=c;}
 }
 done:return best?render(saved,bytes,cx,bw,bh):NULL;}
};
struct Store final:IThumbnailProvider,IInitializeWithStream{
 LONG refs=1; ULONG STDMETHODCALLTYPE AddRef(){return InterlockedIncrement(&refs);} ULONG STDMETHODCALLTYPE Release(){LONG r=InterlockedDecrement(&refs);if(!r){if(stream)stream->Release();HeapFree(GetProcessHeap(),0,this);InterlockedDecrement(&live);}return r;}
 IStream*stream=NULL;
 HR QueryInterface(REFIID id,void**v){if(!v)return E_POINTER;*v=NULL;
 if(id==IID_IUnknown||id==__uuidof(IThumbnailProvider))*v=(IThumbnailProvider*)this;
 else if(id==__uuidof(IInitializeWithStream))*v=(IInitializeWithStream*)this;else return E_NOINTERFACE;AddRef();return S_OK;}
 HR Initialize(IStream*s,DWORD){if(!s)return E_POINTER;if(stream)return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);s->AddRef();stream=s;return S_OK;}
 HR GetThumbnail(UINT cx,HBITMAP*b,WTS_ALPHATYPE*a){
 if(!b||!a)return E_POINTER;*b=NULL;*a=WTSAT_UNKNOWN;if(!stream||!cx)return E_INVALIDARG;
 LARGE_INTEGER z={};if(FAILED(stream->Seek(z,0,NULL)))return E_FAIL;
 auto p=(Parser*)HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(Parser));if(!p)return E_OUTOFMEMORY;
 *b=p->read(stream,cx);HeapFree(GetProcessHeap(),0,p);if(!*b)return E_FAIL;*a=WTSAT_ARGB;return S_OK;}
};

template<class T>HRESULT make(REFIID id,void**v){
 if(!v)return E_POINTER;*v=NULL;auto mem=HeapAlloc(GetProcessHeap(),0,sizeof(T));if(!mem)return E_OUTOFMEMORY;
 InterlockedIncrement(&live);auto x=new(mem) T;HRESULT hr=x->QueryInterface(id,v);x->Release();return hr;}
struct Factory final:IClassFactory{
 REFCOUNT
 HR QueryInterface(REFIID id,void**v){if(!v)return E_POINTER;*v=NULL;if(id!=IID_IUnknown&&id!=IID_IClassFactory)return E_NOINTERFACE;*v=this;AddRef();return S_OK;}
 HR CreateInstance(IUnknown*u,REFIID id,void**v){return u?CLASS_E_NOAGGREGATION:make<Store>(id,v);}
 HR LockServer(BOOL b){InterlockedExchangeAdd(&live,b?1:-1);return S_OK;}
};
extern "C" __declspec(dllexport) HRESULT WINAPI DllGetClassObject(REFCLSID c,REFIID id,void**v){return c==cls?make<Factory>(id,v):CLASS_E_CLASSNOTAVAILABLE;}
extern "C" __declspec(dllexport) HRESULT WINAPI DllCanUnloadNow(){return live?S_FALSE:S_OK;}
#endif

