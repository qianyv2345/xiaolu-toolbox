#include <windows.h>
#include <shobjidl.h>
#include <shlguid.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <stdio.h>
static int checks=0;
void Check(bool ok,const char* message){if(!ok){printf("FAIL %s\n",message);ExitProcess(1);}printf("PASS %s\n",message);checks++;}
typedef HRESULT (WINAPI *GetClass)(REFCLSID,REFIID,void**);
typedef HRESULT (WINAPI *CanUnload)();
IShellItemArray* Items(PCWSTR one,PCWSTR two=nullptr){
 PIDLIST_ABSOLUTE ids[2]={};Check(SUCCEEDED(SHParseDisplayName(one,nullptr,&ids[0],0,nullptr)),"parse fixture shell item");
 UINT count=1;if(two){Check(SUCCEEDED(SHParseDisplayName(two,nullptr,&ids[1],0,nullptr)),"parse second shell item");count=2;}
 IShellItemArray* result=nullptr;HRESULT hr=SHCreateShellItemArrayFromIDLists(count,(PCIDLIST_ABSOLUTE*)ids,&result);CoTaskMemFree(ids[0]);CoTaskMemFree(ids[1]);Check(SUCCEEDED(hr),"create selection array");return result;
}
int wmain(int argc,wchar_t** argv){
 Check(argc==5,"DLL and fixture arguments");CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
 HMODULE dll=LoadLibraryW(argv[1]);Check(dll!=nullptr,"load x64 native shell DLL without additional runtime");
 auto get=(GetClass)GetProcAddress(dll,"DllGetClassObject");auto unload=(CanUnload)GetProcAddress(dll,"DllCanUnloadNow");Check(get&&unload,"COM factory exports");
 CLSID id={0x6bdf3cb2,0xf590,0x4b09,{0x8a,0x3b,0x93,0x20,0xca,0x64,0xc3,0xe9}};IClassFactory* factory=nullptr;
 Check(unload()==S_OK,"unloaded object count");Check(SUCCEEDED(get(id,IID_PPV_ARGS(&factory))),"native class factory");
 IExplorerCommand* command=nullptr;Check(SUCCEEDED(factory->CreateInstance(nullptr,IID_PPV_ARGS(&command))),"native IExplorerCommand interface");
 PWSTR title=nullptr;Check(SUCCEEDED(command->GetTitle(nullptr,&title))&&!wcscmp(title,L"添加到达芬奇"),"Chinese first-layer title");CoTaskMemFree(title);
 PWSTR icon=nullptr;Check(SUCCEEDED(command->GetIcon(nullptr,&icon))&&icon,"menu exposes icon location");
 wchar_t iconPath[32768];wcscpy_s(iconPath,icon);int iconIndex=PathParseIconLocationW(iconPath);HICON large=nullptr,small=nullptr;
 Check(ExtractIconExW(iconPath,iconIndex,&large,&small,1)>0&&small,"menu icon resolves to an actual toolbox icon");if(large)DestroyIcon(large);if(small)DestroyIcon(small);CoTaskMemFree(icon);
 EXPCMDSTATE state;Check(SUCCEEDED(command->GetState(nullptr,FALSE,&state))&&state==ECS_HIDDEN,"empty selection hidden");
 auto audio=Items(argv[2]);command->GetState(audio,FALSE,&state);Check(state==ECS_ENABLED,"single WAV available");
 auto text=Items(argv[3]);command->GetState(text,FALSE,&state);Check(state==ECS_HIDDEN,"unsupported file hidden");
 auto folder=Items(argv[4]);command->GetState(folder,FALSE,&state);Check(state==ECS_HIDDEN,"folder hidden");
 auto multiple=Items(argv[2],argv[3]);command->GetState(multiple,FALSE,&state);Check(state==ECS_HIDDEN,"multiple selection hidden");
 Check(FAILED(command->Invoke(multiple,nullptr)),"multiple selection cannot invoke");
 Check(SUCCEEDED(command->Invoke(audio,nullptr)),"invoke isolated receiver, no Resolve access");
 audio->Release();text->Release();folder->Release();multiple->Release();command->Release();factory->Release();Check(unload()==S_OK,"COM object references released");
 for(int kind=1;kind<=2;kind++){
  CLSID categoryId=id;categoryId.Data1+=kind;IClassFactory* categorizedFactory=nullptr;IExplorerCommand* categorized=nullptr;
  Check(SUCCEEDED(get(categoryId,IID_PPV_ARGS(&categorizedFactory))),"categorized native class factory");
  Check(SUCCEEDED(categorizedFactory->CreateInstance(nullptr,IID_PPV_ARGS(&categorized))),"categorized command interface");
  PWSTR categoryTitle=nullptr;categorized->GetTitle(nullptr,&categoryTitle);Check(!wcscmp(categoryTitle,kind==1?L"添加到达芬奇音乐":L"添加到达芬奇音效"),"categorized menu title");CoTaskMemFree(categoryTitle);
  auto categoryAudio=Items(argv[2]);categorized->GetState(categoryAudio,FALSE,&state);Check(state==ECS_ENABLED,"categorized single audio enabled");
  Check(SUCCEEDED(categorized->Invoke(categoryAudio,nullptr)),"invoke categorized isolated receiver");categoryAudio->Release();categorized->Release();categorizedFactory->Release();
 }
 Check(unload()==S_OK,"categorized references released");FreeLibrary(dll);CoUninitialize();printf("PASS %d native shell checks\n",checks);return 0;
}

