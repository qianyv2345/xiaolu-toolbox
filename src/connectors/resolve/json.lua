-- Data-only JSON decoder. Requests are never evaluated as Lua source.
local ESCAPES={['"']='"',['\\']='\\',['/']='/',b='\b',f='\f',n='\n',r='\r',t='\t'}
local function decode(text)
    local i,n=1,#text
    local function skip()
        local j=text:find('%S',i)
        i=j or (n+1)
    end
    local function utf8(cp)
        if cp<128 then return string.char(cp) end
        if cp<2048 then return string.char(192+math.floor(cp/64),128+cp%64) end
        if cp<65536 then return string.char(224+math.floor(cp/4096),128+math.floor(cp/64)%64,128+cp%64) end
        return string.char(240+math.floor(cp/262144),128+math.floor(cp/4096)%64,128+math.floor(cp/64)%64,128+cp%64)
    end
    local function str()
        assert(text:byte(i)==34,'JSON 字符串无效');i=i+1;local out={}
        while i<=n do
            local j=text:find('["\\%z\1-\31]',i)
            assert(j,'JSON 字符串未结束')
            if j>i then out[#out+1]=text:sub(i,j-1) end
            local ch=text:byte(j);i=j+1
            if ch==34 then
                if #out==1 then return out[1] end
                return table.concat(out)
            end
            if ch==92 then
                assert(i<=n,'JSON 字符串未结束')
                local c=text:sub(i,i);i=i+1
                if c=='u' then
                    local hex=text:sub(i,i+3);assert(hex:match('^%x%x%x%x$'),'JSON Unicode 无效');local cp=tonumber(hex,16);i=i+4
                    if cp>=0xd800 and cp<=0xdbff then
                        assert(text:sub(i,i+1)=='\\u','JSON 代理对无效');i=i+2
                        local low=tonumber(text:sub(i,i+3),16);assert(low and low>=0xdc00 and low<=0xdfff,'JSON 代理对无效');i=i+4
                        cp=0x10000+(cp-0xd800)*1024+low-0xdc00
                    else assert(cp<0xdc00 or cp>0xdfff,'JSON 代理对无效') end
                    out[#out+1]=utf8(cp)
                else
                    local esc=ESCAPES[c];assert(esc,'JSON 转义无效');out[#out+1]=esc
                end
            else error('JSON 字符串包含控制字符') end
        end
        error('JSON 字符串未结束')
    end
    local parse
    parse=function(depth)
        assert(depth<40,'JSON 层级过深');skip();local b=text:byte(i)
        if b==34 then return str() end
        if b==123 or b==91 then
            local object=(b==123);i=i+1;skip();local closeByte=object and 125 or 93
            if text:byte(i)==closeByte then i=i+1;return {} end
            local result,arrLen={},0
            while true do
                skip()
                local key
                if object then
                    key=str();skip();assert(text:byte(i)==58,'JSON 缺少冒号');i=i+1
                else
                    arrLen=arrLen+1;key=arrLen
                end
                local val=parse(depth+1)
                if val~=nil then result[key]=val end
                skip();local nextB=text:byte(i);i=i+1
                if nextB==closeByte then return result end
                assert(nextB==44,'JSON 缺少分隔符')
            end
        end
        if text:sub(i,i+3)=='true' then i=i+4;return true end
        if text:sub(i,i+4)=='false' then i=i+5;return false end
        if text:sub(i,i+3)=='null' then i=i+4;return nil end
        local _,e=text:find('^-?0',i)
        if e then
            local nxt=text:byte(e+1)
            if nxt and nxt>=48 and nxt<=57 then error('JSON 值无效') end
        else
            _,e=text:find('^-?[1-9]%d*',i)
        end
        assert(e,'JSON 值无效')
        if text:byte(e+1)==46 then
            local _,fe=text:find('^%.%d+',e+1);assert(fe,'JSON 值无效');e=fe
        end
        local expB=text:byte(e+1)
        if expB==101 or expB==69 then
            local _,ee=text:find('^[eE][+-]?%d+',e+1);assert(ee,'JSON 值无效');e=ee
        end
        local value=tonumber(text:sub(i,e));assert(value,'JSON 值无效');i=e+1;return value
    end
    local value=parse(0);skip();assert(i>n,'JSON 存在多余内容');return value
end
return decode
