using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
namespace Cinema {
 // Frame-local range asymmetric numeral system. Printable byte alphabet safe inside Lua strings.
 class Book {
  public int[] freq,sum;
  public int m;
  public Book(int n,int total){freq=new int[n];sum=new int[n];m=total;}
  public string Build(){
   // Symbols absent from all frames never need a nonzero frequency.
   int count=freq.Sum(),slots=m-freq.Count(v=>v!=0),c=0,last=0,used=0;
   int end=Array.FindLastIndex(freq,v=>v!=0)+1;
   StringBuilder text=new StringBuilder("book(\"");
   for(int k=0;k<end;k++){
    c+=freq[k];sum[k]=last;
    if(freq[k]!=0)used++;
    int next=used+(int)((long)c*slots/count);
    int n=freq[k]=next-last;last=next;
    while(n>=46){text.Append(Pack.A[46+n%46]);n/=46;}
    text.Append(Pack.A[n]);
   }
   return text.Append("\")").ToString();
  }
  public void Write(int symbol,ref int state,char[] buf,ref int at){
   int f=freq[symbol];if(f<=0)throw new InvalidDataException("帧符号超出频率表。");
   while(state>=f*(65536/m*92)){buf[--at]=Pack.A[state%92];state/=92;}
   state=state/f*m+state%f+sum[symbol];
  }
 }
 class Ink {
  public int[] map=new int[262144],colors;
  public string palette;
  public static int Bin(Shape s){return (s.r>>2)*4096+(s.g>>2)*64+(s.b>>2);}
  public Ink(Frame[] source,int maxColors){
   long[] r=new long[262144],g=new long[262144],b=new long[262144],n=new long[262144];
   foreach(Frame f in source)if(f.items!=null)foreach(Shape t in f.items){
    int i=Bin(t);int mass=1+Math.Min(9,Math.Min((int)t.w,t.h)/18);
    n[i]+=mass;r[i]+=mass*t.r;g[i]+=mass*t.g;b[i]+=mass*t.b;
   }
   var used=Enumerable.Range(0,n.Length).Where(i=>n[i]>0).ToArray();
   colors=new int[Math.Min(maxColors,used.Length)];
   Action<int,int,int,int> split=null;
   split=(a,len,k,parts)=>{
    if(parts==1){
     long R=0,G=0,B=0,N=0;
     for(int u=a;u<a+len;u++){int i=used[u];map[i]=k;R+=r[i];G+=g[i];B+=b[i];N+=n[i];}
     colors[k]=(int)(((R+N/2)/N*256+(G+N/2)/N)*256+(B+N/2)/N);return;
    }
    int best=-1,shift=0;
    for(int s=0;s<=12;s+=6){
     int lo=63,hi=0;for(int j=a;j<a+len;j++){int t=(used[j]>>s)&63;lo=Math.Min(lo,t);hi=Math.Max(hi,t);}
     if(hi-lo>best){best=hi-lo;shift=s;}
    }
    int left=parts/2,half=len*left/parts;
    if(len>parts)Array.Sort(used,a,len,Comparer<int>.Create((x,y)=>(((x>>shift)&63)-((y>>shift)&63))));
    // Allocate more entries to dense regions while keeping rare colors represented.
    if(len>parts){
     long weight=0,partial=0;
     for(int j=a;j<a+len;j++)weight+=n[used[j]];
     for(int j=a;j<a+half;j++)partial+=n[used[j]];
     int ideal=(int)Math.Round(parts*(.55*partial/weight+.45*half/len));
     left=Math.Min(Math.Min(half,parts-1),Math.Max(Math.Max(parts-(len-half),1),ideal));
    }
    split(a,half,k,left);split(a+half,len-half,k+left,parts-left);
   };
   split(0,used.Length,0,colors.Length);
   palette=String.Concat(colors.Select(v=>Pack.Code(v,4)));
  }
 }
 // The encoded ranges are x<1536, y<864, r<1440, c<4608 and w,h<215.
 struct Word {public ushort x,y,r,c;public byte w,h;}
 public class Pack {
  public static readonly string A=new String(Enumerable.Range(33,94).Where(i=>i!=34&&i!=92).Select(i=>(char)i).ToArray());
  public static string Code(int v,int n){
   char[] s=new char[n];for(int i=n-1;i>=0;i--){s[i]=A[v%92];v/=92;}
   if(v!=0)throw new Exception("编码值超界。");return new string(s);
  }
  static int[] offsets={0,180,360,720,900,1260,1440};
  static int[] sizes;
  static int Size(int v){
   int i=Array.BinarySearch(sizes,v);if(i>=0)return i;
   i=~i;if(i==sizes.Length)return i-1;
   return i>0&&v-sizes[i-1]<=sizes[i]-v?i-1:i;
  }
  static Word Convert(Shape s,Ink ink){
   return new Word{x=(ushort)((s.x*6+5)/11),y=(ushort)((s.y*6+5)/11),w=(byte)Size(s.w),h=(byte)Size(s.h),
    r=(ushort)(offsets[s.t]+s.a%(offsets[s.t+1]-offsets[s.t])),c=(ushort)ink.map[Ink.Bin(s)]};
  }
  static Shape ShapeOf(Word u,int rgb){
   int t=0;while(u.r>=offsets[t+1])t++;
   return new Shape{x=(short)Math.Round(u.x*11.0/6),y=(short)Math.Round(u.y*11.0/6),w=(short)sizes[u.w],h=(short)sizes[u.h],
    a=(short)(u.r-offsets[t]),t=(short)t,b=(short)(rgb&255),g=(short)(rgb>>8&255),r=(short)(rgb>>16)};
  }
  Book high=new Book(170,2048),rot=new Book(1440,8192),color=new Book(4608,16384);
  Book[] width=Enumerable.Range(0,5).Select(x=>new Book(215,1024)).ToArray(),height=Enumerable.Range(0,9).Select(x=>new Book(215,1024)).ToArray();
  Book Width(int i){return width[i<16?0:i<64?1:i<256?2:i<768?3:4];}
  string Books(){
   return "local bchigh="+high.Build()+"\nlocal bcrot="+rot.Build()+"\nlocal bcink="+color.Build()+
    "\nlocal bcwidth={"+String.Join(",",width.Select(t=>t.Build()))+"}\nlocal bcheight={"+String.Join(",",height.Select(t=>t.Build()))+"}";
  }
  // Each of the five symbols emits at most three digits, plus two raw coordinates.
  char[] reverse=new char[2000*17];
  void Payload(Word[] list,int n,StringBuilder result){
   if(n*17>reverse.Length)reverse=new char[n*17];
   char[] buf=reverse;
   int state=65536,at=buf.Length;
   for(int i=n-1;i>=0;i--){
    Word v=list[i];buf[--at]=A[v.y%92];buf[--at]=A[v.x%92];
    color.Write(v.c,ref state,buf,ref at);height[v.w/24].Write(v.h,ref state,buf,ref at);Width(i).Write(v.w,ref state,buf,ref at);
    rot.Write(v.r,ref state,buf,ref at);high.Write(v.x/92*10+v.y/92,ref state,buf,ref at);
   }
   result.Append(Code(n,2)).Append(Code(state,4)).Append(buf,at,buf.Length-at);
  }
  static string BuildHeader(Job job,Ink ink,Pack pack,string template){
   Project p=job.p;
   Dictionary<string,string> xs=new Dictionary<string,string>{
    {"templates",String.Format("{{container={0},image={1},text={2},cursor={3}}}",p.container,p.image,p.text,p.cursor)},
    {"signals","{play='"+p.Signal("播放")+"',stop='"+p.Signal("停止")+"',ready='"+p.Signal("就绪")+"',event='"+p.Signal("事件")+"',music='音乐旋律',finish='"+(p.mode=="cinema"?"播放完成":p.Signal("完成"))+"'}"},
    {"events","{"+String.Join(",",p.events.Select(c=>"{"+F(c.at)+","+c.id+"}"))+"}"},
    {"mode",p.mode},{"key",p.blackKey>=0?"true":"false"},{"threshold",p.blackKey.ToString()},{"notice",p.signals?"true":"false"},
    {"duration",F(job.duration)},{"fps",p.fps.ToString()},{"lead",F(p.lead)},{"palette",ink.palette},{"books",pack.Books()},
    {"cues",job.subtitleData},{"score",job.scoreData},{"fit",job.fitData??""},{"area",Area(p)}
   };
   return Regex.Replace(Danmaku(template,p),@"@@([a-z]+)@@",m=>m.Groups[1].Value=="cap"?"@@cap@@":xs[m.Groups[1].Value]);
  }
  // 异步弹幕：模板里用 -- DM_BEGIN / -- DM_END 包住的整段代码。没开启时整段删掉，导出的脚本里不留任何弹幕代码。
  static string Danmaku(string template,Project p){
   if(p.danmaku&&p.mode=="cinema")return template;
   return Regex.Replace(template,@"^-- DM_BEGIN\r?\n.*?^-- DM_END\r?\n","",RegexOptions.Singleline|RegexOptions.Multiline);
  }
  // 播放区域：默认全屏时不插入任何代码（输出与旧版逐字节一致）。小窗时缩放画布、移到指定位置，
  // 四块遮罩改成画布外一圈窄边框，不再盖住游戏画面。
  static string Area(Project p){
   if(!p.Windowed())return "";
   return "do\n local AX,AY,AS,on="+F(p.areaX)+","+F(p.areaY)+","+F(p.areaScale)+",false\n"+
    " layout=function()\n  local ok,w,h=pcall(game.GetUICanvasSize)\n  if not ok or not w or not h or w<=0 or h<=0 then w,h=1280,720 end\n"+
    "  if w==cw and h==ch then return end\n  local k=min(w/1280,h/720)\n  canvas:SetLocalScale(k*AS,k*AS,1)\n"+
    "  local a,b,cx,cy,edge=640*k*AS,360*k*AS,AX*k,AY*k,40*k*AS\n"+
    "  for i=1,#refs do\n   local u=refs[i]\n   local sign=i%2==0 and 1 or -1\n"+
    "   if i<3 then u:SetSizeDelta(edge,2*b+2*edge);u:SetAnchoredPosition(cx+sign*(a+edge/2),cy)\n"+
    "   else u:SetSizeDelta(2*a+2*edge,edge);u:SetAnchoredPosition(cx,cy+sign*(b+edge/2)) end\n  end\n"+
    "  cw,ch=w,h\n  if on then canvas:SetAnchoredPosition(cx,cy) end\n end\n"+
    " local show,hide=reveal,conceal\n reveal=function()\n  show();on=true\n  local w,h=cw>0 and cw or 1280,ch>0 and ch or 720\n  local k=min(w/1280,h/720)\n  canvas:SetAnchoredPosition(AX*k,AY*k)\n end\n"+
   " conceal=function() hide();on=false end\nend\n";
  }
  // 图片模式：图元转成 x、y、宽、高、旋转（各两位）和 RGB（四位）的 92 进制文本，和播放器用同一套网格与尺寸表。
  public static string Still(Shape[] items,int keyThreshold,out int count){
   if(sizes==null){
    string template;using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("player")))template=r.ReadToEnd();
    sizes=Regex.Match(template,@"local sizes=\{([\d,]+)\}").Groups[1].Value.Split(',').Select(Int32.Parse).ToArray();
   }
   var sb=new StringBuilder();count=0;
   for(int i=0;i<items.Length;i++){
    var s=items[i];
    if(keyThreshold>=0&&(i==0||Math.Max(s.r,Math.Max(s.g,s.b))<=keyThreshold))continue;
    int x=(s.x*6+5)/11,y=(s.y*6+5)/11,w=Size(s.w),h=Size(s.h),r=offsets[s.t]+s.a%(offsets[s.t+1]-offsets[s.t]);
    sb.Append(Code(Math.Max(0,Math.Min(8463,x)),2)).Append(Code(Math.Max(0,Math.Min(8463,y)),2)).Append(Code(w,2)).Append(Code(h,2)).Append(Code(r,2)).Append(Code((s.r<<16)|(s.g<<8)|s.b,4));
    count++;
   }
   return sb.ToString();
  }
  public static string F(double x){return x.ToString("0.########",CultureInfo.InvariantCulture);}
  public static void Encode(Job j){
   string template;using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("player")))template=r.ReadToEnd().Replace("\r","");
   sizes=Regex.Match(template,@"local sizes=\{([\d,]+)\}").Groups[1].Value.Split(',').Select(Int32.Parse).ToArray();
   var ink=new Ink(j.frames,Math.Min(4608,(int)(j.p.budgetMB*12500)));var coder=new Pack();
   var words=new Word[j.frames.Length][];
   foreach(var f in j.frames){
    if(f.alias>=0)continue;
    Word[] arr=words[f.id]=new Word[f.items.Length-f.keep];
    for(int i=0;i<arr.Length;i++){
     Word u=arr[i]=Convert(f.items[f.keep+i],ink);
     coder.high.freq[u.x/92*10+u.y/92]++;coder.rot.freq[u.r]++;coder.Width(i).freq[u.w]++;coder.height[u.w/24].freq[u.h]++;coder.color.freq[u.c]++;
    }
   }
   string head=BuildHeader(j,ink,coder,template);
   int max=(int)(j.p.budgetMB*1000000),overhead=Encoding.UTF8.GetByteCount(head)+j.frames.Length*12;
   int baseBytes=Encoding.UTF8.GetByteCount(head)-7;
   int capMarker=head.IndexOf("@@cap@@",StringComparison.Ordinal);
   int total=words.Where(w=>w!=null).Sum(w=>w.Length);
   double scale=Math.Min(1,Math.Max(.002,(max-overhead)/(7.7*Math.Max(1,total))));
   // Reused keys support several frames. Protect their early detail during tight exports.
   bool[] keys=new bool[j.frames.Length];foreach(Frame f in j.frames)if(f.reference>=0)keys[f.reference]=true;
   StringBuilder best=null;double ok=0,bad=1.01;
   int[] bestN=null;
   for(int attempt=0;attempt<14;attempt++){
    j.cancel.ThrowIfCancellationRequested();j.report(87+Math.Min(8,attempt),"压缩帧数据 · 第 "+(attempt+1)+" 次容量校验");
    StringBuilder buf=new StringBuilder("\nframes={\n");int cap=0;
    foreach(var f in j.frames)if(f.alias<0){
     double share=keys[f.id]?scale*(1+.80*(1-scale)):scale;
     f.n=Math.Min(words[f.id].Length,Math.Max(f.keep>0?0:1,(int)Math.Round(words[f.id].Length*share)));
    }
    foreach(var f in j.frames){
     if((f.id&63)==0)j.cancel.ThrowIfCancellationRequested();
     if(f.alias>=0){buf.Append(f.alias+1).Append(",\n");continue;}
     int n=f.n;
     int count=n;buf.Append('"');
     if(f.reference<0)buf.Append("!!");
     else{
      int len=j.frames[f.reference].n;buf.Append(Code(f.reference+1,2));
      if(Array.IndexOf(f.flags,(byte)2,0,len)<0)buf.Append(A[91]);
      else foreach(int z in f.shifts)buf.Append(A[z/2+45]);
      StringBuilder recolor=new StringBuilder();int kept=0;
      for(int k=0;k<len;k+=13){
       int bits=0;
       for(int b=0;b<13&&k+b<len;b++){
        int mode=f.flags[k+b];bits|=mode<<(2*b);
        if(mode==3)recolor.Append(Code(ink.map[Ink.Bin(f.items[kept])],2));
        if(mode>0)kept++;
       }
       buf.Append(Code(bits%8192,2)).Append(Code(bits/8192,2));
      }
      buf.Append(Code(kept,2)).Append(Code(recolor.Length/2,2)).Append(recolor);count+=kept;
     }
     cap=Math.Max(cap,count);coder.Payload(words[f.id],n,buf);buf.Append("\",\n");
    }
    // Only the header may contain non-ASCII text. Do not create a full Lua string on failed passes.
    buf.Append("}\n");
    int size=baseBytes+cap.ToString().Length+buf.Length;
    if(size<=max){
     ok=scale;best=buf;bestN=j.frames.Select(f=>f.n).ToArray();j.peak=cap;
     if(size>=max*.986||scale>=1)break;
    }else bad=scale;
    double next=scale*Math.Max(.025,(max-overhead)*.994/Math.Max(1,size-overhead));
    if(next<=ok||next>=bad)next=(ok+bad)*.5;
    // Discrete palette and mask costs can leave every proportional guess just above budget.
    if(attempt>=5 && best==null)next=bad*(attempt==5?.98:.5);
    if(attempt==12&&best==null)next=0;
    scale=Math.Min(1,next);
   }
   if(best==null)throw new Exception("此预算不足以保存时间轴。请增大容量或缩短片段。");
   best.Insert(0,head.Remove(capMarker,7).Insert(capMarker,j.peak.ToString()));
   j.script=best.ToString();j.bytes=Encoding.UTF8.GetByteCount(j.script);
   if(j.bytes>max)throw new Exception("文件超过预算，请降低图元数或缩短片段。");
   j.report(96,"重建导出预览");
   foreach(Frame f in j.frames.OrderBy(x=>x.reference>=0)){
    if((f.id&31)==0)j.cancel.ThrowIfCancellationRequested();
    if(f.alias>=0)continue;
    var display=new List<Shape>();
    if(f.reference>=0){
     var key=j.frames[f.reference].Display;
     for(int k=0;k<key.Length;k++){
      int mode=f.flags[k];if(mode==0)continue;
      Shape a=key[k];
      if(mode==2){
       Word u=words[f.reference][k];int tile=2*(Math.Min(7,u.x/192)+8*Math.Min(4,u.y*5/864));
       a.x=(short)Math.Round((u.x+f.shifts[tile])*11.0/6);a.y=(short)Math.Round((u.y+f.shifts[tile+1])*11.0/6);
      }else if(mode==3){
       int rgb=ink.colors[ink.map[Ink.Bin(f.items[display.Count])]];
       a.r=(short)(rgb>>16);a.g=(short)(rgb>>8&255);a.b=(short)(rgb&255);
      }
      display.Add(a);
     }
    }
    for(int i=0;i<bestN[f.id];i++){var u=words[f.id][i];display.Add(ShapeOf(u,ink.colors[u.c]));}
    f.Display=display.ToArray();f.Display[0].w=2816;f.Display[0].h=1584;
    if(!j.keepItems)f.items=null;
   }
  }
 }
}