#define TEST
#include "handler.cpp"
#include <shlwapi.h>
#include <propvarutil.h>
#include <stdio.h>
#define CHECK(x) if(!(x)){printf("FAIL %d\n",__LINE__);return 1;}
int wmain(int n,wchar_t**args){
 SetConsoleOutputCP(65001);CoInitialize(NULL);
 auto dll=LoadLibraryW(L".\\PrintProperty.dll");CHECK(dll)
 auto get=(decltype(&DllGetClassObject))GetProcAddress(dll,"DllGetClassObject");CHECK(get)
 IClassFactory*f=NULL;CHECK(!get(cls,IID_IClassFactory,(void**)&f))
 PROPVARIANT sorted[100]={};int count=0;
 for(int i=1;i<n&&i<100;i++){
 IStream*s=NULL;CHECK(!SHCreateStreamOnFileW(args[i],STGM_READ|STGM_SHARE_DENY_NONE,&s))
 IInitializeWithStream*a;CHECK(!f->CreateInstance(NULL,__uuidof(IInitializeWithStream),(void**)&a))
 CHECK(!a->Initialize(s,STGM_READ))
 IPropertyStore*p;CHECK(!a->QueryInterface(__uuidof(IPropertyStore),(void**)&p))
 PROPVARIANT v={},src={};CHECK(!p->GetValue({fmt,2},&v)&&!p->GetValue({fmt,3},&src))
 CHECK(p->SetValue({fmt,2},v)==STG_E_ACCESSDENIED)
 char name[1024]={},source[100]={};WideCharToMultiByte(CP_UTF8,0,PathFindFileNameW(args[i]),-1,name,1024,NULL,NULL);
 if(v.vt){CHECK(v.vt==VT_UI8&&src.vt==VT_LPWSTR)
 WideCharToMultiByte(CP_UTF8,0,src.pwszVal,-1,source,100,NULL,NULL);
 int j=count++;while(j&&PropVariantCompareEx(sorted[j-1],v,PVCU_DEFAULT,PVCF_DEFAULT)>0){sorted[j]=sorted[j-1];j--;}sorted[j]=v;}
 printf("%s %s %llu vt=%d\n",name,source,v.uhVal.QuadPart/600000000,v.vt);
 PropVariantClear(&src);p->Release();a->Release();s->Release();}
 f->Release();CHECK(((decltype(&DllCanUnloadNow))GetProcAddress(dll,"DllCanUnloadNow"))()==S_OK)
 printf("Sorted minutes:");for(int i=0;i<count;i++)printf(" %llu",sorted[i].uhVal.QuadPart/600000000);puts("");CoUninitialize();}
