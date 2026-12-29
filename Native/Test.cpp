#define TEST
#include "Provider.cpp"
#include <stdio.h>
#define OK(x) if(!(x)){printf("ERROR %d\n",__LINE__);return 1;}
int wmain(int n,wchar_t**a){
 CoInitialize(NULL);auto m=LoadLibraryW(L".\\GCodeThumb.dll");OK(m)
 auto get=(decltype(&DllGetClassObject))GetProcAddress(m,"DllGetClassObject");OK(get)
 IClassFactory*f;OK(!get(cls,IID_IClassFactory,(void**)&f))
 for(int i=1;i<n;i++){
 IStream*s;OK(!SHCreateStreamOnFileW(a[i],STGM_READ|STGM_SHARE_DENY_NONE,&s))
 IInitializeWithStream*init;OK(!f->CreateInstance(NULL,__uuidof(IInitializeWithStream),(void**)&init))
 OK(!init->Initialize(s,STGM_READ))
 IThumbnailProvider*t;OK(!init->QueryInterface(__uuidof(IThumbnailProvider),(void**)&t))
 for(UINT cx=256;cx>=64;cx/=4){
 HBITMAP h=NULL;WTS_ALPHATYPE alpha;HRESULT hr=t->GetThumbnail(cx,&h,&alpha);
 LARGE_INTEGER z={};ULARGE_INTEGER off;OK(!s->Seek(z,1,&off)&&off.QuadPart<=1048576)
 printf("%ls %u read=%llu ",PathFindFileNameW(a[i]),cx,off.QuadPart);
 if(FAILED(hr)){OK(!h)puts("empty");continue;}
 BITMAP bm;OK(h&&GetObject(h,sizeof bm,&bm)&&bm.bmBits&&alpha==WTSAT_ARGB)
 int zero=0,semi=0,solid=0;auto b=(BYTE*)bm.bmBits;
 for(int j=0;j<bm.bmWidth*bm.bmHeight;j++,b+=4){
 OK(b[0]<=b[3]&&b[1]<=b[3]&&b[2]<=b[3])
 if(!b[3])zero++;else if(b[3]==255)solid++;else semi++;}
 printf("%ldx%ld transparent=%d semi=%d opaque=%d\n",bm.bmWidth,bm.bmHeight,zero,semi,solid);DeleteObject(h);}
 t->Release();init->Release();s->Release();}
 f->Release();OK(((decltype(&DllCanUnloadNow))GetProcAddress(m,"DllCanUnloadNow"))()==S_OK)
 CoUninitialize();}
