-- 千星映像 · 音乐对时测试
-- 用途：测出每首背景音乐在游戏里的时间轴和原声文件差多少，供音频拟合使用。
-- 前提：关卡里已经按千星映像的接入说明接好「音乐旋律」信号 → 设置玩家背景音乐
--       （参数顺序：背景音乐索引 int、开始时间 float、结束时间 float、音量 int、播放速度 float）。
-- 用法：挂在一个始终启用的全屏 UI 容器上，填好下面两个模板索引。进入关卡后先倒数 5 秒，
--       全程约 135 秒。请用 OBS 之类只录游戏声音，从倒数开始录到屏幕显示“完成”，把录音发回。
-- 每首放两段：从 0 秒放 3 秒，停 1.5 秒；再从 30 秒放 2.5 秒，停 1.5 秒。

local TEMPLATE={container=1073741849,text=1073741850}
local SONGS={10002,10003,10016,10029,10065,10069,10070,10074,10080,10082,10096,10098,10127,10136,10177}
local SIGNAL='音乐旋律'
local COUNTDOWN=5
local PLAN={{0,3,1.5},{30,2.5,1.5}}     -- {开始秒, 长度, 放完后停多久}

local floor,min=math.floor,math.min
local alive,enabled,halted=false,true,false
local root,clock,pulse,phase,line,detail
local cues={}
local t,at=0,1
local source

local function base(kind,parent)
 local u=assert(game.InstantiateClientUIControl(TEMPLATE[kind],parent),'检查模板索引 '..kind)
 u:SetAnchorMin(.5,.5);u:SetAnchorMax(.5,.5);u:SetPivot(.5,.5)
 u:SetLocalScale(1,1,1);u:SetLocalRotation(0,0,0)
 u:SetActive(true);u:SetVisible(true)
 pcall(function() u.raycastTarget=false end)
 return u
end
local function label(y,size)
 local s=base('text',root)
 s:SetAnchoredPosition(0,y);s:SetSizeDelta(1200,48)
 s.horizontalAlignment=Enum.TextHorizontalAlignment.Middle
 s.verticalAlignment=Enum.TextVerticalAlignment.Middle
 s.bgColor=Color(0,0,0,0);s.adaptiveFontSize=false
 s.fontSize=size;s.fontColor=Color(250,249,244,255);s.text=''
 pcall(function() s.enableOutline=true;s.outlineColor=Color(0,0,0,200) end)
 return s
end
local function say(s,d)
 line.text=s;if d then detail.text=d end
 print('[Sync] '..s..(d and ('  '..d) or ''))
end

-- 时间表：{发送时刻, 编号, 开始, 结束}
local function plan()
 local when=COUNTDOWN
 for i,id in ipairs(SONGS) do
  for k,p in ipairs(PLAN) do
   cues[#cues+1]={when,id,p[1],p[1]+p[2],i,k}
   when=when+p[2]+p[3]
  end
 end
 cues[#cues+1]={when,0}
end

local function send(c)
 local sig=game.ServerSignal(SIGNAL)
 sig:AddInt(c[2]);sig:AddFloat(c[3]);sig:AddFloat(c[4])
 sig:AddInt(100);sig:AddFloat(1.0);sig:SendSignal()
end

local function advance(dt)
 if not alive or not enabled or halted then return end
 t=t+dt
 if t<COUNTDOWN then line.text='准备录音，'..math.ceil(COUNTDOWN-t)..' 秒后开始';return end
 while at<=#cues and cues[at][1]<=t do
  local c=cues[at];at=at+1
  if c[2]==0 then say('完成，请停止录音并把录音发回。');return end
  local ok,err=pcall(send,c)
  say(string.format('第 %d/%d 首 · %d · %s段',c[5],#SONGS,c[2],c[6]==1 and '开头' or '30 秒'),
   string.format('t=%.2f 秒  开始 %.1f  结束 %.1f%s',t,c[3],c[4],ok and '' or ('  发送失败：'..tostring(err))))
 end
end

local function fail(err)
 if halted then return err end
 halted=true
 print('[Sync] ERROR '..tostring(err))
 pcall(function() line.text='测试出错：'..tostring(err) end)
 return err
end
local function safeFrame(dt)
 if alive and enabled and not halted and dt>0 then xpcall(function() advance(min(dt,.25)) end,fail) end
end

local function start()
 root=script.object
 clock=base('container',root);clock:SetSizeDelta(1,1);clock:SetAnchoredPosition(0,0)
 line=label(40,30);detail=label(-10,20)
 plan()
 alive=true
 say('音乐对时测试已加载','共 '..#SONGS..' 首，约 '..floor(cues[#cues][1]+.5)..' 秒')
 pcall(function() script:EnableUpdate(true) end)
end

-- 时钟：优先 OnUpdate / OnLevelUpdate，没有时退回 Tween，与 Player.lua 相同
local previous,quiet=nil,0
local function arm()
 phase=assert(game.Tween(clock,{anchoredPositionX=60},60))
 phase:SetEase(Enum.EaseType.Linear);phase:SetLoops(-1);phase:Play()
 pulse=assert(game.Tween(clock,{localRotationZ=360},1/75))
 pulse:SetEase(Enum.EaseType.Linear);pulse:SetLoops(-1)
 pulse:SetOnStepComplete(function()
  if not alive or not enabled or halted then return end
  local now=clock.anchoredPositionX
  if type(now)~='number' then return end
  if not previous then previous=now;return end
  local d=(now-previous)%60
  if d<.0001 then return end
  previous=now;quiet=quiet+d
  if source and source~='tween' and quiet<.3 then return end
  if source~='tween' then print('[Sync] CLOCK Tween');source='tween' end
  safeFrame(d)
 end)
 pulse:Play()
end
function OnStart()
 if alive or halted then return end
 if xpcall(start,fail) then
  if not pcall(arm) then print('[Sync] CLOCK waiting for OnUpdate') end
 end
end
local function tick(dt,name)
 if not alive or not enabled or halted or (source and source~=name) then return end
 if type(dt)=='number' and dt>0 then
  if not source then source=name;print('[Sync] CLOCK '..name) end
  quiet=0;safeFrame(dt)
 end
end
function OnUpdate(dt) tick(dt,'update') end
function OnLevelUpdate(dt) tick(dt,'level') end
function OnEnable() enabled=true;previous=nil;quiet=0;source=nil end
function OnDisable() enabled=false;previous=nil end
function OnDestroy()
 alive=false
 if pulse then pcall(function() pulse:Kill() end) end
 if phase then pcall(function() phase:Kill() end) end
end
