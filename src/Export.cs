using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading;
using System.Globalization;
namespace Cinema {
 public class Export {
  public static UTF8Encoding utf=new UTF8Encoding(false);
  public static string Json(object obj){return new JavaScriptSerializer().Serialize(obj);}
  public static string Clean(string target){
   var path=Path.GetFullPath(target);
   if(Directory.Exists(path)||File.Exists(path))throw new IOException("目标已存在。请选择新的输出名称，工具不会覆盖旧文件。");
   return path;
  }
  public static void Write(Job j,string target){
   var p=j.p;string folder=Clean(target);
   string scratch=folder+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".tmp";
   var ai=Path.Combine(scratch,"AI");
   var rows=new List<object>();var table=new StringBuilder();
   Action<string,string,string,string> add=(dir,name,args,meaning)=>{
    rows.Add(new {direction=dir,name=name,args=args==""?new string[0]:args.Split(','),meaning=meaning});
    table.AppendLine("| "+dir+" | "+name+" | "+(args==""?"无":args)+" | "+meaning+" |");
   };
   string sc="服务器 → 客户端",cs="客户端 → 服务器";
   if(p.mode=="trigger"){
    add(sc,p.Signal("播放"),"","向目标玩家发送，首次预热或重置首帧期间合并为一次，播放中忽略。");
    add(sc,p.Signal("停止"),"","清空待播或中断并隐藏，不发完成。");
    if(p.signals)add(cs,p.Signal("就绪"),"状态:int","控件池和首帧准备完毕，状态为 1，每次初始化一次。");
   }
   if(p.signals&&p.mode!="loop")add(cs,p.mode=="cinema"?"播放完成":p.Signal("完成"),"轮次:int","自然结束才发，轮次从 1 开始。");
   if(p.events.Length>0)add(cs,p.Signal("事件"),"编号:int","按片段相对秒数发送，跳帧时依次补发。");
   if(j.notes>0)add(cs,"音乐旋律","背景音乐索引:int,开始时间:float,结束时间:float,音量:int,播放速度:float","按此顺序连接设置玩家背景音乐。");
   if(p.danmaku&&p.mode=="cinema"){
    add(cs,"弹幕请求","批次:int","每轮最多 20 批，间隔至少 6 秒。11 秒未回复视为超时，每批最多尝试 3 次，失败后跳到下一批。");
    add(sc,"自身弹幕存档","弹幕码列表:string[]","玩家图先下发已读取的完整自身存档（没有时下发空列表），然后再发弹幕就绪。");
    add(sc,"弹幕就绪","允许上传:bool","告诉客户端可以发弹幕；允许上传为假时只在本局显示，不写存档。目标用在场玩家列表第 0 个。");
    add(sc,"弹幕存档下发","弹幕码列表:string[]","每份镜像存档发一次，客户端解码、过滤、去重。");
    add(sc,"弹幕获取完成","批次:int,成功:bool","这一批存档发完后发送，客户端据此请求下一批。");
    add(cs,"弹幕发送","弹幕码列表:string[]","客户端发送自己完整的分段列表（最多 9 段），服务端验证权限、初始化和长度后整体替换，不能追加或拆字符串。");
   }
   if(j.drumHits>0)add(cs,"音乐鼓点","音效1:int,音效2:int,音量:int","两个都是资料库音效编号，0 表示不播放；用「玩家播放单次2D音效」播放，音量 0–100。");
   var doc=new StringBuilder();
   doc.AppendLine("# "+p.name+" · 千星映像接入说明\n");
   doc.AppendLine("这个文件夹可以单独交给 AI。只包含接入信息，不含视频、乐谱、字幕内容、帧数据或本机路径。请先核对现有关卡的模板索引、节点信号与 UI 层级。");
   doc.AppendLine("\n## 播放条件\n\n将上一级的 Player.lua 全文作为客户端脚本，挂在始终启用的全屏 UI 容器上。画布以 1280 × 720 为基准等比缩放。以下是生成时填写的模板索引，需要与目标关卡一致。\n");
   doc.AppendLine("- 容器 "+p.container+"，图片 "+p.image+"，文本 "+p.text+"，光标 "+p.cursor+"。文本居中，背景透明。图片使用基础形状。");
   doc.AppendLine("- "+Pack.F(j.duration)+" 秒，"+p.fps+" 帧/秒，"+j.frames.Length+" 帧，最多 "+j.peak+" 图元。双缓冲最多创建 "+2*j.peak+" 个画面图元控件，另有少量界面控件。");
   if(p.Windowed())doc.AppendLine("- 播放区域：中心偏移 ("+Pack.F(p.areaX)+", "+Pack.F(p.areaY)+")，缩放 "+Pack.F(p.areaScale)+"（按 1280×720 画布计）。"+(p.blackKey<0?"画布外有一圈窄边框遮住溢出的图元，宽度为画布的 40 像素；更大的溢出会露出来。":"抠像画面没有遮罩，超出画面的图元会露在游戏画面上。"));
   doc.AppendLine("- "+(p.blackKey<0?"不透明画面，宽屏外侧填黑。":p.keyMode=="black"?"黑底抠像，亮度阈值 "+p.blackKey+"，按图元最大 RGB 通道判定。深色可能一起消失。":
    (p.keyMode=="green"?"绿幕":p.keyMode=="white"?"白底":"指定颜色")+"抠像（背景 #"+p.keyColor.ToString("X6")+"，容差 "+p.keyTolerance+"）：背景转成透明，主体暗部已提亮到阈值 "+p.blackKey+" 以上。播放器仍按黑底规则判定透明。"));
   doc.AppendLine("- "+(p.mode=="cinema"?"独立模式。启动后显示加载进度并自动播放，完成界面支持重播。左上角退出依赖原生退出及关卡结算设置。":p.mode=="loop"?"循环模式。预热后自动循环，不显示播放器界面，不发完成。":"触发模式。后台预热，默认隐藏。播放中忽略新的播放信号。要强制重启，请先发停止再发播放。"));
   doc.AppendLine("\n## 节点接口\n");
   if(rows.Count==0)doc.AppendLine("本片段不需要节点信号。");
   else doc.AppendLine("| 方向 | 信号名 | 参数顺序 | 行为 |\n|---|---|---|---|\n"+table);
   if(p.mode=="trigger"){
    doc.AppendLine("服务器节点图中用「发送客户端脚本信号」，目标玩家接触发者所属的玩家实体。目标玩家是节点自带端口，不能再添加一个同名自定义参数。仅在客户端脚本已启动后发送。");
    doc.AppendLine("\n### 大招演出接法\n\n1. 服务端确认技能释放成功后，对该玩家发送「"+p.Signal("播放")+"」。"+(p.signals?"如要避免首次加载等待，可在监听到「"+p.Signal("就绪")+"」后开放按钮。":"未启用就绪回传，需等客户端脚本启动。"));
    doc.AppendLine("2. "+(p.events.Length>0?"监听「"+p.Signal("事件")+"」，用编号分支触发特效或镜头提示。":"如需打点，先在工具里加时间点事件再导出。")+"技能伤害、冷却和其他关键结算由服务端自行计时和校验。");
    doc.AppendLine("3. "+(p.signals?"监听「"+p.Signal("完成")+"」收尾，":"自行计时收尾，")+"中断时发送「"+p.Signal("停止")+"」并在关卡逻辑中清理状态。加入超时兜底。");
    doc.AppendLine("\n同一份 Lua 内可以在标记 CINEMA_EXTENSION 处接入已有的本地事件，并调用 playClip()、stopClip()。两者是局部函数，不能从另一个脚本直接调用。不要覆盖生命周期函数或在加载时直接调用播放。");
   }
   if(p.danmaku&&p.mode=="cinema"){
    doc.AppendLine("\n### 异步弹幕接法（字符串列表版）\n\n固定单人。玩家使用内置拼音输入法（限定汉字词库与标点），20 字以内，8 种颜色、滚动/置顶/置底、小字号/默认。打开输入暂停，关闭保留草稿。发送间隔 3 秒。未获上传权限时仅本局可见。");
    doc.AppendLine("\n1. 镜像存档：保留结构体「镜像存档」的主键、弹幕字段及「弹幕条」结构体列表（1 项），只把弹幕条的「弹幕码」成员改为字符串列表。不要把结构体列表当信号参数。旧整数存档不能直接当字符串存档，建议新建独立存档版本或在发布前清理测试旧数据。");
    doc.AppendLine("播放器按每秒视频 4 条估算目标。达到目标、连续 3 个成功批次没有新增弹幕或本轮已请求 20 批时停止。重播保留已去重的缓存，未达到目标时继续抽取。随机抽取可能重复，无法保证读到全部历史弹幕。");
    doc.AppendLine("2. 关卡图：监听「弹幕请求」，一次只请求一批，建议每批 15 个，按收到的批次原样回传，重播时编号可超过 20，不要限制编号范围；按批次请求随机镜像存档（事件名「随机弹幕」）。保存当前批次，获取返回后遍历每份镜像，拆结构体 → 弹幕列表第 0 项 → 拆弹幕条 → 弹幕码字符串列表，发送「弹幕存档下发」；循环完成后发送「弹幕获取完成」（原批次、成功=是），失败发成功=否。目标玩家取在场玩家列表第 0 个。");
    doc.AppendLine("3. 玩家图：初始化「允许上传」「弹幕存档已初始化」布尔变量均为否。查询权限，读取自身镜像（事件名「自身弹幕」）；成功则恢复自己的完整存档，没有存档则建立含空字符串列表的弹幕条，设置已初始化。响应「弹幕请求」时，已初始化且允许上传则先发「自身弹幕存档」（自己的完整字符串列表），再发「弹幕就绪」（允许上传=是）。无权限发允许上传=否；正在读取则待下一次请求。");
    doc.AppendLine("4. 玩家图监听「弹幕发送」：允许上传 AND 弹幕存档已初始化 AND 接收到的字符串列表长度 ≤ 9。仅是分支替换弹幕条里的整个弹幕码列表、拼装原主键与镜像存档并写回自己的自定义变量；不要对列表插入值。否分支不写。玩家离开时按平台镜像存档机制上传。");
    doc.AppendLine("\n协议：每条 时间(0.1秒)|颜色(0–7)|位置(0滚动/1顶/2底)|字号(0默认/1小)|正文，条与条用 ␞ 分隔；客户端追加时每段最多 900 字符，最多 9 段，满后淘汰最旧一段。服务端只校验列表长度和权限、存取列表，不处理字符串。客户端词库和敏感词过滤不是平台审核保证，发布前需要验收，不能信任客户端数据。");
   }
   if(p.events.Length>0){
    doc.AppendLine("\n## 相对时间点\n");
    foreach(var e in p.events)doc.AppendLine("- "+Pack.F(e.at)+" 秒 → 编号 "+e.id+(String.IsNullOrEmpty(e.label)?"":"（"+e.label+"）"));
   }
   if(j.notes>0&&j.musicKind!="fit")doc.AppendLine("\n## 音乐\n\n使用单声部 MIDI 钢琴近似，共 "+j.notes+" 个起音，提前 "+Pack.F(p.lead)+" 秒。单人关卡将目标实体接玩家自身，循环与渐入渐出都关闭。每个音替换当前背景音乐，中断不撤回已发的音。多人需要自行确认来源和路由。");
   if(j.notes>0&&j.musicKind=="fit")doc.AppendLine("\n## 音乐\n\n多音色拟合：每个旋律音取自 "+j.voices+" 首官方背景音乐里音高最接近的一小段，用播放速度校正音高，共 "+j.notes+" 个起音"+(j.folded>0?"，其中 "+j.folded+" 个超出切片库音域、折返了八度":"")+"，提前 "+Pack.F(p.lead)+" 秒。信号参数与经典音色相同，节点图不用改。单人关卡将目标实体接玩家自身，循环与渐入渐出都关闭。每个音替换当前背景音乐，中断不撤回已发的音。多人需要自行确认来源和路由。");
   if(j.drumHits>0)doc.AppendLine("\n鼓点共 "+j.drumHits+" 次"+(j.drumDropped>0?"（另有 "+j.drumDropped+" 个音因同时发声或间隔不足 60 毫秒被省略）":"")+"，和旋律在同一时刻发出（音效和背景音乐的播放延迟、音量通道不同，需要实机试听）。接法：服务端监听「音乐鼓点」，接两个「玩家播放单次2D音效」节点，目标实体和旋律一样接玩家自身，音效资产索引分别接音效1、音效2，音量接第三个参数，播放速度填 1。音效2 为 0 时跳过第二个节点（整数大于 0 再执行）；音效1 总是有值。不要用「添加音效播放器」，它会留下常驻的播放器。");
   doc.AppendLine("\n## 给协作 AI 的任务\n\n请先读取 manifest.json 和本文，结合我的现有工程列出节点接线和最小修改。不要猜测未提供的 API、触发源或实体路由。若使用同一脚本接入，只改扩展区，保留原帧表。请检查首次进入、连续触发、提前中断、结束重播与退出后的状态清理。");
   var meta=new {schema="miliastra-cinema/1",toolVersion="1.4.1",player="Player.lua",clip=p.name,mode=p.mode,durationSeconds=j.duration,
    quality=p.quality,searchStrength=p.Strength(),framing=p.framing,fitWidth=p.width!=704?(int?)p.width:null,reuse=p.reuse,denseFlow=p.denseFlow,residualFit=p.residualFit,localRepair=p.localRepair,shapeLimit=p.cap,fps=p.fps,frames=j.frames.Length,scriptBytes=j.bytes,budgetMB=p.budgetMB,peakShapes=j.peak,meanShapes=Math.Round(j.average,2),exactCopies=j.frames.Count(f=>f.alias>=0),
    predictedFrames=j.frames.Count(f=>f.reference>=0),keyBlack=p.blackKey,keyMode=p.blackKey>=0&&p.keyMode!="black"?p.keyMode:null,area=p.Windowed()?new{x=p.areaX,y=p.areaY,scale=p.areaScale}:null,hasSrt=j.captions>0,sourceFps=Math.Round(j.sourceFps,3),updatesPerSecond=(int)Math.Round(j.average*Math.Min(p.fps,j.sourceFps>0?j.sourceFps:p.fps)),pianoNotes=j.notes,music=j.notes>0?j.musicKind:null,drumHits=j.drumHits,leadSeconds=p.lead,danmaku=p.danmaku&&p.mode=="cinema",danmakuProtocol=p.danmaku&&p.mode=="cinema"?"string-list-v1":null,
    templates=new {p.container,p.image,p.text,p.cursor},events=p.events,signals=rows,
    trigger=p.mode=="trigger"?new {firstFrame="pre-rendered",onPreheat="coalesce-one",onBusy="ignore",onStop="hide-no-completion",localStart="playClip()",localStop="stopClip()"}:null};
   j.cancel.ThrowIfCancellationRequested();
   Directory.CreateDirectory(ai);
   bool published=false;
   try{
   File.WriteAllText(Path.Combine(scratch,"Player.lua"),j.script,utf);
   File.WriteAllText(Path.Combine(ai,"manifest.json"),Json(meta),utf);
   File.WriteAllText(Path.Combine(ai,"README_AI.md"),doc.ToString(),utf);
   if(new FileInfo(Path.Combine(scratch,"Player.lua")).Length!=j.bytes)throw new Exception("文件字节数校验失败。");
   j.cancel.ThrowIfCancellationRequested();
   Directory.Move(scratch,folder);published=true;
   }finally{
    // Remove only the files created for this failed export. Never touch the destination.
    if(!published)try{
     File.Delete(Path.Combine(scratch,"Player.lua"));
     File.Delete(Path.Combine(ai,"README_AI.md"));File.Delete(Path.Combine(ai,"manifest.json"));
     Directory.Delete(ai);Directory.Delete(scratch);
    }catch(IOException){}catch(UnauthorizedAccessException){}
   }
   j.folder=folder;j.report(100,"已导出");
  }
 }
 // 批量队列：顺序执行，失败记下原因继续下一项。每个片段的输出与单独导出完全一样，另加 queue.json 汇总。
 public class QueueItem { public string name,mode,status,error,folder,signalPrefix; public int frames,scriptBytes; public double budgetMB; }
 public static class Batch {
  public const double Reserve=18;
  // 片段名就是信号前缀：只保留中文、字母、数字和下划线，最多 16 个字，重名加 _2、_3
  public static string AutoName(string file,ICollection<string> used){
   string stem=Path.GetFileNameWithoutExtension(file??"")??"";
   var sb=new StringBuilder();
   foreach(char c in stem)if((c>='\u4e00'&&c<='\u9fff')||(c>='A'&&c<='Z')||(c>='a'&&c<='z')||(c>='0'&&c<='9')||c=='_')sb.Append(c);
   string b=sb.Length==0?"片段":sb.ToString();
   if(b.Length>16)b=b.Substring(0,16);
   string name=b;
   for(int k=2;used.Contains(name);k++){string tail="_"+k;name=(b.Length+tail.Length>16?b.Substring(0,16-tail.Length):b)+tail;}
   used.Add(name);return name;
  }
  public static List<QueueItem> Run(IList<Project> items,string parent,Action<int,int,string> report,CancellationToken all,Func<CancellationToken> current){
   string root=Export.Clean(parent);
   var names=items.Select(x=>x.name).ToList();
   if(names.Distinct().Count()!=names.Count)throw new Exception("队列里有重名片段。片段名就是信号前缀，同一关卡里必须不同。");
   Directory.CreateDirectory(root);
   var done=new List<QueueItem>();
   for(int i=0;i<items.Count;i++){
    var p=items[i];
    var q=new QueueItem{name=p.name,mode=p.mode,budgetMB=p.budgetMB,signalPrefix=p.name,folder=p.name};
    done.Add(q);
    if(all.IsCancellationRequested){q.status="cancelled";continue;}
    try{
     p.Check();
     var j=new Job(p){cancel=current!=null?current():all};
     int at=i;j.report=(pct,s)=>report(at,pct,s);
     j.Convert();Export.Write(j,Path.Combine(root,p.name));
     q.status="ok";q.frames=j.frames.Length;q.scriptBytes=j.bytes;
    }catch(OperationCanceledException){q.status="cancelled";q.folder=null;}
    catch(Exception e){q.status="failed";q.error=e.GetBaseException().Message;q.folder=null;}
    report(i,100,q.status);
   }
   File.WriteAllText(Path.Combine(root,"queue.json"),Export.Json(new{schema="miliastra-cinema/1",clips=done,totalScriptBytes=done.Sum(x=>x.scriptBytes)}),Export.utf);
   return done;
  }
 }
 // 项目文件的 JSON Schema，AI 生成项目前可以先校验。范围与 Project.Check 一致。
 public static class Schema {
  public static string Text(){

   var props=new Dictionary<string,object>{
    {"schema",new{type="integer",@const=1}},
    {"input",new{type="string",description="视频路径（相对项目文件），或 @demo"}},
    {"name",new{type="string",pattern="^[\u4e00-\u9fffA-Za-z0-9_]{1,16}$",description="片段名，也是信号前缀"}},
    {"mode",new{type="string",@enum=new[]{"cinema","loop","trigger"}}},
    {"framing",new{type="string",@enum=new[]{"fit","crop"}}},
    {"quality",new{type="string",@enum=new[]{"quick","balanced","fine"},description="默认 fine"}},
    {"searchStrength",new{type="integer",minimum=0,maximum=2000,description="0 表示跟随档位"}},
    {"start",new{type="number",minimum=0}},{"end",new{type="number",minimum=0,description="0 表示到片尾"}},
    {"fps",new{type="integer",minimum=1,maximum=30}},{"cap",new{type="integer",minimum=16,maximum=Project.MaxCap}},
    {"width",new{type="integer",@enum=Project.Widths,description="拟合分辨率宽度（16:9），默认 704"}},
    {"budgetMB",new{type="number",minimum=.1,maximum=20}},{"lead",new{type="number",minimum=0,maximum=1.5,description="只用于 cinema"}},
    {"blackKey",new{type="integer",minimum=-1,maximum=200,description="-1 不抠像；cinema 模式不能抠像"}},
    {"keyMode",new{type="string",@enum=new[]{"black","green","white","color"}}},
    {"keyColor",new{type="integer",minimum=0,maximum=16777215,description="背景色 0xRRGGBB"}},
    {"keyTolerance",new{type="integer",minimum=1,maximum=200}},
    {"srt",new{type="string"}},{"midi",new{type="string"}},
    {"music",new{type="string",@enum=new[]{"auto","classic","fit"}}},{"drums",new{type="boolean"}},
    {"signals",new{type="boolean"}},{"reuse",new{type="boolean"}},{"denseFlow",new{type="boolean"}},{"residualFit",new{type="boolean"}},{"localRepair",new{type="boolean"}},{"danmaku",new{type="boolean",description="只用于 cinema，默认 false；开启后导出异步弹幕"}},
    {"container",new{type="integer",minimum=1}},{"image",new{type="integer",minimum=1}},{"text",new{type="integer",minimum=1}},{"cursor",new{type="integer",minimum=1}},
    {"events",new{type="array",maxItems=256,items=new{type="object",required=new[]{"at","id"},properties=new Dictionary<string,object>{
     {"at",new{type="number",minimum=0,description="片段内相对秒数"}},{"id",new{type="integer",minimum=1}},{"label",new{type="string",maxLength=16}}}}}},
   };
   return Export.Json(new Dictionary<string,object>{{"$schema","http://json-schema.org/draft-07/schema#"},{"title","千星映像项目 miliastra-cinema/1"},{"type","object"},
    {"required",new[]{"input"}},{"additionalProperties",false},{"properties",props}});
  }
 }
 public static class Program {
  [STAThread]
  public static int Main(string[] args){
   Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
   if(args.Length==0)return Desktop.Open();
   Console.OutputEncoding=Export.utf;
   // --progress json：进度按行输出 JSON，默认仍是“百分比 阶段”
   bool jsonProgress=false;
   for(int i=0;i+1<args.Length;i++)if(args[i]=="--progress"&&args[i+1]=="json"){jsonProgress=true;args=args.Take(i).Concat(args.Skip(i+2)).ToArray();break;}
   Action<string,int,string> say=(head,pct,s)=>Console.Error.WriteLine(jsonProgress?Export.Json(new{item=head,percent=pct,stage=s}):(head!=null?head+" ":"")+pct+"% "+s);
   try{
    if(args.Length==1&&args[0]=="schema"){Console.WriteLine(Schema.Text());return 0;}
    if(args.Length==2&&args[0]=="probe"){
     using(var v=new Movie(args[1])){v.Read(0,false);Console.WriteLine(Export.Json(new{duration=v.info[0],width=v.info[1],height=v.info[2],fps=v.info[3]}));}return 0;
    }
    if(args.Length==2&&args[0]=="check"){
     Project pr=Project.Load(args[1]);using(var m=new Movie(pr.input)){var job=new Job(pr);job.Preflight(m.info[0]);m.Read(pr.start,pr.framing=="crop");
      int n=job.frames.Length;double src=pr.input=="@demo"?30:m.info[3];
      int shapes=Math.Min(pr.cap,Math.Max(48,(int)(pr.budgetMB*1e6/n/3.8)));
      Console.WriteLine(Export.Json(new{ok=true,searchStrength=pr.Strength(),job.duration,job.notes,job.captions,frames=n,
       kbPerFrame=Math.Round(pr.budgetMB*1000/n,2),shapesPerFrame=shapes,sourceFps=Math.Round(src,3),updatesPerSecond=(int)Math.Round(shapes*Math.Min(pr.fps,src))}));}return 0;
    }
    if(args.Length==3&&args[0]=="export"){
     string target=Export.Clean(args[2]);var j=new Job(Project.Load(args[1]));
     j.report=(pct,s)=>say(null,pct,s);
     j.Convert();Export.Write(j,target);
     Console.WriteLine(File.ReadAllText(Path.Combine(target,"AI","manifest.json")));return 0;
    }
    if(args.Length==3&&args[0]=="music"){
     var mj=new MusicJob(MusicProject.Load(args[1]));mj.Build();mj.Write(Export.Clean(args[2]));
     Console.WriteLine(File.ReadAllText(Path.Combine(Path.GetFullPath(args[2]),"AI","manifest.json")));return 0;
    }
    if(args.Length==3&&args[0]=="image"){
     var ip=ImageProject.Load(args[1]);var ij=new ImageJob(ip,ImageFile.Load(ip.input));
     ij.Prepare();ij.Fit();ij.Encode();ij.Write(Export.Clean(args[2]));
     Console.WriteLine(File.ReadAllText(Path.Combine(Path.GetFullPath(args[2]),"AI","manifest.json")));return 0;
    }
    if(args.Length==2&&args[0]=="cuts"){
     Project pr=Project.Load(args[1]);
     var cuts=Cuts.Detect(pr,CancellationToken.None,pct=>{if(jsonProgress)say(null,pct,"分析画面");});
     Console.WriteLine(Export.Json(new{cutCandidates=cuts.Select(c=>Math.Round(c-pr.start,3)).ToArray()}));return 0;
    }
    if((args.Length==3||args.Length==4)&&args[0]=="preview"){
     var j=new Job(Project.Load(args[1]));bool compare=args.Length==4&&args[3]=="compare";
     j.report=(pct,s)=>say(null,pct/2,s);
     if(File.Exists(args[2])||Directory.Exists(args[2]))throw new IOException("目标已存在。请选择新的输出名称，工具不会覆盖旧文件。");
     j.Convert();
     var outPath=PreviewVideo.Write(j,args[2],compare,(pct,s)=>say(null,50+pct/2,s),CancellationToken.None);
     Console.WriteLine(Export.Json(new{output=outPath,frames=j.frames.Length,fps=j.p.fps,mp4=outPath.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)}));return 0;
    }
    if(args.Length==2&&args[0]=="writertest"){var r=PreviewVideo.SelfTest(args[1]);Console.WriteLine(r);return r.StartsWith("PASS")?0:9;}
    if(args.Length==3&&args[0]=="batch"){
     var items=Project.LoadMany(args[1]);
     var res=Batch.Run(items,args[2],(i,pct,s)=>say("["+(i+1)+"/"+items.Count+"]",pct,s),CancellationToken.None,null);
     Console.WriteLine(File.ReadAllText(Path.Combine(Path.GetFullPath(args[2]),"queue.json")));
     return res.All(r=>r.status=="ok")?0:3;
    }
    Console.WriteLine("CinemaCLI probe FILE | check PROJECT.json | export PROJECT.json NEW_FOLDER | music MUSIC.json NEW_FOLDER | image IMAGE.json NEW_FOLDER | batch QUEUE.json NEW_FOLDER | cuts PROJECT.json | schema\n可选 --progress json：进度按行输出 JSON。");return args.Length>0&&args[0]=="--help"?0:2;
   }catch(Exception e){Console.Error.WriteLine(e.GetBaseException().Message);return 1;}
  }
 }
}