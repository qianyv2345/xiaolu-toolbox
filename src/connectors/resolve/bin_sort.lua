return function(M)
    local binding
    local function id(o)
        local ok,v=pcall(function() return o:GetUniqueId() end)
        return ok and type(v)=='string' and v~='' and 'unique:'..v or ''
    end
    local function allowed(name)
        local n=name:lower():gsub('[%s_%.%-]','')
        return not (name:find('音效',1,true) or name:find('音響效果',1,true) or name:find('声音效果',1,true)
            or n:find('sfx',1,true) or n:find('soundeffect',1,true) or n:find('soundfx',1,true) or n=='fx' or n=='effects')
    end
    local function folder(p,a)
        local current=p:GetMediaPool():GetRootFolder()
        local names={};for n in (a.path..' / '):gmatch('(.-) / ') do names[#names+1]=n end
        assert(#names>=2 and names[1]==current:GetName() and a.bin~=id(current),'不能绑定根目录或未知路径')
        for i=2,#names do
            local name=names[i]
            assert(name~='' and not name:find('[/\\]') and allowed(name),'禁止绑定音效目录及其子目录，或路径有歧义')
            local found
            for _,child in ipairs(M.resolve_items(current:GetSubFolderList())) do
                if child:GetName()==name then assert(not found,'素材箱路径重名');found=child end
            end
            current=assert(found,'素材箱已改名、移动或移除，请重新绑定')
        end
        assert(id(current)~='' and id(current)==a.bin,'素材箱 UUID 不符')
        return current
    end
    local function read(c)
        local cp=c:GetClipProperty()
        assert(type(cp)=='table','无法读取素材属性')
        local use=tostring(cp.Usage or cp['使用次数'] or '')
        return {id=id(c),name=c:GetName(),clip=cp['Clip Name'] or '',file=cp['File Name'] or '',path=cp['File Path'] or '',
            date=cp['Date Added'] or cp['添加日期'] or cp['添加时间'] or '',usage=use:match('^%d+$') and tonumber(use) or -1}
    end
    return function(action,p,a,guard)
        guard()
        local f=folder(p,a)
        if action=='sort_confirm' then
            assert(type(a.key)=='string' and #a.key==32,'绑定标识无效')
            binding={project=p:GetUniqueId(),bin=a.bin,path=a.path,key=a.key}
            return {message='已确认素材箱'}
        end
        local list=M.resolve_items(f:GetClipList())
        if action=='sort_scan' or action=='sort_ids' then
            local rows={}
            for _,c in ipairs(list) do
                if action=='sort_ids' then rows[#rows+1]=id(c)
                else
                    local ok,row=pcall(read,c)
                    rows[#rows+1]=ok and row or {id=id(c),name='',usage=-1}
                end
            end
            guard();return {rows=rows,bin=a.bin,path=a.path}
        end
        assert(action=='sort_write' and binding and binding.project==p:GetUniqueId() and binding.bin==a.bin
            and binding.path==a.path and binding.key==a.key,'绑定已过期，请重新预览确认')
        assert(a.old~=a.new and a.old~='' and a.new~='','名称无效')
        local target
        for _,c in ipairs(list) do
            local name=c:GetName()
            assert(type(name)=='string' and name~='','存在名称未确认的素材')
            if id(c)==a.id and a.id~='' then assert(not target,'素材 ID 重复');target=c
            else assert(name:lower()~=a.new:lower() and name:lower()~=a.old:lower(),'素材重名或目标名称已存在') end
        end
        assert(target,'素材已移动或不属于原素材箱')
        local before=read(target)
        assert(before.name==a.old and before.clip==a.old and before.path==a.filePath and before.path~='' and
            before.file==a.file and before.date==a.date,'素材名、路径或加入时间与预览不符')
        assert(before.usage==0,'素材已被引用或引用状态未知')
        guard();assert(p:IsRenderingInProgress()==false,'渲染中或连接状态未知')
        assert(id(folder(p,a))==a.bin,'绑定位置已变化')
        guard();assert(target:GetName()==a.old and tostring(target:GetClipProperty('Usage'))=='0','写入前名称或引用已变化')
        assert(target:SetName(a.new)==true,'达芬奇未确认写入 Clip Name')
        guard();local after=read(target)
        assert(after.id==a.id and after.name==a.new and after.clip==a.new and after.file==before.file and after.path==before.path,'写后回读不符，请核对未完成日志')
        return {id=after.id,name=after.name,message='已回读 Clip Name'}
    end
end
