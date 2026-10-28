#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shobjidl.h>
#include <shlwapi.h>
#include <shlguid.h>
#include <exdisp.h>
#include <servprov.h>
#include <new>
#include <string>

// Windows 11 activates this class in its COM surrogate, outside Explorer.
static const CLSID CommandId={0x6bdf3cb2,0xf590,0x4b09,{0x8a,0x3b,0x93,0x20,0xca,0x64,0xc3,0xe9}};
static const CLSID MusicCommandId={0x6bdf3cb3,0xf590,0x4b09,{0x8a,0x3b,0x93,0x20,0xca,0x64,0xc3,0xe9}};
static const CLSID SfxCommandId={0x6bdf3cb4,0xf590,0x4b09,{0x8a,0x3b,0x93,0x20,0xca,0x64,0xc3,0xe9}};
static HMODULE module;
static LONG objects=0,locks=0;
static HRESULT CopyString(const std::wstring& value,PWSTR* result){
    if(!result)return E_POINTER;*result=(PWSTR)CoTaskMemAlloc((value.size()+1)*sizeof(wchar_t));
    if(!*result)return E_OUTOFMEMORY;memcpy(*result,value.c_str(),(value.size()+1)*sizeof(wchar_t));return S_OK;
}
static std::wstring ApplicationPath(){
    wchar_t path[32768];DWORD length=GetModuleFileNameW(module,path,32768);if(!length||length==32768)return L"";
    std::wstring value(path);size_t pos=value.find_last_of(L"\\/");if(pos==std::wstring::npos)return L"";value.resize(pos);
    pos=value.find_last_of(L"\\/");if(pos==std::wstring::npos)return L"";value.resize(pos+1);return value+L"小鹿的妙妙工具箱.exe";
}
static bool Supported(PCWSTR path){
    PCWSTR extension=PathFindExtensionW(path);
    const wchar_t* types[]={L".wav",L".mp3",L".aac",L".m4a",L".flac",L".aif",L".aiff",L".ogg",L".wma",L".mp4",L".mov",L".mxf",L".avi",L".mkv",L".m4v",L".webm",L".mpg",L".mpeg",L".mts",L".m2ts",L".braw",L".r3d",L".png",L".jpg",L".jpeg",L".tif",L".tiff",L".bmp",L".exr",L".dpx",L".cin",L".heic"};
    for(auto type:types)if(!_wcsicmp(type,extension))return true;return false;
}
static HRESULT SingleFile(IShellItemArray* items,PWSTR* path){
    if(!path)return E_POINTER;*path=nullptr;if(!items)return E_INVALIDARG;
    DWORD count=0;HRESULT hr=items->GetCount(&count);if(FAILED(hr)||count!=1)return E_INVALIDARG;
    IShellItem* item=nullptr;hr=items->GetItemAt(0,&item);if(FAILED(hr))return hr;
    SFGAOF attributes=0;hr=item->GetAttributes(SFGAO_FILESYSTEM|SFGAO_FOLDER,&attributes);
    if(SUCCEEDED(hr)&&((attributes&SFGAO_FOLDER)||!(attributes&SFGAO_FILESYSTEM)))hr=E_INVALIDARG;
    if(SUCCEEDED(hr))hr=item->GetDisplayName(SIGDN_FILESYSPATH,path);item->Release();
    if(SUCCEEDED(hr)&&!Supported(*path)){CoTaskMemFree(*path);*path=nullptr;return E_INVALIDARG;}return hr;
}
class Command final:public IExplorerCommand {
    LONG refs=1;int category;
public:
    Command(int kind):category(kind){InterlockedIncrement(&objects);}~Command(){InterlockedDecrement(&objects);}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** result) override{
        if(!result)return E_POINTER;*result=nullptr;if(id==IID_IUnknown||id==IID_IExplorerCommand){*result=static_cast<IExplorerCommand*>(this);AddRef();return S_OK;}return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release() override{LONG count=InterlockedDecrement(&refs);if(!count)delete this;return count;}
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray*,PWSTR* title) override{return CopyString(category==1?L"添加到达芬奇音乐":category==2?L"添加到达芬奇音效":L"添加到达芬奇",title);}
    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*,PWSTR* icon) override{return CopyString(L"\""+ApplicationPath()+L"\",0",icon);}
    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*,PWSTR* tip) override{if(tip)*tip=nullptr;return E_NOTIMPL;}
    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* id) override{if(!id)return E_POINTER;*id=category==1?MusicCommandId:category==2?SfxCommandId:CommandId;return S_OK;}
    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray* items,BOOL,EXPCMDSTATE* state) override{
        if(!state)return E_POINTER;PWSTR path=nullptr;*state=SUCCEEDED(SingleFile(items,&path))?ECS_ENABLED:ECS_HIDDEN;CoTaskMemFree(path);return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* items,IBindCtx*) override{
        PWSTR path=nullptr;HRESULT hr=SingleFile(items,&path);if(FAILED(hr))return hr;
        std::wstring flag=category==1?L"--import-music":category==2?L"--import-sfx":L"--import-media";
        std::wstring exe=ApplicationPath(),args=L"\""+exe+L"\" "+flag+L" \""+path+L"\"";CoTaskMemFree(path);
        STARTUPINFOW start={sizeof(start)};PROCESS_INFORMATION process={};
        if(!CreateProcessW(exe.c_str(),&args[0],nullptr,nullptr,FALSE,0,nullptr,nullptr,&start,&process))return HRESULT_FROM_WIN32(GetLastError());
        CloseHandle(process.hThread);CloseHandle(process.hProcess);return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags) override{if(!flags)return E_POINTER;*flags=ECF_DEFAULT;return S_OK;}
    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** commands) override{if(commands)*commands=nullptr;return E_NOTIMPL;}
};
class Factory final:public IClassFactory {
    LONG refs=1;int category;
public:
    Factory(int kind):category(kind){InterlockedIncrement(&objects);}~Factory(){InterlockedDecrement(&objects);}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** result) override{if(!result)return E_POINTER;*result=nullptr;if(id==IID_IUnknown||id==IID_IClassFactory){*result=static_cast<IClassFactory*>(this);AddRef();return S_OK;}return E_NOINTERFACE;}
    ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release() override{LONG count=InterlockedDecrement(&refs);if(!count)delete this;return count;}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer,REFIID id,void** result) override{if(outer)return CLASS_E_NOAGGREGATION;auto command=new(std::nothrow) Command(category);if(!command)return E_OUTOFMEMORY;HRESULT hr=command->QueryInterface(id,result);command->Release();return hr;}
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override{if(lock)InterlockedIncrement(&locks);else InterlockedDecrement(&locks);return S_OK;}
};
extern "C" __declspec(dllexport) HRESULT __stdcall DllGetClassObject(REFCLSID clsid,REFIID iid,void** result){
    if(!result)return E_POINTER;*result=nullptr;int category=clsid==CommandId?0:clsid==MusicCommandId?1:clsid==SfxCommandId?2:-1;if(category<0)return CLASS_E_CLASSNOTAVAILABLE;
    auto factory=new(std::nothrow) Factory(category);if(!factory)return E_OUTOFMEMORY;HRESULT hr=factory->QueryInterface(iid,result);factory->Release();return hr;
}
extern "C" __declspec(dllexport) HRESULT __stdcall DllCanUnloadNow(){return objects==0&&locks==0?S_OK:S_FALSE;}
// The hotkey uses the same selection rules, without sending Ctrl+C or changing the clipboard.
extern "C" __declspec(dllexport) HRESULT __stdcall GetSelectedExplorerFile(HWND foreground,PWSTR* result){
    if(!result)return E_POINTER;*result=nullptr;if(foreground!=GetForegroundWindow())return E_ABORT;
    wchar_t className[64];GetClassNameW(foreground,className,64);
    if(wcscmp(className,L"CabinetWClass")&&wcscmp(className,L"ExploreWClass"))return E_INVALIDARG;
    HWND activeTab=FindWindowExW(foreground,nullptr,L"ShellTabWindowClass",nullptr);
    IShellWindows* windows=nullptr;HRESULT hr=CoCreateInstance(CLSID_ShellWindows,nullptr,CLSCTX_LOCAL_SERVER,IID_PPV_ARGS(&windows));if(FAILED(hr))return hr;
    LONG count=0;windows->get_Count(&count);HRESULT found=E_FAIL;
    for(LONG i=0;i<count;i++){
        VARIANT index;VariantInit(&index);index.vt=VT_I4;index.lVal=i;IDispatch* dispatch=nullptr;
        if(FAILED(windows->Item(index,&dispatch))||!dispatch)continue;
        IWebBrowserApp* web=nullptr;hr=dispatch->QueryInterface(IID_PPV_ARGS(&web));
        SHANDLE_PTR window=0;if(web){web->get_HWND(&window);web->Release();}
        if(FAILED(hr)||(HWND)window!=foreground){dispatch->Release();continue;}
        IServiceProvider* services=nullptr;IShellBrowser* browser=nullptr;IShellView* view=nullptr;IFolderView2* folderView=nullptr;IShellItemArray* selection=nullptr;
        hr=dispatch->QueryInterface(IID_PPV_ARGS(&services));
        if(SUCCEEDED(hr))hr=services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser));
        HWND tab=nullptr;if(browser)browser->GetWindow(&tab);
        if(SUCCEEDED(hr)&&activeTab&&tab!=activeTab)hr=E_ABORT;
        if(SUCCEEDED(hr))hr=browser->QueryActiveShellView(&view);
        if(SUCCEEDED(hr))hr=view->QueryInterface(IID_PPV_ARGS(&folderView));
        if(SUCCEEDED(hr))hr=folderView->GetSelection(FALSE,&selection);
        if(SUCCEEDED(hr))hr=SingleFile(selection,result);
        if(selection)selection->Release();if(folderView)folderView->Release();if(view)view->Release();if(browser)browser->Release();if(services)services->Release();dispatch->Release();
        if(SUCCEEDED(hr)){found=hr;break;}
    }
    windows->Release();if(foreground!=GetForegroundWindow()){CoTaskMemFree(*result);*result=nullptr;return E_ABORT;}return found;
}
BOOL WINAPI DllMain(HINSTANCE instance,DWORD reason,LPVOID){if(reason==DLL_PROCESS_ATTACH){module=instance;DisableThreadLibraryCalls(instance);}return TRUE;}

