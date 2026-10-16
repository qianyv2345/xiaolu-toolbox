io.stdout:setvbuf('no')
local ffi=require('ffi')
ffi.cdef[[
int MultiByteToWideChar(unsigned int,unsigned long,const char*,int,wchar_t*,int);
void* CreateFileW(const wchar_t*,unsigned long,unsigned long,void*,unsigned long,unsigned long,void*);
int ReadFile(void*,void*,unsigned long,unsigned long*,void*);
int CloseHandle(void*);
int GetFileSizeEx(void*,int64_t*);
]]
local function read_utf8(path)
    local win=ffi.load('kernel32')
    local length=win.MultiByteToWideChar(65001,8,path,#path,nil,0)
    assert(length>0,'程序目录编码无效')
    local wide=ffi.new('wchar_t[?]',length+1)
    win.MultiByteToWideChar(65001,8,path,#path,wide,length)
    local h=win.CreateFileW(wide,0x80000000,7,nil,3,0x80,nil)
    assert(h~=ffi.cast('void*',-1),'无法读取程序组件：'..path)
    local size=ffi.new('int64_t[1]'); local count=ffi.new('unsigned long[1]')
    if win.GetFileSizeEx(h,size)==0 then win.CloseHandle(h); error('组件大小读取失败') end
    local n=tonumber(size[0]); local buffer=ffi.new('char[?]',n+1)
    local ok=win.ReadFile(h,buffer,n,count,nil)~=0; win.CloseHandle(h)
    assert(ok and tonumber(count[0])==n,'组件读取失败')
    return ffi.string(buffer,n):gsub('^\239\187\191','')
end
XIAOLU_READ=read_utf8
local ok,message=xpcall(function()
    local path=assert(os.getenv('XIAOLU_PAYLOAD'))..'\\bridge.lua'
    assert(loadstring(read_utf8(path),'@'..path))(read_utf8)
end,debug.traceback)
if not ok then print('XIAOLU_FATAL:'..tostring(message));io.stdout:flush();os.exit(1) end
