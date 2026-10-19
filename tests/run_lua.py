import ctypes,sys,os
from pathlib import Path
from ctypes import c_void_p,c_char_p,c_int,c_size_t
candidates = [os.environ.get('RESOLVE_LUA_DLL', ''), str(Path(os.environ.get('ProgramFiles', r'C:\Program Files')) / 'Blackmagic Design/DaVinci Resolve/lua5.1.dll'), r'D:\dfq\lua5.1.dll']
library = next((path for path in candidates if path and Path(path).is_file()), None)
if not library:
    raise SystemExit('Set RESOLVE_LUA_DLL to the installed Resolve lua5.1.dll path.')
dll=ctypes.CDLL(library)
dll.luaL_newstate.restype=c_void_p;dll.luaL_openlibs.argtypes=[c_void_p]
dll.luaL_loadfile.argtypes=[c_void_p,c_char_p];dll.luaL_loadfile.restype=c_int
dll.luaL_loadstring.argtypes=[c_void_p,c_char_p];dll.luaL_loadstring.restype=c_int
dll.lua_pcall.argtypes=[c_void_p,c_int,c_int,c_int];dll.lua_pcall.restype=c_int
dll.lua_tolstring.argtypes=[c_void_p,c_int,ctypes.POINTER(c_size_t)];dll.lua_tolstring.restype=c_char_p
dll.lua_close.argtypes=[c_void_p]
state=dll.luaL_newstate();dll.luaL_openlibs(state)
# The Windows Lua CRT reads getenv as ANSI. Test paths may contain Chinese;
# supply these two test-only variables as UTF-8, matching the production protocol.
overrides=[]
test_environment={}
if Path(sys.argv[1]).name=='bridge_spec.lua' and os.environ.get('SYNC_TEST_ROOT'):
    profile=Path(os.environ['SYNC_TEST_ROOT'])/'user-profile'
    (profile/'Documents').mkdir(parents=True,exist_ok=True)
    test_environment['USERPROFILE']=str(profile)
for name in ['SYNC_TEST_ROOT', 'XIAOLU_PAYLOAD', *test_environment]:
    if name in os.environ or name in test_environment:
        value=''.join('\\%03d' % byte for byte in test_environment.get(name,os.environ.get(name,'')).encode('utf-8'))
        overrides.append('if name=="%s" then return "%s" end' % (name, value))
shim='local original=os.getenv;os.getenv=function(name) %s return original(name) end' % ';'.join(overrides)
code=dll.luaL_loadstring(state,shim.encode('ascii'))
if not code:code=dll.lua_pcall(state,0,0,0)
if code:
    print(dll.lua_tolstring(state,-1,None).decode('utf-8',errors='replace'))
    dll.lua_close(state);raise SystemExit(code)
code=dll.luaL_loadfile(state,sys.argv[1].encode())
if not code:code=dll.lua_pcall(state,0,0,0)
if code:print(dll.lua_tolstring(state,-1,None).decode('utf-8',errors='replace'))
dll.lua_close(state);raise SystemExit(code)
