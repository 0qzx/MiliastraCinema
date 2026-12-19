
for i=1,#frames do
 local s=dataAt(i)
 local n,p,state=basePicture(s,CAP)
 assert(n>0 and n<=CAP and p==#s and state==65536,'decode '..i..' '..n..' '..p..' '..#s..' '..state)
end
OnEnable();OnStart()
assert(alive and not halted,stage)
local function step(n)
 for i=1,n do OnUpdate(1/60);assert(not halted,stage) end
end
if MODE=='trigger' then
 local play,stop=handlers[SIGNAL.play],handlers[SIGNAL.stop]
 assert(play and stop);play();play();step(math.ceil(CAP/4)+12)
 assert(stage=='play',stage)
 local before=tm;play();assert(tm==before)
 stop();assert(stage=='preheat' and canvas.y==-5000)
 assert(not stats[SIGNAL.finish]);play();stop();step(12)
 assert(stage=='idle' and current==1 and canvas.y==-5000,stage)
 play();assert(stage=='play' and current==1 and canvas.y>-1000,stage)
 step(math.ceil(DURATION*60)+12)
 assert(stage=='idle' and canvas.y==-5000,stage)
 if NOTICE then assert(stats[SIGNAL.finish]==1 and stats[SIGNAL.ready]==1 and (stats[SIGNAL.event] or 0)==#marks) end
 play();step(13);assert(stage=='play' or DURATION<.2)
elseif MODE=='loop' then
 step(math.ceil(CAP/4)+math.ceil(DURATION*60*2)+15)
 assert(stage=='play' and ui.round>=2 and not stats[SIGNAL.finish])
else
 step(math.ceil(CAP/4)+math.ceil((DURATION+LEAD)*60)+18)
 assert(stage=='complete' and ui.round==1)
 if NOTICE then assert(stats[SIGNAL.finish]==1) end
 if #score>0 then assert(stats[SIGNAL.music] and stats[SIGNAL.music]>0) end
 assert(ui.hit.click());step(60+math.ceil(LEAD*60));assert(stage=='play' or DURATION<1)
end
OnDestroy();assert(not alive and not handlers[SIGNAL.play])
