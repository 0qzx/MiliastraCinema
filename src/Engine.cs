using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Reflection;

namespace Cinema {
 public class Cue {
  public double at; public int id; public string label;
  // 文本格式：秒=编号，后面可以跟一个空格和名称，例如 0.45=1 命中
  public static Cue Parse(string token){
   var a=token.Replace('＝','=').Split(new[]{'='},2);int id;double t;
   if(a.Length!=2)return null;
   var rest=a[1].Trim().Split(new[]{' ','\t','　'},2,StringSplitOptions.RemoveEmptyEntries);
   if(rest.Length==0||!Int32.TryParse(rest[0],out id)||!Double.TryParse(a[0].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out t))return null;
   return new Cue{at=t,id=id,label=rest.Length>1?rest[1].Trim():null};
  }
  public string Text(){return F(at)+"="+id+(String.IsNullOrEmpty(label)?"":" "+label);}
  static string F(double v){return v.ToString("0.#####",CultureInfo.InvariantCulture);}
 }
 public class Project {
  public bool denseFlow,residualFit,localRepair;
  public int schema=1, searchStrength=0;
  public int Strength(){return searchStrength>0?searchStrength:quality=="fine"?82:quality=="quick"?14:38;}
  public string input="@demo", mode="trigger", name="星芒", framing="fit", quality="fine", srt="", midi="", music="auto", keyMode="black";
  public int width=704;   // 拟合分辨率（16:9 宽度）。存储和播放始终按 704 宽的网格，越大越细、越慢
  public static readonly int[] Widths={512,704,960,1280,1920};
  public int Height(){return width*9/16;}
  public const int MaxCap=8000;   // 每帧图元数用两位 92 进制记录，上限 8463
  public int keyColor=0x00B140, keyTolerance=28;   // 抠像背景色（RGB）与容差，只在 keyMode 为 green、white、color 时使用
  public double start=0,end=0,budgetMB=2,lead=0;
  public double areaX=0,areaY=0,areaScale=1;   // 播放区域：中心相对屏幕中心的偏移（按 1280×720 画布计）和缩放，只用于触发和循环
  public bool Windowed(){return areaScale!=1||areaX!=0||areaY!=0;}
  public int fps=16, cap=640, blackKey=-1, container=1073741849,image=1073741847,text=1073741850,cursor=1073741848;
  public bool signals=true, reuse=true, drums=false, danmaku=false;   // danmaku：独立播放时导出异步弹幕，关闭时 Player.lua 不含弹幕代码
  public Cue[] events=new Cue[0];
  public string Signal(string s){return name+s;}
  public void Check(){
   if(searchStrength<0||searchStrength>2000)throw new Exception("搜索强度应为 1–2000 的整数，0 表示跟随预设。");
   if(schema!=1||!Regex.IsMatch(name??"",@"\A[\u4e00-\u9fffA-Za-z0-9_]{1,16}\z"))throw new Exception("请用 1–16 个中文、字母、数字或下划线命名。");
   if(!new[]{"cinema","loop","trigger"}.Contains(mode)||!new[]{"fit","crop"}.Contains(framing)||!new[]{"quick","balanced","fine"}.Contains(quality))throw new Exception("模式、构图或精度无效。");
   if(!(fps>=1&&fps<=30&&cap>=16&&cap<=MaxCap&&budgetMB>=.1&&budgetMB<=20&&start>=0&&start<1e6&&end>=0&&end<1e6&&lead>=0&&lead<=1.5&&blackKey>=-1&&blackKey<=200))throw new Exception("检查范围：1–30 帧/秒，16–"+MaxCap+" 图元，0.1–20 MB，提前量 0–1.5 秒，抠黑 -1 至 200。");
   if(!Widths.Contains(width))throw new Exception("拟合分辨率宽度应为 512、704、960、1280 或 1920。");
   int[] ids={container,image,text,cursor};
   if(ids.Any(x=>x<=0)||ids.Distinct().Count()!=4)throw new Exception("四个模板索引必须为不同的正整数。");
   if(mode=="cinema"&&blackKey>=0)throw new Exception("请在触发或循环模式使用黑底抠像。");
   if(mode!="cinema"&&lead>0)throw new Exception("只有独立播放支持音乐提前量。");
   if(events==null||events.Length>256||events.Any(c=>c==null||c.id<=0||!(c.at>=0)))throw new Exception("事件需要非负秒数与正整数编号，最多 256 条。");
   if(events.Any(c=>c.label!=null&&(c.label.Length>16||c.label.IndexOfAny(new[]{',','，','=','＝',';','；','"','\\'})>=0)))throw new Exception("事件名称最多 16 个字，不能含逗号、等号、分号或引号。");
   if(!signals&&(events.Length>0||!String.IsNullOrEmpty(midi)))throw new Exception("音乐和时间点事件需要开启回传信号。");
   if(!new[]{"auto","classic","fit"}.Contains(music??""))throw new Exception("音色应为 auto、classic 或 fit。");
   if(!new[]{"black","green","white","color"}.Contains(keyMode??""))throw new Exception("抠像方式应为 black、green、white 或 color。");
   if(keyColor<0||keyColor>0xFFFFFF||keyTolerance<1||keyTolerance>200)throw new Exception("抠像背景色应为 RGB 颜色，容差 1–200。");
   if(keyMode!="black"&&blackKey<0)throw new Exception("绿幕、白底和指定颜色抠像需要先开启抠像。");
   if(!(areaScale>=.2&&areaScale<=1&&Math.Abs(areaX)<=640&&Math.Abs(areaY)<=360))throw new Exception("播放区域：缩放 0.2–1，水平偏移 ±640，垂直偏移 ±360。");
   if(mode=="cinema"&&Windowed())throw new Exception("独立播放始终全屏，播放区域只用于触发和循环模式。");
   if(danmaku&&mode!="cinema")throw new Exception("异步弹幕只用于独立播放模式。");
   events=events.OrderBy(c=>c.at).ToArray();
  }
  public double Length(double duration){
   double e=end==0?duration:end;
   if(e>duration+.002||e<=start||e-start<.033)throw new Exception("请检查片段起止秒数。原片长 "+duration.ToString("0.###")+" 秒，结束填 0 表示到片尾。");
   if(events.Any(c=>c.at>=e-start))throw new Exception("事件时间须小于片段长度，按截取后的相对秒数填写。");
   if((e-start)*fps>8000.00001)throw new Exception("单段最多 8000 帧，请缩短片段或降低帧率。");
   return e-start;
  }
  public static Project Load(string path){
   var js=new JavaScriptSerializer();string raw=File.ReadAllText(path);
   var p=From(js,js.Deserialize<Dictionary<string,object>>(raw),Path.GetDirectoryName(Path.GetFullPath(path)));
   p.Check();return p;
  }
  // 队列文件是项目数组，规则和单个项目一致；相对路径按队列文件所在目录解析。
  public static List<Project> LoadMany(string path){
   var js=new JavaScriptSerializer();string raw=File.ReadAllText(path);
   var arr=js.Deserialize<object[]>(raw);
   if(arr==null||arr.Length==0)throw new Exception("队列文件应为非空的项目数组。");
   var dir=Path.GetDirectoryName(Path.GetFullPath(path));
   var list=new List<Project>();
   foreach(var o in arr){
    var d=o as Dictionary<string,object>;
    if(d==null)throw new Exception("队列里的每一项都应是项目对象。");
    list.Add(From(js,d,dir));
   }
   return list;
  }
  static Project From(JavaScriptSerializer js,Dictionary<string,object> obj,string dir){
   foreach(var k in obj.Keys)if(typeof(Project).GetField(k)==null)throw new Exception("未知配置项 "+k);
   if(!obj.ContainsKey("input"))throw new Exception("配置缺少 input。");
   var p=js.ConvertToType<Project>(obj);
   if(p.input!="@demo")p.input=Path.Combine(dir,p.input);
   if(!String.IsNullOrEmpty(p.srt))p.srt=Path.Combine(dir,p.srt);
   if(!String.IsNullOrEmpty(p.midi))p.midi=Path.Combine(dir,p.midi);
   return p;
  }
 }
 [StructLayout(LayoutKind.Sequential,Pack=2)]
 public struct Shape { public short x,y,w,h,a,t,b,g,r; }
 public class Movie: IDisposable {
  [DllImport("CinemaCore.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int movieOpen(string path,out IntPtr handle,[Out] double[] info);
  [DllImport("CinemaCore.dll")] static extern int movieRead(IntPtr handle,double time,[Out] byte[] pixels,int crop);
  [DllImport("CinemaCore.dll")] static extern int movieReadSized(IntPtr handle,double time,[Out] byte[] pixels,int crop,int w,int h);
  [DllImport("CinemaCore.dll")] static extern void movieClose(IntPtr handle);
  IntPtr handle;
  public double[] info={3,704,396,30};
  public const int Size=704*396*3;
  public readonly int W=704,H=396;   // 输出帧尺寸
  public int Bytes{get{return W*H*3;}}
  public Movie(string path):this(path,704){}
  public Movie(string path,int width){
   W=width;H=width*9/16;
   if(path=="@demo")return;
   if(!File.Exists(path))throw new Exception("找不到本地视频，请重新选择。");
   int hr=movieOpen(Path.GetFullPath(path),out handle,info);
   if(hr<0||!(info[0]>0)){Dispose();throw new Exception("Windows 无法解码这个文件，请尝试 H.264 MP4。错误 "+hr.ToString("X8"));}
  }
  public void Dispose(){if(handle!=IntPtr.Zero){movieClose(handle);handle=IntPtr.Zero;}}
  public byte[] Read(double t,bool crop){
   byte[] pixels=new byte[Bytes];ReadInto(t,crop,pixels);return pixels;
  }
  internal void ReadInto(double t,bool crop,byte[] pixels){
   if(pixels==null||pixels.Length!=Bytes)throw new ArgumentException("帧缓冲大小错误。");
   if(handle==IntPtr.Zero){Demo(pixels,t,W,H);return;}
   int hr=W==704?movieRead(handle,t,pixels,crop?1:0):movieReadSized(handle,t,pixels,crop?1:0,W,H);
   if(hr<0)throw new Exception("读取 "+t.ToString("0.000")+" 秒失败。请转为 H.264 MP4 再试。错误 "+hr.ToString("X8"));
  }
  // Procedural example with a moving four-point star and concentric waves.
  static void Demo(byte[] p,double t,int W,int H){
   double a=t*2.0944,cs=Math.Cos(a),sn=Math.Sin(a),x0=352+94*sn,y0=198-36*Math.Sin(a*2),z=704.0/W;
   for(int j=0,k=0;j<H;j++)for(int i=0;i<W;i++){
    double x=(W==704?i:(i+.5)*z-.5)-x0,y=(W==704?j:(j+.5)*z-.5)-y0,d=Math.Sqrt(x*x+y*y),s=1.1+.3*Math.Sin(a*3);
    double u=Math.Abs(cs*x+sn*y),v=Math.Abs(cs*y-sn*x);
    double flare=d<84*s?.52-.34*d/(84*s):0;
    double z1=Math.Abs(x*cs+y*sn-142*s),z2=Math.Abs(y*cs-x*sn);
    double z3=Math.Abs(x*cs+y*sn+142*s);
    bool satellite=(Math.Min(z1,z3)*1.4+z2*.65<14)||(Math.Abs(z2-106*s)+Math.Abs(u-95*s)<6);
    double ring=Math.Abs(d-87*s)<2.6||Math.Abs(d-102*s)<1?1:0;
    double star=(Math.Max(u,v)+3.9*Math.Min(u,v)<74*s||satellite)?1:0;
    if(Math.Abs(d-116*s)<1.2&&Math.Min(u,v)>27*s)ring=.68;
    if(Math.Abs(d-101*s)<4.2&&Math.Min(u,v)<3.5)star=1;
    p[k++]=(byte)Math.Min(255,flare*210+ring*250+star*140);
    p[k++]=(byte)Math.Min(255,flare*158+ring*215+star*224);
    p[k++]=(byte)Math.Min(255,flare*65+ring*40+star*255);
   }
  }
 }
 public class Frame {
  public int id,alias=-1,reference=-1;
  public Shape[] items;
  public byte[] flags;
  public short[] shifts;
  public int keep, n;
  public Shape[] Display;
 }
 public class Job {
  [DllImport("CinemaCore.dll")] static extern int delta(byte[] image,int n,int quality,Shape[] key,int len,int limit,short[] moves,[Out]byte[] flags,[Out] Shape[] dst,[Out]double[] metrics,[In]int[] stopped);
  [DllImport("CinemaCore.dll")] static extern int deltaSized(byte[] image,int w,int h,int n,int quality,Shape[] key,int len,int limit,short[] moves,[Out]byte[] flags,[Out] Shape[] dst,[Out]double[] metrics,[In]int[] stopped);
  [DllImport("CinemaCore.dll")] static extern int identical(byte[] a,byte[] b);
  [DllImport("CinemaCore.dll")] static extern int identicalSized(byte[] a,byte[] b,int bytes);
  static bool Same(byte[] a,byte[] b){return a.Length==Movie.Size?identical(a,b)!=0:identicalSized(a,b,a.Length)!=0;}
  readonly int[] stopped=new int[1];
  public string[] subtitles;
  public string subtitleData,scoreData,fitData="",musicKind="";
  public double seconds,average,sourceFps;
  public void Preflight(double sourceDuration){
   p.Check();
   duration=p.Length(sourceDuration);
   frames=new Frame[(int)Math.Ceiling(duration*p.fps-1e-7)];
   subtitleData=Tracks.Subtitles(this);scoreData=Tracks.Midi(this);
  }
  [DllImport("CinemaCore.dll")] static extern void refine(int keep,[In,Out]Shape[] items,int count,int w,int h,byte[] img,int passes);
  [DllImport("CinemaCore.dll")] static extern void render(Shape[] items,int n,int w,int h,[In,Out]byte[] dst);
  [DllImport("CinemaCore.dll")] static extern void refineMask(int keep,[In,Out]Shape[] items,int count,int w,int h,byte[] img,int passes,byte[] mask);
  [DllImport("CinemaCore.dll")] static extern int deltaPrior(byte[] image,int w,int h,int n,int quality,Shape[] key,int len,int limit,short[] moves,[Out]byte[] flags,[Out] Shape[] dst,[Out]double[] metrics,[In]int[] stopped,Shape[] prior,int np,float alpha,[Out]byte[] mark);
  public Project p;
  public Frame[] frames;
  public double duration;
  public int bytes,peak,notes,captions,drumHits,drumDropped,folded,voices;
  public string script,folder;
  public bool keepItems;   // 保留原始图元，之后可以不重新拟合、只重新编码（联合导出时加入或去掉音乐）
  public Action<int,string> report=delegate{};
  public CancellationToken cancel;
  public Job(Project proj){p=proj;}
  static double Diff(byte[] a,byte[] b){
   long sum=0;for(int i=0;i<a.Length;i+=15)sum+=Math.Abs(a[i]-b[i])+Math.Abs(a[i+1]-b[i+1])+Math.Abs(a[i+2]-b[i+2]);
   return sum*5.0/a.Length;
  }
  // Find a small translation for each tile using a coarse-to-fine block search.
  // 尺寸不是 704 时，按 704 坐标取样（映射到拟合图像素），结果和 704 时同一量纲。
  [DllImport("CinemaCore.dll")] static extern void trackDense(byte[] a,byte[] b,int w,int h,[In,Out]short[] shifts);
  [DllImport("CinemaCore.dll")] static extern void repairLocal(int keep,[In,Out]Shape[] items,int count,int w,int h,byte[] img,byte[] mask);
  short[] Flow(byte[] a,byte[] b){
   int W=p.width,H=p.Height();
   if(W!=704)return FlowScaled(a,b,W,H);
   short[] v=new short[80];
   for(int t=0;t<40;t++){
    int x0=(t%8)*88+8,y0=(t/8)*79+8,bx=0,by=0,best=Int32.MaxValue;
    for(int step=8;step>=1;step/=2){
     int r=step==8?16:step,px=bx,py=by;
     for(int dy=py-r;dy<=py+r;dy+=step)for(int dx=px-r;dx<=px+r;dx+=step){
      if(Math.Abs(dx)>40||Math.Abs(dy)>40)continue;
      int e=(Math.Abs(dx)+Math.Abs(dy))*5;
      for(int y=y0;y<y0+64&&e<best;y+=6)for(int x=x0;x<x0+72;x+=6){
       if(x+dx<0||x+dx>=704||y+dy<0||y+dy>=396){e+=40;continue;}
       int i=(y*704+x)*3+1;e+=Math.Abs(a[i]-b[i+3*(dy*704+dx)]);
      }
      if(e<best){best=e;bx=dx;by=dy;}
     }
    }
    v[2*t]=(short)(2*Math.Round(bx*768.0/704));v[2*t+1]=(short)(2*Math.Round(by*768.0/704));
   }
   return v;
  }
  static short[] FlowScaled(byte[] a,byte[] b,int W,int H){
   short[] v=new short[80];double k=W/704.0;
   Func<byte[],int,int,int> at=(img,x,y)=>img[((int)(y*k)*W+(int)(x*k))*3+1];
   for(int t=0;t<40;t++){
    int x0=(t%8)*88+8,y0=(t/8)*79+8,bx=0,by=0,best=Int32.MaxValue;
    for(int step=8;step>=1;step/=2){
     int r=step==8?16:step,px=bx,py=by;
     for(int dy=py-r;dy<=py+r;dy+=step)for(int dx=px-r;dx<=px+r;dx+=step){
      if(Math.Abs(dx)>40||Math.Abs(dy)>40)continue;
      int e=(Math.Abs(dx)+Math.Abs(dy))*5;
      for(int y=y0;y<y0+64&&e<best;y+=6)for(int x=x0;x<x0+72;x+=6){
       if(x+dx<0||x+dx>=704||y+dy<0||y+dy>=396){e+=40;continue;}
       e+=Math.Abs(at(a,x,y)-at(b,x+dx,y+dy));
      }
      if(e<best){best=e;bx=dx;by=dy;}
     }
    }
    v[2*t]=(short)(2*Math.Round(bx*768.0/704));v[2*t+1]=(short)(2*Math.Round(by*768.0/704));
   }
   return v;
  }
  // In low light even a small absolute correction can erase real shading.
  static bool LowLight(byte[] pixels){
   long sum=0;int n=0;
   for(int i=0;i+2<pixels.Length;i+=303){sum+=pixels[i]+pixels[i+1]+pixels[i+2];n++;}
   return sum<3L*40*n;
  }
  Frame Fit(int id,byte[] pixels,Frame key,byte[] prev,int limit,bool stabilize=false,Shape[] prior=null){
   bool keyed=p.blackKey>=0;
   if(keyed){
    key=null;
    pixels=(byte[])pixels.Clone();
    if(p.keyMode=="black"){
     for(int i=0;i<pixels.Length;i+=3)
      if(pixels[i]<=p.blackKey&&pixels[i+1]<=p.blackKey&&pixels[i+2]<=p.blackKey)pixels[i]=pixels[i+1]=pixels[i+2]=0;
    }else Matte(pixels,p);
   }
   int q=p.Strength();
   Shape[] src=key==null?new Shape[0]:key.items;
   short[] moves=key==null?new short[80]:Flow(prev,pixels);
   if(key!=null&&p.denseFlow)trackDense(prev,pixels,p.width,p.Height(),moves);
   // On unchanged pixels prefer the already fitted contour. Never blend a moving edge.
   if(key!=null && stabilize){
    var stable=Draw(src,-1,p.width,p.Height());
    for(int n=0;n<pixels.Length;n+=3){
     if(Math.Abs(prev[n]-pixels[n])>4||Math.Abs(prev[n+1]-pixels[n+1])>4||Math.Abs(prev[n+2]-pixels[n+2])>4){
      stable[n]=pixels[n];stable[n+1]=pixels[n+1];stable[n+2]=pixels[n+2];
     }else for(int c=n;c<n+3;c++)stable[c]=(byte)(pixels[c]+Math.Max(-12,Math.Min(12,(stable[c]-pixels[c])*3/4)));
    }
    pixels=stable;
   }
   var flags=new byte[Math.Max(1,src.Length)];
   var dst=new Shape[limit];
   int W=p.width,H=p.Height();
   if(pixels.Length!=W*H*3)throw new Exception("帧尺寸与拟合分辨率不一致。");
   byte[] mark=null;int len;
   if(prior!=null&&prior.Length>0&&!keyed){
    mark=new byte[limit];
    len=deltaPrior(pixels,W,H,limit,q,src,src.Length,limit,moves,flags,dst,new double[3],stopped,prior,prior.Length,.85f,mark);
   }else len=W==704?delta(pixels,limit,q,src,keyed?-1:src.Length,limit,moves,flags,dst,new double[3],stopped)
    :deltaSized(pixels,W,H,limit,q,src,keyed?-1:src.Length,limit,moves,flags,dst,new double[3],stopped);
   cancel.ThrowIfCancellationRequested();
   if(len<1||len>limit)throw new Exception("图元计数异常。");
   int keep=key==null?0:flags.Count(x=>x!=0);
   if(!keyed&&p.quality=="fine"){if(mark!=null)refineMask(keep,dst,len,W,H,pixels,1,mark);else refine(keep,dst,len,W,H,pixels,1);}
   if(!keyed&&p.residualFit)refineMask(keep,dst,len,W,H,pixels,2,mark);
   if(!keyed&&p.localRepair)repairLocal(keep,dst,len,W,H,pixels,mark);
   cancel.ThrowIfCancellationRequested();
   Array.Resize(ref dst,len);
   return new Frame{id=id,items=dst,keep=keep,reference=key==null?-1:key.id,flags=flags,shifts=moves};
  }
  // 绿幕、白底、指定颜色：背景映射成纯黑，主体里过暗的像素提亮到阈值以上，再走原来的黑底流程。缓冲是 BGR 顺序。
  public static void Matte(byte[] px,Project p){
   int lift=Math.Min(255,p.blackKey+3),tol=p.keyTolerance;
   int kr=(p.keyColor>>16)&255,kg=(p.keyColor>>8)&255,kb=p.keyColor&255;
   double ky=.299*kr+.587*kg+.114*kb,kcr=(kr-ky)*.713+128,kcb=(kb-ky)*.564+128;
   bool white=p.keyMode=="white";
   for(int i=0;i<px.Length;i+=3){
    int b=px[i],g=px[i+1],r=px[i+2];bool bg;
    if(white)bg=b>255-tol&&g>255-tol&&r>255-tol;
    else{double y=.299*r+.587*g+.114*b;bg=Math.Abs((r-y)*.713+128-kcr)+Math.Abs((b-y)*.564+128-kcb)<=tol;}
    if(bg){px[i]=px[i+1]=px[i+2]=0;continue;}
    if(Math.Max(b,Math.Max(g,r))<lift){px[i]=(byte)Math.Max(b,lift);px[i+1]=(byte)Math.Max(g,lift);px[i+2]=(byte)Math.Max(r,lift);}
   }
  }
  public static byte[] Draw(Shape[] items,int black){return Draw(items,black,704,396);}
  // 任意尺寸绘制（预览视频用 1280×720）。抠像时用棋盘格表示透明，格子随尺寸缩放。
  public static byte[] Draw(Shape[] items,int black,int W,int H){
   var dst=new byte[W*H*3];
   var copy=(Shape[])items.Clone();
   if(black>=0){
    int cell=Math.Max(1,(int)Math.Round(14.0*W/704));
    for(int y=0,k=0;y<H;y++)for(int x=0;x<W;x++,k+=3)dst[k]=dst[k+1]=dst[k+2]=(byte)(((x/cell+y/cell)%2==0)?53:72);
    copy[0].w=(short)-copy[0].w;copy[0].b=(short)black;
   }
   render(copy,copy.Length,W,H,dst);return dst;
  }
  public byte[] PreviewAt(int i,int W,int H){
   Frame f=frames[i];if(f.alias>=0)f=frames[f.alias];return Draw(f.Display,p.blackKey,W,H);
  }
  public byte[] Preview(int i){
   Frame f=frames[i];if(f.alias>=0)f=frames[f.alias];return Draw(f.Display,p.blackKey);
  }
  // 单张图片：用图元上限拟合一帧，返回按 704 宽网格存储的图元（首项为整幅底色）。
  public Shape[] FitStill(byte[] img){
   p.Check();using(cancel.Register(()=>Interlocked.Exchange(ref stopped[0],1)))return Fit(0,img,null,null,p.cap).items;
  }
  public byte[] Sample(byte[] img){
   p.Check();using(cancel.Register(()=>Interlocked.Exchange(ref stopped[0],1)))
    return Draw(Fit(0,img,null,null,p.cap).items,p.blackKey);
  }
  // V25: minimize prediction cost across cuts and allow a central reference.
  int[] Group(byte[][] input,bool reuse){
   int[] roots=Enumerable.Repeat(-1,input.Length).ToArray();
   int[] ix=Enumerable.Range(0,input.Length).Where(i=>input[i]!=null).ToArray();
   int n=ix.Length;
   if(!reuse){foreach(int i in ix)roots[i]=i;return roots;}
   var dist=new double[n,n];var best=new double[n+1];
   var left=new int[n+1];var center=new int[n+1];
   for(int r=0;r<n;r++){
    cancel.ThrowIfCancellationRequested();
    var a=input[ix[r]];
    for(int l=r-1;l>=Math.Max(0,r-8);l--){
     var b=input[ix[l]];long cost=0;int count=0;
     for(int i=0;i<a.Length;i+=99){
      for(int c=i;c<i+3;c++)cost+=Math.Min(45,Math.Abs(a[c]-b[c]));
      count+=3;
     }
     dist[r,l]=dist[l,r]=(double)cost/count;
    }
    best[r+1]=double.MaxValue;
    for(int l=r;l>=Math.Max(0,r-8);l--){
     if(l<r&&dist[l,l+1]>27)break;
     for(int k=(l+r)/2;k<=Math.Min(r,(l+r)/2+1);k++){
      double cost=best[l]+1.4;
      for(int t=l;t<=r;t++)if(k!=t)cost+=Math.Min(1.45,.24+.043*dist[k,t]+.025*Math.Abs(t-k));
      if(cost<best[r+1]){best[r+1]=cost;left[r+1]=l;center[r+1]=k;}
     }
    }
   }
   for(int r=n;r>0;r=left[r])for(int t=left[r];t<r;t++)roots[ix[t]]=ix[center[r]];
   return roots;
  }
  public void Convert(){
   var timer=Stopwatch.StartNew();
   using(cancel.Register(()=>Interlocked.Exchange(ref stopped[0],1)))
   using(var video=new Movie(p.input,p.width)){
    Preflight(video.info[0]);sourceFps=p.input=="@demo"?30:video.info[3];
    int count=frames.Length;
    int limit=Math.Min(p.cap,Math.Max(48,(int)(p.budgetMB*1e6/count/3.8)));
    int threads=Math.Max(1,Environment.ProcessorCount-1);
    var opts=new ParallelOptions{MaxDegreeOfParallelism=threads,CancellationToken=cancel};
    int processed=0,previousId=-1;
    byte[] previous=null;
    object guard=new object();
    report(1,"读取视频");
    // The decoder stays on its owning thread. Fit the previous block while reading the next one.
    Task worker=null;
    // Never overwrite the block being fitted. Previous always denotes the immediately
    // preceding decoded image, even when many frames point to the same packed key.
    // Keep group boundaries independent of CPU count. Fit keys before their dependents.
    int block=Math.Max(20,Math.Min(120,(int)(400e6/Math.Max(1,video.Bytes))/20*20));
    var buffers=new byte[block*2][];
    try{
     for(int offset=0;offset<count;offset+=block){
      int from=offset,take=Math.Min(count-from,block);
      var inputs=new byte[take][];
      for(int j=0;j<take;j++){
       cancel.ThrowIfCancellationRequested();
       int i=from+j,slot=i%buffers.Length;
       byte[] img=buffers[slot]??(buffers[slot]=new byte[video.Bytes]);
       video.ReadInto(p.start+(double)i/p.fps,p.framing=="crop",img);
       if(p.reuse&&previous!=null&&Same(previous,img)){
        frames[i]=new Frame{id=i,alias=previousId};
       }else{
        inputs[j]=img;previousId=i;
       }
       previous=img;
      }
      if(worker!=null)worker.GetAwaiter().GetResult();
      worker=Task.Run(()=>{
       var roots=Group(inputs,p.reuse&&p.blackKey<0&&limit>=90);
       var stable=new bool[take];
       for(int j=0;j<take;j++){
        int k=roots[j];
        stable[j]=k>=0&&j!=k&&!LowLight(inputs[k])&&Diff(inputs[k],inputs[j])<18;
       }
       Action tick=()=>{
        lock(guard){
         processed++;
         if(processed==count||processed%Math.Max(1,count/250)==0){
          var left=timer.Elapsed.TotalSeconds*(count-processed)/processed;
          report(1+processed*81/count,"拟合  "+processed+" / "+count+(processed>=10?"    预计还需 "+Math.Ceiling(left)+" 秒":""));
         }
        }
       };
       // Each group fits outwards from its central reference. Keep only adjacent residuals.
       Parallel.For(0,take,opts,k=>{
        if(roots[k]<0){tick();return;}
        if(roots[k]!=k)return;
        Frame key=frames[from+k]=Fit(from+k,inputs[k],null,null,limit);tick();
        for(int dir=-1;dir<=1;dir+=2){
         Shape[] prior=null;
         for(int j=k+dir;j>=0&&j<take;j+=dir){
          if(roots[j]<0)continue;
          if(roots[j]!=k)break;
          cancel.ThrowIfCancellationRequested();
          int i=from+j;
          if(Same(inputs[k],inputs[j])){frames[i]=new Frame{id=i,alias=key.id};prior=null;}
          else{
           Frame f=frames[i]=Fit(i,inputs[j],key,inputs[k],limit,stable[j],prior);
           prior=f.items.Skip(Math.Max(1,f.keep)).ToArray();
          }
          tick();
         }
        }
       });
      });
     }
    }finally{if(worker!=null)worker.GetAwaiter().GetResult();}
    // Direct indices only, including identical runs crossing batch boundaries.
    foreach(var f in frames)if(f.alias>=0&&frames[f.alias].alias>=0)f.alias=frames[f.alias].alias;
   }
   cancel.ThrowIfCancellationRequested();report(84,"分配调色板与帧数据");
   Pack.Encode(this);cancel.ThrowIfCancellationRequested();
   average=frames.Average(f=>(f.alias<0?f:frames[f.alias]).Display.Length);
   seconds=timer.Elapsed.TotalSeconds;
  }
 }
}
