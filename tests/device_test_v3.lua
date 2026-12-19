-- 千星映像 · 实机测试 v3（找手机卡顿的原因）
-- A 组：不做任何更新，只看控件处在不同状态时的帧间隔
--   空白 / 1000 个启用但在屏幕外 / 3000 个启用但在屏幕外 / 3000 个但父容器隐藏 / 3000 个逐个停用 / 1500 个静止显示在屏幕内
-- B 组：同样 1000 图元 × 16 帧（每秒 1.6 万次图元更新），比较三种播放器写法
--   现播放器：双缓冲，后台组移出屏幕，换帧时移动两个容器
--   双缓冲，后台组用 SetVisible 隐藏，换帧时切换显隐
--   单缓冲，直接改屏幕上的图元
-- 用法：和 Player.lua 一样，挂在一个始终启用的全屏 UI 容器上，填好下面三个模板索引。
-- 手机测试前确认原神「帧率」设置（设 30 封顶 30 帧，设 60 时测试机封顶约 45 帧）。
-- 进入关卡自动开始，约 100 秒。结果显示在屏幕上，同时以 [Test3] 开头打印到日志。
-- 引擎报给脚本的帧间隔最大约 98 ms，显示 98 表示「至少这么慢」。

local TEMPLATE={container=1073741849,image=1073741847,text=1073741850}

local STAGE_SECONDS=8
local WARMUP=2.5                      -- 每段开头不计入，状态切换造成的卡顿落在这里
local PREWARM=10
local BATCH=40                        -- 准备阶段每次刷新创建多少张图片
local PARK=3000                       -- A 组用的图片数
local BANK=1000                       -- B 组每个缓冲组的图片数
local FPS=16

local floor,min,max=math.floor,math.min,math.max
local seed=20261216
local function rnd() seed=(seed*1103515245+12345)%2147483648 return seed/2147483648 end

local alive,enabled,halted=false,true,false
local root,canvas,clock,pulse,phase,park
local parkImgs={}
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
 print('[Test3] '..s)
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

local function setParkActive(n)
 for i=1,PARK do parkImgs[i]:SetActive(i<=n) end
end
local function placeOffscreen(n) for i=1,n do parkImgs[i]:SetAnchoredPosition(-4800,0) end end

-- 每个 B 段的运行状态
local B={front=1,owed=0,cursor=0,clock=0}
local function bankShow(i,on) banks[i].box:SetActive(on) end

local STAGES={
 {name='A0 空白（只有时钟）',enter=function() end},
 {name='A1 1000 个启用、在屏幕外',enter=function() park:SetVisible(true);placeOffscreen(PARK);setParkActive(1000) end},
 {name='A2 3000 个启用、在屏幕外',enter=function() setParkActive(PARK) end},
 {name='A3 3000 个、父容器隐藏',enter=function() park:SetVisible(false) end},
 {name='A4 3000 个、逐个停用',enter=function() park:SetVisible(true);setParkActive(0) end},
 {name='A5 1500 个静止显示在屏幕内',enter=function()
   for i=1,1500 do local u=parkImgs[i];u:SetActive(true);touch(u) end
  end},
 {name='B1 现播放器：双缓冲，移出屏幕切换',enter=function()
   setParkActive(0)
   bankShow(1,true);bankShow(2,true)
   banks[1].box:SetVisible(true);banks[2].box:SetVisible(true)
   banks[1].box:SetAnchoredPosition(0,0);banks[2].box:SetAnchoredPosition(-5000,0)
   B.mode='move';B.front=1;B.owed=0;B.cursor=0;B.clock=0
  end},
 {name='B2 双缓冲，显隐切换',enter=function()
   banks[1].box:SetAnchoredPosition(0,0);banks[2].box:SetAnchoredPosition(0,0)
   banks[1].box:SetVisible(true);banks[2].box:SetVisible(false)
   B.mode='visible';B.front=1;B.owed=0;B.cursor=0;B.clock=0
  end},
 {name='B3 单缓冲，原地更新',enter=function()
   banks[2].box:SetVisible(true);bankShow(2,false)
   banks[1].box:SetVisible(true);banks[1].box:SetAnchoredPosition(0,0)
   B.mode='single';B.front=1;B.owed=0;B.cursor=0;B.clock=0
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

-- B 组每次刷新的工作：按 1000 图元 × 16 帧的速率写入后台组（单缓冲时写前台组），到点换帧
local function bankWork(dt)
 local back=B.mode=='single' and B.front or 3-B.front
 local imgs=banks[back].imgs
 B.owed=B.owed+BANK*FPS*dt
 local todo=floor(B.owed);B.owed=B.owed-todo
 for _=1,todo do B.cursor=B.cursor%BANK+1;touch(imgs[B.cursor]) end
 if B.mode=='single' then return end
 B.clock=B.clock+dt
 if B.clock>=1/FPS then
  B.clock=B.clock-1/FPS
  local f,b=banks[B.front].box,banks[back].box
  if B.mode=='move' then b:SetAnchoredPosition(0,0);f:SetAnchoredPosition(-5000,0)
  else b:SetVisible(true);f:SetVisible(false) end
  B.front=back
 end
end

local building
local function build(dt)
 -- 先建 A 组的 3000 张，再建 B 组两个缓冲组各 1000 张；全部建好后停用，避免影响 A0 之外的测量
 local made=0
 while made<BATCH do
  if #parkImgs<PARK then
   local u=picture(park,100001,-4800,0,8,8,Color(255,255,255,255))
   parkImgs[#parkImgs+1]=u
  else
   local b=banks[#banks]
   if not b or #b.imgs>=BANK then
    if #banks>=2 then return true end
    local box=base('container',canvas);box:SetSizeDelta(1280,720);box:SetAnchoredPosition(-5000,0)
    b={box=box,imgs={}};banks[#banks+1]=b
   end
   b.imgs[#b.imgs+1]=picture(b.box,100001,-4800,0,8,8,Color(255,255,255,255))
  end
  made=made+1
 end
 say(1,string.format('准备图片控件 %d / %d',#parkImgs+(banks[1] and #banks[1].imgs or 0)+(banks[2] and #banks[2].imgs or 0),PARK+2*BANK))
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
   setParkActive(0);bankShow(1,false);bankShow(2,false)
   startStage(2)
  end
  return
 end
 if stage~='stage' then return end
 stageTime=stageTime+dt
 if stageTime>WARMUP then samples[#samples+1]=dt end
 if B.mode and stageIndex>=7 then bankWork(dt) end
 if stageTime>=STAGE_SECONDS then
  finishStage()
  if stageIndex==1 then stage='build';say(1,'准备图片控件…')
  elseif stageIndex<#STAGES then startStage(stageIndex+1)
  else
   stage='done';bankShow(1,false);bankShow(2,false)
   say(1,'测试完成（时钟：'..tostring(source)..'）。请截图发回。')
   print('[Test3] DONE')
  end
 end
end

local function fail(err)
 if halted then return err end
 halted=true
 print('[Test3] ERROR stage='..tostring(stage)..' '..tostring(err))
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
 park=base('container',canvas);park:SetSizeDelta(1280,720);park:SetAnchoredPosition(0,0)
 -- 文字放在最上层，不受图元遮挡
 local panel=base('container',root);panel:SetSizeDelta(1,1);panel:SetAnchoredPosition(0,0)
 lines[1]=label(panel,'预热中…',0,300,1240,40,24)
 for i=1,#STAGES do lines[2+i]=label(panel,'',0,250-i*36,1260,32,18) end
 layout()
 alive=true
 print('[Test3] START')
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
  if source~='tween' then print('[Test3] CLOCK Tween');source='tween' end
  safeFrame(dt)
 end)
 pulse:Play()
end
function OnStart()
 if alive or halted then return end
 if xpcall(start,fail) then
  if not pcall(arm) then print('[Test3] CLOCK waiting for OnUpdate') end
 end
end
local function tick(dt,name)
 if not alive or not enabled or halted or (source and source~=name) then return end
 if type(dt)=='number' and dt>0 then
  if not source then source=name;print('[Test3] CLOCK '..name) end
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
