-- 千星映像 · 实机测试 v2（找负载上限）
-- 测客户端每秒能承受多少次图元更新，作为推荐器的负载上限。
-- v2 相比 v1：控件建好后先空跑预热再测基线；测完负载再测一次空载，取较快的一次作基线；
-- 负载档改为推荐器会给出的「图元数 × 帧率」组合，最高到每秒 6 万次。
-- 用法：和 Player.lua 一样，挂在一个始终启用的全屏 UI 容器上，填好下面三个模板索引。
-- 进入关卡自动开始，约 80 秒。结果显示在屏幕上，同时以 [Test] 开头打印到日志。
-- 只使用 Player.lua 已经在用的接口，不修改游戏、不读写存档、不发信号。

local TEMPLATE={container=1073741849,image=1073741847,text=1073741850}

-- 每档 {可见图元数, 帧率}；每秒图元更新 = 图元数 × 帧率
local STAGES={{1000,16},{1500,16},{1250,24},{1200,30},{1500,30},{2000,30}}
local STAGE_SECONDS=6                  -- 每档时长
local WARMUP=1.5                       -- 每档开头不计入统计的秒数
local PREWARM=15                       -- 控件建好后先空跑几秒，避开初始化造成的卡顿
local IDLE_SECONDS=4                   -- 空载测量时长（负载前后各一次）
local BATCH=16                         -- 准备阶段每次更新创建多少张图片
-- 合格标准：平均帧间隔 ≤ max(22 ms, 空载 × 1.15)，95% 分位 ≤ max(33 ms, 空载 × 1.3)，实际更新量 ≥ 目标的 95%
local PASS_AVG,PASS_P95,PASS_RATE=0.022,0.033,0.95

local floor,min,max=math.floor,math.min,math.max
local POOL=0
for i=1,#STAGES do POOL=max(POOL,STAGES[i][1]) end
POOL=POOL*2                            -- 与播放器一致：双缓冲需要两倍图元数的图片控件

local seed=20261216
local function rnd() seed=(seed*1103515245+12345)%2147483648 return seed/2147483648 end

local alive,enabled,halted=false,true,false
local root,canvas,clock,pulse,phase
local pool,kinds={},{}
local lines,results={},{}
local stage,stageIndex,stageTime='build',0,0
local samples,owed,done,cursor,visible,fps={},0,0,0,0,16
local idle1,idle2
local white
local cw,ch=0,0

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
 print('[Test] '..s)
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

-- 一次图元更新：位置、尺寸、角度、颜色，约一半同时换形状，和播放器每个图元的平均调用数（4.0–4.5 次）相当
local function touch(i)
 local u=pool[i]
 if rnd()<.5 then
  local kind=100001+floor(rnd()*6)
  u:SetImage(Enum.ImageSource.StaticReference,kind);kinds[i]=kind
 end
 u:SetAnchoredPosition(rnd()*1280-640,rnd()*720-360)
 u:SetSizeDelta(4+rnd()*160,4+rnd()*120)
 u:SetLocalRotation(0,0,floor(rnd()*360))
 u.imageColor=Color(floor(rnd()*256),floor(rnd()*256),floor(rnd()*256),255)
end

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
local function row(r,verdict)
 return string.format('%4d 图元 × %2d 帧 · 目标 %5d/秒 · 实际 %5d/秒 · 平均 %.1f ms · 95%% %.1f ms · 最差 %.1f ms · %s',
  r.cap,r.fps,r.target,floor(r.rate+.5),r.avg*1000,r.p95*1000,r.worst*1000,verdict)
end

local function hideAll()
 for k=1,visible do pool[k]:SetAnchoredPosition(-4800,0) end
 visible=0
end
local function beginIdle(name,text)
 hideAll();stage=name;stageTime=0;samples={}
 say(1,text)
end
local function startStage(i)
 stageIndex=i;stageTime=0;samples={};owed=0;done=0;cursor=0
 local cap=STAGES[i][1];fps=STAGES[i][2]
 for k=cap+1,visible do pool[k]:SetAnchoredPosition(-4800,0) end
 visible=cap;stage='stage'
 say(1,string.format('负载测试 %d/%d：%d 图元 × %d 帧 = 每秒 %d 次图元更新',i,#STAGES,cap,fps,cap*fps))
end
local function finishStage()
 local avg,worst=stats(samples)
 local measured=max(.001,STAGE_SECONDS-WARMUP)
 local r={cap=visible,fps=fps,target=visible*fps,rate=done/measured,avg=avg,p95=percentile(samples,.95),worst=worst}
 results[stageIndex]=r
 say(2+stageIndex,row(r,'待判定'))
end

local function judge()
 -- 两次空载取较快的一次，代表设备本身的帧间隔
 local base=idle1
 if idle2[1]<idle1[1] then base=idle2 end
 local baseAvg,baseP95=base[1],base[2]
 say(2,string.format('空载：负载前 %.1f ms · 负载后 %.1f ms · 取 %.1f ms（约 %d 帧/秒）',
  idle1[1]*1000,idle2[1]*1000,baseAvg*1000,floor(1/max(baseAvg,.001)+.5)))
 local best
 for i=1,#results do
  local r=results[i]
  r.pass=r.avg<=max(PASS_AVG,baseAvg*1.15) and r.p95<=max(PASS_P95,baseP95*1.3) and r.rate>=r.target*PASS_RATE
  say(2+i,row(r,r.pass and '合格' or '不合格'))
  if r.pass and (not best or r.target>best.target) then best=r end
 end
 if best then
  say(1,string.format('建议负载上限：每秒 %d 次图元更新（%d 图元 × %d 帧）%s',best.target,best.cap,best.fps,
   best==results[#results] and '。所有档都合格，真实上限更高' or ''))
 else
  say(1,'建议负载上限：低于每秒 '..(STAGES[1][1]*STAGES[1][2])..' 次，请把 STAGES 改小再测一次')
 end
 print('[Test] DONE')
end

local function advance(dt)
 if not alive or not enabled or halted then return end
 layout()
 if stage=='build' then
  local from=#pool+1
  for i=from,min(POOL,from+BATCH-1) do
   pool[i]=picture(canvas,100001,-4800,0,8,8,Color(255,255,255,255))
   kinds[i]=100001
  end
  say(1,string.format('准备图片控件 %d / %d',#pool,POOL))
  if #pool>=POOL then stage='prewarm';stageTime=0;say(1,'预热中…') end
  return
 end
 if stage=='prewarm' then
  stageTime=stageTime+dt
  if stageTime>=PREWARM then beginIdle('idle1','测空载帧间隔（负载前）…') end
  return
 end
 if stage=='idle1' or stage=='idle2' then
  stageTime=stageTime+dt
  samples[#samples+1]=dt
  if stageTime>=IDLE_SECONDS then
   local m=stats(samples)
   local r={m,percentile(samples,.95)}
   if stage=='idle1' then
    idle1=r;say(2,string.format('空载（负载前）：平均 %.1f ms',m*1000));startStage(1)
   else
    idle2=r;stage='done';judge()
   end
  end
  return
 end
 if stage~='stage' then return end
 stageTime=stageTime+dt
 local counting=stageTime>WARMUP
 if counting then samples[#samples+1]=dt end
 -- 按目标速率把更新均匀摊到每次刷新，和播放器分批填充的方式一致
 owed=owed+visible*fps*dt
 local todo=floor(owed)
 owed=owed-todo
 for _=1,todo do
  cursor=cursor%visible+1
  touch(cursor)
 end
 if counting then done=done+todo end
 if stageTime>=STAGE_SECONDS then
  finishStage()
  if stageIndex<#STAGES then startStage(stageIndex+1)
  else beginIdle('idle2','测空载帧间隔（负载后）…') end
 end
end

local function fail(err)
 if halted then return err end
 halted=true
 print('[Test] ERROR stage='..tostring(stage)..' '..tostring(err))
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
 local panel=base('container',canvas);panel:SetSizeDelta(1,1);panel:SetAnchoredPosition(0,120)
 lines[1]=label(panel,'',0,200,1240,40,24)
 lines[2]=label(panel,'',0,160,1240,36,22)
 for i=1,#STAGES do lines[2+i]=label(panel,'',0,130-i*36,1260,32,18) end
 layout()
 alive=true
 print('[Test] START v2 pool='..POOL)
 pcall(function() script:EnableUpdate(true) end)
end

-- 时钟：优先 OnUpdate / OnLevelUpdate，没有时退回 Tween，与 Player.lua 相同
local source,previous,quiet=nil,nil,0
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
  if source~='tween' then print('[Test] CLOCK Tween');source='tween' end
  safeFrame(dt)
 end)
 pulse:Play()
end
function OnStart()
 if alive or halted then return end
 if xpcall(start,fail) then
  if not pcall(arm) then print('[Test] CLOCK waiting for OnUpdate') end
 end
end
local function tick(dt,name)
 if not alive or not enabled or halted or (source and source~=name) then return end
 if type(dt)=='number' and dt>0 then
  if not source then source=name;print('[Test] CLOCK '..name) end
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
