-- 千星映像 · 实机测试 v4（验证播放器改动）
-- 四段都是上限 1500、实际 500 图元 × 16 帧（播放器自动降载后的状态），对照：
--   C1 旧播放器：两组各 1500 个控件全部启用，用不到的移出屏幕，换帧时移动容器
--   C2 新播放器：用不到的槽位逐个停用，换帧时移动容器
--   C3 新播放器 + 后台组整体停用：换帧时后台组启用、前台组停用
--   C4 单缓冲：只用一组，原地更新
-- 用法同 v3：挂在始终启用的全屏 UI 容器上，填好模板索引，进入关卡自动开始，约 60 秒，结束后截图发回。

local TEMPLATE={container=1073741849,image=1073741847,text=1073741850}

local STAGE_SECONDS=8
local WARMUP=2.5                      -- 每段开头不计入，状态切换造成的卡顿落在这里
local PREWARM=10
local BATCH=40                        -- 准备阶段每次刷新创建多少张图片
local BANK=1500                       -- 每组控件数（图元上限）
local USED=500                        -- 实际使用的图元数
local FPS=16

local floor,min,max=math.floor,math.min,math.max
local seed=20261216
local function rnd() seed=(seed*1103515245+12345)%2147483648 return seed/2147483648 end

local alive,enabled,halted=false,true,false
local root,canvas,clock,pulse,phase
local banks={}
local lines,results={},{}
local stage,stageIndex,stageTime='prewarm',0,0
local samples={}
local white
local cw,ch=0,0
local source

local function base(kind,parent)
 local u=assert(game.InstantiateClientUIControl(TEMPLATE[kind],parent),'检查模板索引 '..kind)
 u:SetAnchorMin(.5,.5)
 u:SetAnchorMax(.5,.5)
 u:SetPivot(.5,.5)
 u:SetLocalScale(1,1,1)
 u:SetLocalRotation(0,0,0)
 u:SetActive(true)
 u:SetVisible(true)
 pcall(function() u.canControllerFocus=false end)
 pcall(function() u.raycastTarget=false end)
 return u
end
local function picture(parent,id,x,y,w,h,col)
 local u=base('image',parent)
 pcall(function() u:SetFillUnused() end)
 pcall(function() u.imageType=Enum.ImageType.Basic;u.enableSoftEdge=false end)
 u:SetImage(Enum.ImageSource.StaticReference,id)
 u:SetAnchoredPosition(x,y)
 u:SetSizeDelta(w,h)
 u.imageColor=col or Color(0,0,0,255)
 return u
end
local function label(parent,s,x,y,w,h,size)
 local t=base('text',parent)
 t:SetAnchoredPosition(x,y);t:SetSizeDelta(w,h)
 t.horizontalAlignment=Enum.TextHorizontalAlignment.Middle
 t.verticalAlignment=Enum.TextVerticalAlignment.Middle
 t.bgColor=Color(0,0,0,0)
 t.adaptiveFontSize=false
 t.fontSize=size;t.fontColor=white;t.text=s
 pcall(function() t.enableOutline=true;t.outlineColor=Color(0,0,0,200) end)
 return t
end
local function say(i,s)
 print('[Test4] '..s)
 if lines[i] then lines[i].text=s end
end
local function layout()
 local ok,w,h=pcall(game.GetUICanvasSize)
 if not ok or not w or not h or w<=0 or h<=0 then w,h=1280,720 end
 if w==cw and h==ch then return end
 local k=min(w/1280,h/720)
 canvas:SetLocalScale(k,k,1)
 cw,ch=w,h
end

-- 一次图元更新：位置、尺寸、角度、颜色，约一半同时换形状
local function touch(u)
 if rnd()<.5 then u:SetImage(Enum.ImageSource.StaticReference,100001+floor(rnd()*6)) end
 u:SetAnchoredPosition(rnd()*1280-640,rnd()*720-360)
 u:SetSizeDelta(4+rnd()*160,4+rnd()*120)
 u:SetLocalRotation(0,0,floor(rnd()*360))
 u.imageColor=Color(floor(rnd()*256),floor(rnd()*256),floor(rnd()*256),255)
end

-- 两组控件，每组 BANK 个；只有前 USED 个参与画面
local W={front=1,owed=0,cursor=0,clock=0}
local function each(k,fn) for i=1,BANK do fn(banks[k].imgs[i],i) end end
-- C1：全部启用，用不到的移出屏幕
local function oldStyle(k) each(k,function(u,i) u:SetActive(true);if i>USED then u:SetAnchoredPosition(-4800,0) end end) end
-- C2/C3：用不到的逐个停用
local function newStyle(k) each(k,function(u,i) u:SetActive(i<=USED) end) end

local STAGES={
 {name='A0 空白（只有时钟）',enter=function() end},
 {name='C1 旧播放器：3000 个全部启用',enter=function()
   for k=1,2 do banks[k].box:SetActive(true);oldStyle(k) end
   banks[1].box:SetAnchoredPosition(0,0);banks[2].box:SetAnchoredPosition(-5000,0)
   W.mode='move';W.front=1;W.owed=0;W.cursor=0;W.clock=0
  end},
 {name='C2 新播放器：用不到的停用',enter=function()
   for k=1,2 do newStyle(k) end
   banks[1].box:SetAnchoredPosition(0,0);banks[2].box:SetAnchoredPosition(-5000,0)
   W.mode='move';W.front=1;W.owed=0;W.cursor=0;W.clock=0
  end},
 {name='C3 新播放器 + 后台组整体停用',enter=function()
   banks[1].box:SetAnchoredPosition(0,0);banks[2].box:SetAnchoredPosition(0,0)
   banks[1].box:SetActive(true);banks[2].box:SetActive(false)
   W.mode='active';W.front=1;W.owed=0;W.cursor=0;W.clock=0
  end},
 {name='C4 单缓冲，原地更新',enter=function()
   banks[1].box:SetActive(true);banks[2].box:SetActive(false);banks[1].box:SetAnchoredPosition(0,0)
   W.mode='single';W.front=1;W.owed=0;W.cursor=0;W.clock=0
  end},
}

local function stats(list)
 local sum,worst=0,0
 for i=1,#list do sum=sum+list[i];worst=max(worst,list[i]) end
 return #list>0 and sum/#list or 0,worst
end
local function percentile(list,p)
 local c={}
 for i=1,#list do c[i]=list[i] end
 table.sort(c)
 if #c==0 then return 0 end
 return c[max(1,min(#c,math.ceil(#c*p)))]
end

local function startStage(i)
 stageIndex=i;stageTime=0;samples={};stage='stage'
 STAGES[i].enter()
 say(1,string.format('第 %d/%d 段：%s',i,#STAGES,STAGES[i].name))
end
local function finishStage()
 local avg,worst=stats(samples)
 local p95=percentile(samples,.95)
 results[stageIndex]={avg=avg,p95=p95}
 say(2+stageIndex,string.format('%s · 平均 %.1f ms（约 %d 帧/秒）· 95%% %.1f ms · 最差 %.1f ms%s',
  STAGES[stageIndex].name,avg*1000,floor(1/max(avg,.001)+.5),p95*1000,worst*1000,avg>=.097 and ' · 已到测量上限' or ''))
end

-- 每次刷新按 USED × FPS 的速率改写后台组（单缓冲时改前台组），到点换帧
local function work(dt)
 local back=W.mode=='single' and W.front or 3-W.front
 local imgs=banks[back].imgs
 W.owed=W.owed+USED*FPS*dt
 local todo=floor(W.owed);W.owed=W.owed-todo
 for _=1,todo do W.cursor=W.cursor%USED+1;touch(imgs[W.cursor]) end
 if W.mode=='single' then return end
 W.clock=W.clock+dt
 if W.clock>=1/FPS then
  W.clock=W.clock-1/FPS
  local f,b=banks[W.front].box,banks[back].box
  if W.mode=='move' then b:SetAnchoredPosition(0,0);f:SetAnchoredPosition(-5000,0)
  else b:SetActive(true);f:SetActive(false) end
  W.front=back
 end
end

local function build(dt)
 local made=0
 while made<BATCH do
  local b=banks[#banks]
  if not b or #b.imgs>=BANK then
   if #banks>=2 then return true end
   local box=base('container',canvas);box:SetSizeDelta(1280,720);box:SetAnchoredPosition(-5000,0)
   b={box=box,imgs={}};banks[#banks+1]=b
  end
  local u=picture(b.box,100001,-4800,0,8,8,Color(255,255,255,255))
  u:SetActive(false)
  b.imgs[#b.imgs+1]=u
  made=made+1
 end
 say(1,string.format('准备图片控件 %d / %d',(banks[1] and #banks[1].imgs or 0)+(banks[2] and #banks[2].imgs or 0),2*BANK))
 return false
end

local function advance(dt)
 if not alive or not enabled or halted then return end
 layout()
 if stage=='prewarm' then
  stageTime=stageTime+dt
  if stageTime>=PREWARM then startStage(1) end
  return
 end
 if stage=='build' then
  if build(dt) then
   -- 先把两组都写成第一帧的内容，再开始计时
   for k=1,2 do for i=1,USED do touch(banks[k].imgs[i]) end end
   startStage(2)
  end
  return
 end
 if stage~='stage' then return end
 stageTime=stageTime+dt
 if stageTime>WARMUP then samples[#samples+1]=dt end
 if stageIndex>=2 then work(dt) end
 if stageTime>=STAGE_SECONDS then
  finishStage()
  if stageIndex==1 then stage='build';say(1,'准备图片控件…')
  elseif stageIndex<#STAGES then startStage(stageIndex+1)
  else
   stage='done';for k=1,2 do banks[k].box:SetActive(false) end
   say(1,'测试完成（时钟：'..tostring(source)..'）。请截图发回。')
   print('[Test4] DONE')
  end
 end
end

local function fail(err)
 if halted then return err end
 halted=true
 print('[Test4] ERROR stage='..tostring(stage)..' '..tostring(err))
 pcall(function() if lines[1] then lines[1].text='测试出错：'..tostring(err) end end)
 return err
end
local function safeFrame(dt)
 if alive and enabled and not halted and dt>0 then
  xpcall(function() advance(min(dt,.25)) end,fail)
 end
end

local function start()
 root=script.object
 white=Color(250,249,244,255)
 clock=base('container',root)
 clock:SetSizeDelta(1,1);clock:SetAnchoredPosition(0,0)
 canvas=base('container',root)
 canvas:SetSizeDelta(1280,720);canvas:SetAnchoredPosition(0,0)
 picture(canvas,100001,0,0,1280,720,Color(16,16,18,255))
 -- 文字放在最上层，不受图元遮挡
 local panel=base('container',root);panel:SetSizeDelta(1,1);panel:SetAnchoredPosition(0,0)
 lines[1]=label(panel,'预热中…',0,300,1240,40,24)
 for i=1,#STAGES do lines[2+i]=label(panel,'',0,250-i*36,1260,32,18) end
 layout()
 alive=true
 print('[Test4] START')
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
  local dt=(now-previous)%60
  if dt<.0001 then return end
  previous=now;quiet=quiet+dt
  if source and source~='tween' and quiet<.3 then return end
  if source~='tween' then print('[Test4] CLOCK Tween');source='tween' end
  safeFrame(dt)
 end)
 pulse:Play()
end
function OnStart()
 if alive or halted then return end
 if xpcall(start,fail) then
  if not pcall(arm) then print('[Test4] CLOCK waiting for OnUpdate') end
 end
end
local function tick(dt,name)
 if not alive or not enabled or halted or (source and source~=name) then return end
 if type(dt)=='number' and dt>0 then
  if not source then source=name;print('[Test4] CLOCK '..name) end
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
