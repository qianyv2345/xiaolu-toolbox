local M=dofile('src/connectors/resolve/core.lua')
local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
do
    local reads=0
    local function bin(id,name,children)
        return {GetUniqueId=function() return id end,GetName=function() return name end,
            GetSubFolderList=function() reads=reads+1;return children or {} end}
    end
    local a,b={},{}
    local target=bin('target','same')
    b[1]=target
    local root=bin('root','Master',{bin('a','A',a),bin('b','B',b)})
    local project={GetMediaPool=function() return {GetRootFolder=function() return root end} end}
    local item=M.find_media_folder(project,'unique:target')
    reads=0
    local current,hit=M.find_media_folder(project,'unique:target',item.route)
    check(hit and current.folder==target and reads==2,'cached route skips unrelated branches')
    reads=0
    check(M.find_media_folder(project,'unique:root').folder==root and reads==0,'root lookup never enumerates descendants')
    b[1]=bin('different','same');a[1]=bin('target','renamed')
    current,hit=M.find_media_folder(project,'unique:target',item.route)
    check(not hit and current.folder==a[1] and current.path=='Master / A / renamed','moved target recovered by ID')
    a[1]=nil
    check(not pcall(M.find_media_folder,project,'unique:target',current.route),'same name never substitutes for deleted target')
end
local function fixture()
    local f={records={},observed={},failed={},indexes={},pending={},calls=0,reads=0,switches=0,active=true}
    f.folder={GetUniqueId=function() return 'bin' end,clips={}}
    f.folder.GetClipList=function() f.reads=f.reads+1;return f.folder.clips end
    f.original={GetUniqueId=function() return 'original' end};f.current=f.original
    f.clip=function(path) return {GetUniqueId=function() return path end,GetClipProperty=function(_,key) return key=='File Path' and path or '' end} end
    f.pool={GetCurrentFolder=function() return f.current end,SetCurrentFolder=function(_,folder) assert(f.active,'cross-project folder write');f.switches=f.switches+1;f.current=folder;return true end}
    f.pool.ImportMedia=function(_,paths)
        f.calls=f.calls+1;local result={__flags=0}
        for _,path in ipairs(paths) do local clip=f.clip(path);f.folder.clips[#f.folder.clips+1]=clip;table.insert(result,1,clip) end
        return result
    end
    f.context={source='C:\\fixture',pending=f.pending,guard=function() assert(f.active,'project changed') end}
    f.add=function(i)
        local node={kind='file',path='C:\\fixture\\'..i..'.mp4',fingerprint='stable',age=30}
        return M.sync_file(f.pool,f.folder,node,f.records,f.observed,f.failed,false,f.indexes,f.context)
    end
    f.flush=function() return M.sync_import_batch(f.pool,f.folder,f.pending,f.context) end
    return f
end
M.sync_ready=function() return true end
local f=fixture();for i=1,16 do check(f.add(i)=='queued','ready file queued') end
local results=f.flush();check(f.calls==1 and f.reads==2 and f.switches==2 and f.current==f.original,'one import, one verification and one restoration per batch')
for i,result in ipairs(results) do check(result.kind=='imported' and f.records[M.sync_key('C:\\fixture\\'..i..'.mp4')].clipId=='unique:C:\\fixture\\'..i..'.mp4','shuffled returns matched by path') end
check(f.add(1)=='existing' and f.calls==1,'next lookup reuses updated index')
f=fixture();f.add(1);f.add(2);f.pool.ImportMedia=function(_,paths) f.calls=f.calls+1;local clip=f.clip(paths[2]);f.folder.clips={clip};return {clip,__flags=0} end
results=f.flush();check(results[1].kind=='failed' and results[2].kind=='imported','partial batch preserves success and reports missing file')
check(f.add(1)=='failed' and f.add(2)=='existing' and f.calls==1,'partial failure does not auto retry or duplicate success')
f=fixture();f.add(1);f.pool.ImportMedia=function() return {} end;check(f.flush()[1].kind=='failed' and f.current==f.original,'empty import fails and restores')
f=fixture();f.add(1);f.pool.ImportMedia=function() error('simulated API failure') end;check(f.flush()[1].kind=='failed' and f.current==f.original,'API exception fails and restores')
f=fixture();f.add(1);f.pool.ImportMedia=function(_,paths) return {f.clip(paths[1])} end;check(f.flush()[1].kind=='failed','return without destination membership never succeeds')
f=fixture();f.add(1);f.pool.ImportMedia=function() local c=f.clip('');f.folder.clips={c};return {c} end;check(f.flush()[1].kind=='failed','unreadable returned path never guessed')
f=fixture();f.add(1);f.pool.ImportMedia=function() return {f.clip('C:\\elsewhere\\x.mp4')} end;check(not pcall(f.flush) and f.current==f.original and next(f.records)==nil,'unexpected path stops after restoring and does not claim success')
f=fixture();f.add(1);f.active=false;check(not pcall(f.flush) and f.calls==0 and f.switches==0,'project switch before batch prevents all writes')
f=fixture();f.add(1);f.pool.ImportMedia=function() f.active=false;return {} end;check(not pcall(f.flush) and f.switches==1,'project switch during import prevents restoration into another project')
f=fixture();f.add(1);f.pool.SetCurrentFolder=function(_,folder) if folder==f.original then return false end;f.current=folder;return true end;check(not pcall(f.flush),'restoration failure stops task')
f=fixture();M.sync_ready=function() return false,'still writing' end;check(f.add(1)=='waiting' and #f.pending==0 and f.calls==0,'writing file stays out of batch')
check(not M.sync_can_batch({kind='file',path='C:\\fixture\\frame001.png'}) and not M.sync_can_batch({kind='file',path='C:\\fixture\\clip.r3d'}),'images and RAW retain single-file behavior')
check(M.sync_can_batch({kind='file',path='C:\\fixture\\FILE.MP4'}),'uppercase extension batches')
print('PASS '..checks..' batch import checks')
