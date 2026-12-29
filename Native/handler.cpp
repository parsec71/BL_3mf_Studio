#include <windows.h>
#include <shlobj.h>
#include <propsys.h>
#include <bcrypt.h>
#include <string.h>
inline void* operator new(size_t,void*p){return p;}
const GUID cls={0x1f861669,0x1a33,0x47c7,{0xb7,0x53,0x81,0xab,0x38,0x15,0x6d,0x9d}};
const GUID fmt={0xbabfa572,0xfdbd,0x42d7,{0xab,0x69,0xa0,0x33,0x5d,0x15,0x49,0x60}};
#ifndef TEST
static LONG live;
static DWORD d(BYTE*p){DWORD x;memcpy(&x,p,4);return x;}
static bool readAt(IStream*s, LONGLONG pos, BYTE*b,ULONG n){
 LARGE_INTEGER a;a.QuadPart=pos;ULONG got=0;
 return SUCCEEDED(s->Seek(a,0,NULL))&&SUCCEEDED(s->Read(b,n,&got))&&got==n;
}
static void lookup(IStream*s,BYTE*b,DWORD*out){
 STATSTG st={};if(FAILED(s->Stat(&st,STATFLAG_NONAME)))return;
 ULONGLONG l=st.cbSize.QuadPart;if(l<52||l>=0xffffffff)return;
 DWORD n=l<65557?l:65557,h=l<4096?l:4096;
 BYTE*t=b+4096;
 if(!readAt(s,0,b,h)||d(b)!=0x04034b50||!readAt(s,l-n,t,n))return;
 int i=n-22;for(;i>=0;i--)if(d(t+i)==0x06054b50&&i+22+(d(t+i+18)>>16)==n)break;
 if(i<0)return;
 DWORD off=d(t+i+16),size=d(t+i+12);
 if(off<30||size<46||l-off>1048576||off+(ULONGLONG)size!=l-n+i||d(t+i+4)||!readAt(s,off,t,l-off)||d(t)!=0x02014b50)return;
 BYTE hash[32];BCRYPT_ALG_HANDLE a=NULL;BCRYPT_HASH_HANDLE k=NULL;
 if(BCryptOpenAlgorithmProvider(&a,BCRYPT_SHA256_ALGORITHM,NULL,0))return;
 bool ok=!BCryptCreateHash(a,&k,NULL,0,NULL,0,0)&&!BCryptHashData(k,(BYTE*)&l,8,0)&&!BCryptHashData(k,b,h,0)&&!BCryptHashData(k,t,l-off,0)&&!BCryptFinishHash(k,hash,32,0);
 if(k)BCryptDestroyHash(k);BCryptCloseAlgorithmProvider(a,0);if(!ok)return;
 WCHAR path[512]={};
#ifdef TEST_INDEX
 if(!GetEnvironmentVariableW(L"TEST_INDEX",path,260)||lstrlenW(path)>255)return;
#else
 if(FAILED(SHGetFolderPathW(NULL,CSIDL_LOCAL_APPDATA,NULL,SHGFP_TYPE_CURRENT,path)))return;
#endif
 lstrcatW(path,L"\\BL_3mf_Studio\\Index\\");
 WCHAR*p=path+lstrlenW(path);for(auto x:hash){*p++=L"0123456789ABCDEF"[x>>4];*p++=L"0123456789ABCDEF"[x&15];}lstrcpyW(p,L".ptx");
 HANDLE f=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_DELETE,NULL,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,NULL);
 if(f==INVALID_HANDLE_VALUE)return;
 DWORD got=0,r[4]={};ok=GetFileType(f)==FILE_TYPE_DISK&&ReadFile(f,r,13,&got,NULL)&&got==12;CloseHandle(f);
 if(ok&&r[0]==0x31585450&&r[1]&&r[1]<=315360000&&r[2]>=1&&r[2]<=3){out[0]=r[1];out[1]=r[2];}
}
#define HR HRESULT STDMETHODCALLTYPE
#define REFCOUNT LONG refs=1; ULONG STDMETHODCALLTYPE AddRef(){return InterlockedIncrement(&refs);} ULONG STDMETHODCALLTYPE Release(){LONG r=InterlockedDecrement(&refs);if(!r){HeapFree(GetProcessHeap(),0,this);InterlockedDecrement(&live);}return r;}
struct Store final:IPropertyStore,IInitializeWithStream,IPropertyStoreCapabilities{
 REFCOUNT
 LONG ready=0;DWORD val[2]={};
 HR QueryInterface(REFIID id,void**v){
 if(!v)return E_POINTER;*v=NULL;
 if(id==IID_IUnknown||id==__uuidof(IPropertyStore))*v=(IPropertyStore*)this;
 else if(id==__uuidof(IInitializeWithStream))*v=(IInitializeWithStream*)this;
 else if(id==__uuidof(IPropertyStoreCapabilities))*v=(IPropertyStoreCapabilities*)this;
 else return E_NOINTERFACE;AddRef();return S_OK;}
 HR Initialize(IStream*s,DWORD){if(!s)return E_POINTER;if(InterlockedExchange(&ready,1))return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
 BYTE*b=(BYTE*)HeapAlloc(GetProcessHeap(),0,1048576+4096);if(!b)return E_OUTOFMEMORY;
 lookup(s,b,val);HeapFree(GetProcessHeap(),0,b);return S_OK;}
 HR GetCount(DWORD*c){if(!c)return E_POINTER;*c=val[1]?2:0;return S_OK;}
 HR GetAt(DWORD i,PROPERTYKEY*p){if(!p)return E_POINTER;if(!val[1]||i>=2)return E_INVALIDARG;*p={fmt,i+2};return S_OK;}
 HR GetValue(REFPROPERTYKEY key,PROPVARIANT*v){
 if(!v)return E_POINTER;PropVariantInit(v);if(!val[1]||key.fmtid!=fmt)return S_OK;
 if(key.pid==2){DWORD m=(val[0]+30)/60;v->vt=VT_UI8;v->uhVal.QuadPart=(m?m:1)*600000000ULL;}
 if(key.pid==3){LPCWSTR src=val[1]==1?L"Orca PT-":val[1]==2?(PRIMARYLANGID(GetUserDefaultUILanguage())==LANG_RUSSIAN?L"Справочно PT~":L"Estimate PT~"):L"G-code";
 auto p=(LPWSTR)CoTaskMemAlloc((lstrlenW(src)+1)*2);if(!p)return E_OUTOFMEMORY;lstrcpyW(p,src);v->vt=VT_LPWSTR;v->pwszVal=p;}
 return S_OK;}
 HR SetValue(REFPROPERTYKEY,REFPROPVARIANT){return STG_E_ACCESSDENIED;}
 HR Commit(){return STG_E_ACCESSDENIED;}
 HR IsPropertyWritable(REFPROPERTYKEY){return S_FALSE;}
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
