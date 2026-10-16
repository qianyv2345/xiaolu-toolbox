-- Data-only JSON decoder. Requests are never evaluated as Lua source.
local function decode(text)
    local i,n=1,#text
    local function skip() while i<=n and text:sub(i,i):match('%s') do i=i+1 end end
    local function utf8(cp)
        if cp<128 then return string.char(cp) end
        if cp<2048 then return string.char(192+math.floor(cp/64),128+cp%64) end
        if cp<65536 then return string.char(224+math.floor(cp/4096),128+math.floor(cp/64)%64,128+cp%64) end
        return string.char(240+math.floor(cp/262144),128+math.floor(cp/4096)%64,128+math.floor(cp/64)%64,128+cp%64)
    end
    local function str()
        assert(text:sub(i,i)=='"','JSON 字符串无效');i=i+1;local out={}
        while i<=n do
            local c=text:sub(i,i);i=i+1
            if c=='"' then return table.concat(out) end
            if c=='\\' then
                c=text:sub(i,i);i=i+1
                local escapes={['"']='"',['\\']='\\',['/']='/',b='\b',f='\f',n='\n',r='\r',t='\t'}
                if c=='u' then
                    local hex=text:sub(i,i+3);assert(hex:match('^%x%x%x%x$'),'JSON Unicode 无效');local cp=tonumber(hex,16);i=i+4
                    if cp>=0xd800 and cp<=0xdbff then
                        assert(text:sub(i,i+1)=='\\u','JSON 代理对无效');i=i+2
                        local low=tonumber(text:sub(i,i+3),16);assert(low and low>=0xdc00 and low<=0xdfff,'JSON 代理对无效');i=i+4
                        cp=0x10000+(cp-0xd800)*1024+low-0xdc00
                    else assert(cp<0xdc00 or cp>0xdfff,'JSON 代理对无效') end
                    out[#out+1]=utf8(cp)
                else assert(escapes[c],'JSON 转义无效');out[#out+1]=escapes[c] end
            else assert(c:byte()>=32,'JSON 字符串包含控制字符');out[#out+1]=c end
        end
        error('JSON 字符串未结束')
    end
    local parse
    parse=function(depth)
        assert(depth<40,'JSON 层级过深');skip();local c=text:sub(i,i)
        if c=='"' then return str() end
        if c=='{' or c=='[' then
            local object=c=='{';i=i+1;skip();local result={};local close=object and '}' or ']'
            if text:sub(i,i)==close then i=i+1;return result end
            while true do
                skip();local key=object and str() or #result+1
                if object then skip();assert(text:sub(i,i)==':','JSON 缺少冒号');i=i+1 end
                result[key]=parse(depth+1);skip();local nextc=text:sub(i,i);i=i+1
                if nextc==close then return result end
                assert(nextc==',','JSON 缺少分隔符')
            end
        end
        for word,value in pairs({['true']=true,['false']=false}) do if text:sub(i,i+#word-1)==word then i=i+#word;return value end end
        if text:sub(i,i+3)=='null' then i=i+4;return nil end
        local number=text:sub(i):match('^-?%d+%.?%d*[eE]?[+-]?%d*')
        local value=number and tonumber(number);assert(value,'JSON 值无效');i=i+#number;return value
    end
    local value=parse(0);skip();assert(i>n,'JSON 存在多余内容');return value
end
return decode
