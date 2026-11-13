local root=assert(os.getenv('SYNC_TEST_ROOT'))
local M=dofile(root..'/core.lua')
local ffi=require('ffi');pcall(ffi.cdef,'void Sleep(unsigned long);')
local win=ffi.load('kernel32');local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
local function run(name,expected)
    local job=root..'/'..name
    M.start_worker({{name=name}},{media=false},job)
    check(M.export_worker_state(job)=='running','new process remains locked while running')
    local state
    for i=1,200 do state=M.export_worker_state(job);if state~='running' then break end;win.Sleep(100) end
    check(state==expected,name..' terminal state: '..tostring(state))
end
run('normal','finished')
run('crashed','interrupted')
run('report-failed','interrupted')
check(M.export_worker_state(root..'/untracked')=='unknown','untracked process is not assumed dead')
print('PASS '..checks..' native export process checks')
