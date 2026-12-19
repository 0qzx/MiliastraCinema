for i=1,#frames do
 local s=dataAt(i)
 local n,p,state=basePicture(s,CAP)
 assert(n>0 and n<=CAP and p==#s and state==65536)
end
OnEnable();OnStart()
local function step(n) for i=1,n do OnUpdate(1/60);assert(not halted,stage) end end
for i=1,400 do if stage=='play' then break end;step(1) end
assert(stage=='play',stage);assert(DM.btn,DM.err)
local I=DM.input
handlers['自身弹幕存档'](nil,{{'12|1|2|0|好看'}})
handlers['弹幕就绪'](nil,{true})
assert(I.synced and DM.upload)
DM.btn.click();local at=tm;step(90);assert(tm==at and DM.open)
local function typein(k,w)
 for c in k:gmatch('.') do DM.imeKey[c].click() end
 for i=1,6 do if I.options[i].tx.text==w then I.options[i].click();return end end
 error(k..' '..I.options[1].tx.text)
end
typein('fnn','芙宁娜');dmClose();assert(I.text=='芙宁娜');DM.btn.click();typein('haoting','好听')
I.a.click();I.settings[4].click();I.settings[2].click();I.settings[8].click()
assert(I.pos==1 and I.size==1 and I.style and I.text=='芙宁娜好听')
DM.sendChip.click();assert(not DM.open,I.msg.text)
assert(#I.parts==1 and I.parts[1]:find('␞',1,true));assert(stats['弹幕发送']==1)
assert(logs[#logs][2][1][1]==I.parts[1])
handlers['弹幕存档下发'](nil,{['弹幕码列表']={[0]=I.parts[1]}})
step(10);assert(tm>at and #DM.list==2 and #DM.live==2 and #DM.saved==0)
-- actual batch request and return
while not stats['弹幕请求'] and stage=='play' do step(1) end
assert(stats['弹幕请求']==1)
handlers['弹幕获取完成'](nil,{['批次']=1,['成功']=true})
-- cool-down while paused, then reject invalid text
DM.btn.click();step(183);I.text='你好|测试';DM.sendChip.click();assert(DM.open and stats['弹幕发送']==1)
I.text='再看一遍';I.parts={};for i=1,9 do I.parts[i]=tostring(i)..string.rep('好',899) end
DM.sendChip.click();assert(#I.parts==9 and I.parts[1]:sub(1,1)=='2' and I.parts[9]:find('再看一遍',1,true))
step(240);assert(stage=='complete',stage);assert(ui.hit.click())
for i=1,150 do if stage=='play' then break end;step(1) end
assert(stage=='play');OnDestroy();assert(not handlers['自身弹幕存档'])
io.stderr:write('PASS free DM\n')
