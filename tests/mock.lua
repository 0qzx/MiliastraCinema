
local print=function() end
local U={};U.__index=U
local noop=function() end
U.SetAnchorMin=noop;U.SetAnchorMax=noop;U.SetActive=noop;U.SetVisible=noop;U.SetPivot=noop;U.SetFillUnused=noop
U.SetEase=noop;U.SetLoops=noop;U.Play=noop;U.Kill=noop
function U:SetOnStepComplete(fn) self.fn=fn end
function U:SetSizeDelta(x,y) assert(x>=0 and y>=0);self.w=x;self.h=y end
function U:SetAnchoredPosition(x,y) self.anchoredPositionX=x;self.y=y end
function U:SetLocalRotation(_,__,a) self.a=a end
function U:SetLocalScale(k) self.k=k end
function U:SetImage(_,id) self.id=id end
function U:AddKeyEventListener(key,cb) self[key]=cb end
function U:RemoveKeyEventListener(key,cb) assert(self[key]==cb);self[key]=nil end
local function new() return setmetatable({},U) end
script={object=new(),EnableUpdate=noop}
local W,H=1920,1080
game={GetUICanvasSize=function()return W,H end,InstantiateClientUIControl=new,Tween=new}
Enum={ImageSource={StaticReference=1},ImageType={Basic=1},EaseType={Linear=1},KeyEventType=setmetatable({},{__index=function(_,s)return s end})}
function Color(r,g,b,a)
 assert(r>=0 and r<=255 and g>=0 and g<=255 and b>=0 and b<=255 and a>=0 and a<=255)
 return r*65536+g*256+b
end

 
Enum.CursorEventType={CursorClick=1}
Enum.TextHorizontalAlignment={Middle=2}
Enum.TextVerticalAlignment={Middle=3}
local rgb=Color
function Color(r,g,b,a) if a==0 then return -1 end; return rgb(r,g,b,a) end
function U:SetVisible(v) self.visible=v end
function U:SetActive(v) self.active=v end
function U:AddCursorEventListener(ev,f) self.click=f end
function U:RemoveCursorEventListener(ev,f) assert(self.click==f);self.click=nil end

local handlers,stats,logs={},{},{}
function script:RegisterServerSignalHandler(n,f) handlers[n]=f end
function script:UnregisterServerSignalHandler(n) handlers[n]=nil end
function game.ServerSignal(n)
 local x={}
 function x:AddStringList(v) assert(type(v)=="table"); self[#self+1]=v end
 function x:AddInt(v) assert(v==math.floor(v)); self[#self+1]=v end
 function x:AddFloat(v) self[#self+1]=v end
 function x:SendSignal() stats[n]=(stats[n] or 0)+1;logs[#logs+1]={n,self} end
 return x
end
