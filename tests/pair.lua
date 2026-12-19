local fp=assert(io.open("src/player.lua.in","rb"))
local s=fp:read("*a")
fp:close()
local function between(a,b) local i=assert(s:find(a,1,true)) return s:sub(i,assert(s:find(b,i,true))-1) end
local run=assert(load("local DM={sel={}}\n"..between("local SENTS=","local function textWidth")..between("local function two()","local function rgb(").."local function dmRefresh() end\n"..between("local function slot(i)","local function dmClose()")..[[
for a=1,63 do for b=0,63 do
 local t,z,x,y,c=dmUnpack(dmPack(4095,0,a,b,7))
 assert(t==4095 and z==0 and c==7 and dmText(z,x,y)==WORDS[a]..(WORDS[b] or ""))
end end
for b=1,16 do assert(dmText(0,0,b)==QUICK[b]) end
S.s=0 S.a=0 S.b=0 S.cat=5 pick(2) assert(two() and dmText(S.s,S.a,S.b)=='BGM')
S.cat=3 pick(4) assert(dmText(S.s,S.a,S.b)=='BGM好听')
S.cat=2 pick(6) assert(dmText(S.s,S.a,S.b)=='BGM，好听')
S.cat=1 pick(1) assert(not two() and dmText(S.s,S.a,S.b)==QUICK[1])
print('DM PASS')
]]))
run()
