using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Globalization;
using Path=System.Windows.Shapes.Path;
using Rectangle=System.Windows.Shapes.Rectangle;

namespace Cinema {
 // Remembered between sessions. Only template indices, the last export folder and the panel layout.
 public class Prefs {
  public int container,image,text,cursor;
  public string exportDir="";
  public bool advanced;
  // 上次拟合时的动画参数（不含素材、入出点和事件），下次打开时恢复；以及上次生成音乐时的音乐参数。
  public Project last;
  public string musicName="配乐",musicVoice="auto",musicMode="auto";
  public bool musicDrums;
 }
 class Owner: System.Windows.Forms.IWin32Window { public IntPtr Handle{get;set;} }
 public partial class Desktop {
  // Null disables reading and writing preferences (used by the smoke test).
  public static string SettingsFile=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MiliastraCinema","settings.json");
  const string Dll="CinemaCore.dll";
  Window win;
  T C<T>(string key) where T:class{return (T)win.FindName(key);}
  TextBox Box(string key){return C<TextBox>(key);}
  void Set(string key,object s){Box(key).Text=s.ToString();}
  string Get(string key){return Box(key).Text.Trim();}
  void On(string key,Action action){C<Button>(key).Click+=(s,e)=>Guard(action);}
  bool Check(string key){return C<CheckBox>(key).IsChecked==true;}
  void Label(string key,string s){C<TextBlock>(key).Text=s;}
  int Index(string key){return C<ComboBox>(key).SelectedIndex;}
  void Status(string s,int progress=0){Label("Status",s);C<TextBlock>("Status").ToolTip=s;C<ProgressBar>("Progress").Value=progress;}
  void Guard(Action a){try{a();}catch(Exception e){Fail(e);}}
  void Fail(Exception e){Pause();MessageBox.Show(win,Friendly(e),"千星映像",MessageBoxButton.OK,MessageBoxImage.Warning);}
  public static string Friendly(Exception e){
   var b=e.GetBaseException();
   if(b is DllNotFoundException||b is BadImageFormatException||b is EntryPointNotFoundException)
    return "无法加载 "+Dll+"。请完整解压工具，让它和 Cinema.exe 放在同一目录，并使用同一版本。";
   if(b is OutOfMemoryException)return "内存不足。请缩短片段、降低帧率或图元上限后再试。";
   if(b is UnauthorizedAccessException)return "没有权限访问这个位置。请换一个目录，或检查文件是否只读。";
   if(b is FileNotFoundException)return "找不到文件："+((FileNotFoundException)b).FileName;
   if(b is DirectoryNotFoundException)return "找不到目录，可能已被移动或删除。";
   if(b is IOException){int code=b.HResult&0xFFFF;if(code==112||code==39)return "磁盘空间不足，请清理后再试。";}
   return b.Message;
  }
  Movie movie;
  Job result,shown,trial;   // trial：试转结果，叠在原片时间轴上，不替换成片视图
  Prefs prefs=new Prefs();
  QueueWindow queue;
  bool comparing,closing;
  double split=352;
  byte[] sampleSource;
  int lastIndex=-1;
  Slider seek;
  DispatcherTimer timer=new DispatcherTimer(),debounce=new DispatcherTimer();
  Stopwatch watch=new Stopwatch();
  bool changing=false,playing=false,busy=false,output=false,stale=true;
  string input,latest;
  double baseTime;
  CancellationTokenSource cts;
  string[] modes={"cinema","trigger","loop"};
  const int DefaultStrength=82;   // 精细档的默认搜索强度
  static readonly Brush Accent=Freeze(new SolidColorBrush(Color.FromRgb(0xE8,0xA9,0x3A)));
  static readonly Brush Band=Freeze(new SolidColorBrush(Color.FromArgb(0x40,0xE8,0xA9,0x3A)));
  static readonly Brush Track=Freeze(new SolidColorBrush(Color.FromRgb(0x26,0x26,0x2B)));
  static readonly Brush Faint=Freeze(new SolidColorBrush(Color.FromRgb(0x48,0x48,0x4D)));
  static readonly Brush Dim=Freeze(new SolidColorBrush(Color.FromRgb(0x80,0x80,0x80)));
  static readonly Brush Bad=Freeze(new SolidColorBrush(Color.FromRgb(0xE0,0x64,0x4F)));
  static Brush Freeze(SolidColorBrush b){b.Freeze();return b;}
  public static int Open(){
   try{
    var app=new Application();
    app.DispatcherUnhandledException+=(s,e)=>{e.Handled=true;MessageBox.Show(Friendly(e.Exception),"千星映像",MessageBoxButton.OK,MessageBoxImage.Warning);};
    var d=new Desktop();var w=d.Create();
    return app.Run(w);
   }catch(Exception e){MessageBox.Show(Friendly(e),"千星映像");return 1;}
  }
  public Window Create(){
   using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("window"))win=(Window)XamlReader.Load(s);
   var work=SystemParameters.WorkArea;
   win.MinWidth=Math.Min(win.MinWidth,work.Width);win.MinHeight=Math.Min(win.MinHeight,work.Height);
   win.Width=Math.Min(win.Width,work.Width);win.Height=Math.Min(win.Height,work.Height);
   seek=C<Slider>("Seek");
   ReadPrefs();
   On("Import",Import);
   On("Queue",()=>{if(queue==null)queue=new QueueWindow(win,Read,prefs,WritePrefs);queue.Show();});
   On("Help",Help);
   SetupModes();
   On("Sample",Sample);
   On("Trial",Trial);
   On("Prev",()=>Step(-1));On("Next",()=>Step(1));
   On("Compare",()=>{comparing=!comparing;lastIndex=-1;if(sampleSource!=null)Overlay(sampleSource);else Render();});
   C<CheckBox>("Advanced").Click+=(s,e)=>{prefs.advanced=Check("Advanced");AdvancedUi();};
   var area=C<Grid>("FrameView");
   area.MouseLeftButtonDown+=(s,e)=>{if(picking&&movie!=null){Guard(()=>Pick(e));return;}if(!comparing)return;area.CaptureMouse();Wipe(e.GetPosition(area).X);};
   area.MouseMove+=(s,e)=>{if(area.IsMouseCaptured)Wipe(e.GetPosition(area).X);};
   area.MouseLeftButtonUp+=(s,e)=>area.ReleaseMouseCapture();
   var lane=C<Grid>("Lane");
   lane.MouseLeftButtonDown+=(s,e)=>{if(busy||movie==null)return;lane.CaptureMouse();Scrub(e.GetPosition(lane).X);};
   lane.MouseMove+=(s,e)=>{if(lane.IsMouseCaptured)Scrub(e.GetPosition(lane).X);};
   lane.MouseLeftButtonUp+=(s,e)=>lane.ReleaseMouseCapture();
   lane.SizeChanged+=(s,e)=>Markers();
   lane.MouseRightButtonUp+=(s,e)=>{if(busy||movie==null)return;e.Handled=true;Guard(()=>LaneMenu(e.GetPosition(lane).X));};
   foreach(string name in new[]{"Start","End","Fps","Budget","Cap"})Box(name).TextChanged+=(s,e)=>{if(!changing)Estimate();};
   foreach(string name in new[]{"Start","End"})Box(name).TextChanged+=(s,e)=>{if(!changing)CutsLater();};
   C<CheckBox>("Black").Click+=(s,e)=>KeyUi();
   C<ComboBox>("KeyMode").SelectionChanged+=(s,e)=>{if(changing)return;
    if(Index("KeyMode")>0&&Get("Threshold")=="18")Set("Threshold",6);
    if(Index("KeyMode")==1)keyColor=0x00B140;else if(Index("KeyMode")==2)keyColor=0xFFFFFF;
    picking=Index("KeyMode")==3;if(picking)Status("在画面上点一下背景，取它的颜色。");
    KeyUi();};
   cutLater.Interval=TimeSpan.FromMilliseconds(700);cutLater.Tick+=(s,e)=>{cutLater.Stop();DetectCuts();};
   On("Original",()=>View(false));On("Result",()=>{shown=result;View(true,true);});
   On("Play",Play);
   On("ExportBtn",Primary);
   On("Refit",()=>{if(imageView)FitImage();else if(musicView)BuildMusic();else Fit();});
   On("Cancel",()=>{if(cts!=null)cts.Cancel();Status("正在取消…");});
   On("Folder",()=>Process.Start(new ProcessStartInfo(Latest()){UseShellExecute=true}));
   On("Movie",MakeMovie);
   On("Copy",()=>{
    var d=System.IO.Path.Combine(Latest(),"AI");
    CopyText(File.ReadAllText(System.IO.Path.Combine(d,"README_AI.md"))+"\n\n"+File.ReadAllText(System.IO.Path.Combine(d,"manifest.json")));
    Status("已复制上次导出的说明和接口清单，可直接粘贴给 AI。",100);
   });
   On("ResetSearch",()=>ApplyLevel(1));
   C<ComboBox>("FitLevel").SelectionChanged+=(s,e)=>{if(!levelSync)ApplyLevel(Index("FitLevel"));};
   foreach(string n in new[]{"Reuse","denseFlow","residualFit","localRepair","Black"})C<CheckBox>(n).Click+=(s,e)=>SyncLevel();
   Box("Strength").TextChanged+=(s,e)=>SearchHint();
   C<ComboBox>("Mode").SelectionChanged+=(s,e)=>{if(!changing)ModeChanged(true);};
   C<ComboBox>("Framing").SelectionChanged+=(s,e)=>{if(!changing){Guard(()=>View(false));CutsLater();}};
   C<ComboBox>("Preset").SelectionChanged+=(s,e)=>{if(!changing&&Index("Preset")>=0&&Index("Preset")<Presets.Length)Guard(()=>ApplyPreset(Index("Preset")));};
   Watch(C<Panel>("Settings"));foreach(string name in new[]{"Start","End"})Box(name).TextChanged+=(s,e)=>Changed();
   Box("NameBox").TextChanged+=(s,e)=>{Describe();Flag("NameBox",!Regex.IsMatch(Get("NameBox"),@"\A[一-鿿A-Za-z0-9_]{1,16}\z"));};
   C<CheckBox>("Black").Checked+=(s,e)=>{Box("Threshold").IsEnabled=true;KeyUi();};
   C<CheckBox>("Black").Unchecked+=(s,e)=>{Box("Threshold").IsEnabled=false;KeyUi();};
   C<CheckBox>("Notify").Click+=(s,e)=>Describe();
   C<Canvas>("Ticks").SizeChanged+=(s,e)=>Markers();
   foreach(string box in new[]{"Start","End","Events"})Box(box).TextChanged+=(s,e)=>{if(!changing)Markers();};
   win.PreviewKeyDown+=(s,e)=>Guard(()=>Key(e));
   seek.ValueChanged+=(s,e)=>{if(!changing&&!busy){Pause();debounce.Stop();debounce.Start();}};
   debounce.Interval=TimeSpan.FromMilliseconds(60);debounce.Tick+=(s,e)=>{debounce.Stop();Guard(Render);};
   timer.Interval=TimeSpan.FromMilliseconds(25);timer.Tick+=(s,e)=>Guard(Tick);
   win.AllowDrop=true;
   win.PreviewDragOver+=(s,e)=>{e.Effects=!busy&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
   win.Drop+=(s,e)=>Guard(()=>{
    var a=e.Data.GetData(DataFormats.FileDrop) as string[];
    if(a==null||a.Length==0)return;
    if(busy){Status("正在处理，完成后再拖入文件。");return;}
    Dropped(a[0]);
   });
   win.Closing+=(s,e)=>{
    if(busy){e.Cancel=true;closing=true;if(cts!=null)cts.Cancel();Status("正在取消，完成后自动关闭…");return;}
    if(queue!=null&&queue.Running){e.Cancel=true;Status("批量队列还在运行，请先在队列窗口里全部取消。");return;}
    WritePrefs();
   };
   win.Closed+=(s,e)=>{Pause();StopListen();if(movie!=null)movie.Dispose();};
   Demo();C<CheckBox>("Advanced").IsChecked=prefs.advanced;AdvancedUi();
   if(!File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Dll)))
    Status("缺少 "+Dll+"。可以浏览示例，但无法试拟和导出。请完整解压工具包。");
   return win;
  }

  // ---------- keyboard, drag and drop ----------
  void Key(KeyEventArgs e){
   if(busy)return;
   if(Keyboard.Modifiers==ModifierKeys.Control){
    Action a=e.Key==System.Windows.Input.Key.I?Import:e.Key==System.Windows.Input.Key.E?(Action)Primary:null;
    if(a!=null){e.Handled=true;a();}
    return;
   }
   if(musicView||imageView)return;
   if(Keyboard.Modifiers!=ModifierKeys.None||Keyboard.FocusedElement is TextBox||Keyboard.FocusedElement is ComboBox||Keyboard.FocusedElement is ComboBoxItem)return;
   switch(e.Key){
    case System.Windows.Input.Key.Left:case System.Windows.Input.Key.Right:e.Handled=true;Step(e.Key==System.Windows.Input.Key.Left?-1:1);return;
    case System.Windows.Input.Key.Home:case System.Windows.Input.Key.End:e.Handled=true;Jump(e.Key==System.Windows.Input.Key.Home);return;
   }
   Action k=e.Key==System.Windows.Input.Key.Space?Play:e.Key==System.Windows.Input.Key.M?AddCue:e.Key==System.Windows.Input.Key.I?SetIn:e.Key==System.Windows.Input.Key.O?(Action)SetOut:null;
   if(k==null)return;
   e.Handled=true;if(!e.IsRepeat)k();
  }
  void Dropped(string f){
   string ext=System.IO.Path.GetExtension(f).ToLowerInvariant();
   if(Directory.Exists(f))throw new Exception("请拖入单个视频、项目、字幕或乐谱文件，不支持文件夹。");
   if(ext==".json"){
    var p=Project.Load(f);
    if((!String.IsNullOrEmpty(p.midi)||!String.IsNullOrEmpty(p.srt))&&MessageBox.Show(win,
     "这个项目关联了 MIDI 或 SRT。桌面版只载入视频设置，音乐请在音乐页另行导入。要沿用原字幕和乐谱，请用 CinemaCLI export。继续载入视频吗？",
     "载入视频设置",MessageBoxButton.YesNo,MessageBoxImage.Information)!=MessageBoxResult.Yes)return;
    if(imageView||musicView)SwitchMode(0);
    Load(p);return;
   }
   if(ext==".srt"){Status("桌面版仅导入视频和 MIDI。带 SRT 的项目可通过 CinemaCLI 导出。");return;}
   if(ext==".mid"||ext==".midi"){SwitchMode(true);Set("MusicMidi",f);Status("已填入乐谱 "+System.IO.Path.GetFileName(f)+"，点「生成音乐」。");return;}
   if(ImageFile.IsImage(f)){SwitchMode(2);LoadImage(f);return;}   // 图片进图片页
   if(musicView||imageView)SwitchMode(0);
   ImportFile(f);
  }

  // ---------- timeline ----------
  const double Pad=12,PadRight=18;
  double Span(){return Math.Max(1e-9,seek.Maximum-seek.Minimum);}
  double X(double t,double width){return (t-seek.Minimum)/Span()*width;}
  void Scrub(double x){
   double w=C<Grid>("Lane").ActualWidth-Pad-PadRight;if(w<=1)return;
   seek.Value=Math.Max(seek.Minimum,Math.Min(seek.Maximum,seek.Minimum+(x-Pad)/w*Span()));
  }
  void Jump(bool home){
   Pause();double a,b;
   if(output){a=seek.Minimum;b=seek.Maximum;}
   else{if(!Selection(out a,out b))return;b=Math.Max(a,b-.5/Math.Max(1,movie.info[3]));}
   seek.Value=home?a:b;
  }
  bool Selection(out double a,out double b){
   a=b=0;if(movie==null)return false;
   double s,t;
   if(!Double.TryParse(Get("Start"),NumberStyles.Float,CultureInfo.InvariantCulture,out s)||!Double.TryParse(Get("End"),NumberStyles.Float,CultureInfo.InvariantCulture,out t))return false;
   if(t==0)t=movie.info[0];
   a=s;b=t;return s>=0&&t>s;
  }
  static string Clock(double t,bool fine){
   if(t<0)t=0;int m=(int)(t/60);double s=t-m*60;
   return m+":"+s.ToString(fine?"00.00":"00",CultureInfo.InvariantCulture);
  }
  void RulerMarks(){
   var c=C<Canvas>("Ruler");c.Children.Clear();
   double w=c.ActualWidth;if(movie==null||w<=0)return;
   double span=Span(),step=60;
   foreach(double v in new[]{.1,.25,.5,1,2,5,10,15,30,60,120,300,600}){if(v/span*w>=64){step=v;break;}}
   bool fine=step<1;
   for(double t=Math.Ceiling(seek.Minimum/step-1e-9)*step;t<=seek.Maximum+1e-9;t+=step){
    double x=X(t,w);
    var tick=new Rectangle{Width=1,Height=6,Fill=Faint};Canvas.SetLeft(tick,x);Canvas.SetTop(tick,16);c.Children.Add(tick);
    var text=new TextBlock{Text=Clock(t,fine),FontSize=10.5,Foreground=Dim,FontFamily=new FontFamily("Consolas")};
    Canvas.SetLeft(text,x+3);Canvas.SetTop(text,3);c.Children.Add(text);
    for(int k=1;k<4;k++){
     double u=X(t+step*k/4,w);if(u>w)break;
     var minor=new Rectangle{Width=1,Height=3,Fill=Faint};Canvas.SetLeft(minor,u);Canvas.SetTop(minor,19);c.Children.Add(minor);
    }
   }
  }
  void RangeBand(){
   var c=C<Canvas>("Range");c.Children.Clear();
   double w=c.ActualWidth,h=c.ActualHeight;if(movie==null||w<=0||h<=0)return;
   double y=Math.Max(6,h*.22),hh=Math.Max(8,h-2*y);
   var bar=new Rectangle{Width=w,Height=hh,Fill=Track,RadiusX=2,RadiusY=2};Canvas.SetTop(bar,y);c.Children.Add(bar);
   double a,b;
   if(output){a=seek.Minimum;b=seek.Maximum;}else if(!Selection(out a,out b))return;
   if(output)return;
   double l=Math.Max(0,X(a,w)),r=Math.Min(w,X(b,w));if(r<=l)return;
   var band=new Rectangle{Width=r-l,Height=hh,Fill=Band};Canvas.SetLeft(band,l);Canvas.SetTop(band,y);c.Children.Add(band);
   foreach(double x in new[]{l,r-2}){
    var edge=new Rectangle{Width=2,Height=hh+6,Fill=Accent};Canvas.SetLeft(edge,x);Canvas.SetTop(edge,y-3);c.Children.Add(edge);
   }
   TrialBand(c,w,y,hh);
  }
  // 试转过的片段：绿色标在原片时间轴上。播放到这里显示拟合画面，可以开对比
  static readonly Brush TrialFill=Freeze(new SolidColorBrush(Color.FromArgb(0xC0,0x5C,0xC8,0x8A)));
  void TrialBand(Canvas c,double w,double y,double hh){
   if(trial==null||output)return;
   double l=Math.Max(0,X(trial.p.start,w)),r=Math.Min(w,X(trial.p.start+trial.duration,w));if(r<=l)return;
   var band=new Rectangle{Width=Math.Max(3,r-l),Height=hh,Fill=TrialFill,RadiusX=2,RadiusY=2};
   Canvas.SetLeft(band,l);Canvas.SetTop(band,y);c.Children.Add(band);
  }
  void Markers(){
   RulerMarks();RangeBand();
   var band=C<Canvas>("Ticks");band.Children.Clear();
   double range=seek.Maximum-seek.Minimum;
   if(movie==null||range<=0||band.ActualWidth<=0)return;
   double start,end;
   try{start=D("Start");end=D("End");}catch{return;}
   if(end==0)end=movie.info[0];
   var taken=new List<double>();
   foreach(string token in Events()){
    var cue=Cue.Parse(token);
    if(cue==null||cue.id<=0)continue;
    double t=cue.at,at=start+t;int id=cue.id;
    if(!(t>=0&&at<end&&at>=seek.Minimum&&at<=seek.Maximum))continue;
    taken.Add(at);
    var mark=new Border{Width=14,Height=16,Cursor=Cursors.Hand,Background=Brushes.Transparent,
      ToolTip="事件 "+id+(String.IsNullOrEmpty(cue.label)?"":"「"+cue.label+"」")+"   ·   片段 "+Pack.F(t)+" 秒   ·   原片 "+Pack.F(at)+" 秒",
      Child=new Path{Data=Geometry.Parse("M4.5,0 L9,4.5 L4.5,9 L0,4.5 Z"),Fill=Accent,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
    Canvas.SetLeft(mark,X(at,band.ActualWidth)-7);
    mark.MouseLeftButtonDown+=(s,e)=>{
     if(busy)return;
     e.Handled=true;Pause();changing=true;seek.Value=at;changing=false;debounce.Stop();Guard(Render);
    };
    band.Children.Add(mark);
   }
  }
  string[] Events(){
   return Get("Events").Replace('＝','=').Split(new[]{',','，',';','；'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0).Take(256).ToArray();
  }
  void SetIn(){
   Pause();if(output)View(false);
   Set("Start",Pack.F(Math.Round(seek.Value,4)));Status("入点 "+Clock(seek.Value,true));
  }
  void SetOut(){
   Pause();if(output)View(false);
   Set("End",Pack.F(Math.Round(seek.Value,4)));Status("出点 "+Clock(seek.Value,true)+"（不含此刻）");
  }
  void AddCue(){
   Pause();string note="";
   if(!Check("Notify")){C<CheckBox>("Notify").IsChecked=true;Describe();note="    ·    已开启服务端回传";}
   Project p=Read();double at=Math.Round(seek.Value-p.start,5);
   if(at<0||at>=p.Length(movie.info[0]))throw new Exception("请先把播放头移到入点和出点之间。");
   if(p.events.Length>=256)throw new Exception("事件数已达到 256。");
   int id=1;while(p.events.Any(c=>c.id==id))id++;
   Set("Events",String.Join(", ",p.events.Concat(new[]{new Cue{at=at,id=id}}).OrderBy(c=>c.at).Select(c=>c.Text())));
   Box("Events").CaretIndex=Get("Events").Length;Box("Events").ScrollToEnd();
   Status("已添加事件 "+id+"    ·    片段内 "+Pack.F(at)+" 秒"+note);
  }
  void Step(int d){
   Pause();debounce.Stop();
   int fps=output?shown.p.fps:Math.Min(30,Math.Max(1,N("Fps")));
   double origin=output?shown.p.start:D("Start");
   double index=(seek.Value-origin)*fps;
   if(output&&seek.Value>=seek.Maximum-1e-8)index=shown.frames.Length-1;
   double next=(d>0?Math.Floor(index+1e-5)+1:Math.Ceiling(index-1e-5)-1);
   if(output)next=Math.Min(shown.frames.Length-1,next);
   changing=true;seek.Value=origin+next/fps;changing=false;Render();
  }

  // ---------- preview ----------
  void Wipe(double x){
   split=Math.Max(0,Math.Min(704,x));
   C<Image>("Underlay").Clip=new RectangleGeometry(new Rect(0,0,split,396));
   Canvas.SetLeft(C<Border>("Divider"),split-1);Canvas.SetLeft(C<Border>("Grip"),split-12);
  }
  void Overlay(byte[] original){
   bool on=comparing&&original!=null;
   var layer=C<Image>("Underlay");
   layer.Visibility=C<Canvas>("Guide").Visibility=on?Visibility.Visible:Visibility.Collapsed;
   C<Grid>("FrameView").Cursor=on?Cursors.SizeWE:Cursors.Arrow;
   C<Button>("Compare").Tag=on?"on":null;
   layer.Source=on?BitmapSource.Create(704,396,96,96,PixelFormats.Bgr24,null,original,704*3):null;
   if(on)Wipe(split);
  }
  void Display(byte[] img,string text){
   C<Image>("Picture").Source=BitmapSource.Create(704,396,96,96,PixelFormats.Bgr24,null,img,704*3);
   Label("ViewLabel",text);C<TextBlock>("ViewLabel").ToolTip=text;
   Label("Time",Clock(seek.Value,true)+"  /  "+Clock(seek.Maximum,true));
   C<TextBlock>("Time").ToolTip="原片 "+Pack.F(seek.Value)+" 秒"+(output?"   ·   片段 "+Pack.F(seek.Value-shown.p.start)+" 秒":"");
  }
  byte[] Source(){return movie.Read(Math.Min(seek.Value,Math.Max(0,movie.info[0]-.5/movie.info[3])),Index("Framing")==1);}
  void Render(){
   sampleSource=null;HideStill();
   C<Button>("Compare").IsEnabled=(output||trial!=null)&&!busy;
   C<Button>("Original").Tag=output?null:"on";
   C<Button>("Result").Tag=output&&shown==result?"on":null;
   // 原片视图里播放头落在试转段内：显示试转的拟合画面，可以开对比
   bool inTrial=!output&&trial!=null&&seek.Value>=trial.p.start-1e-6&&seek.Value<trial.p.start+trial.duration-1e-6;
   if(output||inTrial){
    var j=output?shown:trial;
    int i=Math.Max(0,Math.Min(j.frames.Length-1,(int)((seek.Value-j.p.start)*j.p.fps+.00001)));
    if(lastIndex==i&&playing){Label("Time",Clock(seek.Value,true)+"  /  "+Clock(seek.Maximum,true));return;}
    lastIndex=i;
    Frame f=j.frames[i];if(f.alias>=0)f=j.frames[f.alias];
    var fitted=j.Preview(i);bool measure=!playing&&j.p.blackKey<0;
    byte[] orig=comparing||measure?movie.Read(j.p.start+(double)i/j.p.fps,j.p.framing=="crop"):null;
    string score="";double psnr=0;
    if(measure){psnr=Metrics.Psnr(orig,fitted);score="  ·  "+Metrics.Text(Metrics.Ssim(orig,fitted,704,396),psnr);}
    Display(fitted,(j==result?"成片":"试转")+"  ·  第 "+(i+1)+" / "+j.frames.Length+" 帧  ·  "+f.Display.Length+" 图元"+score);
    if(measure)C<TextBlock>("ViewLabel").ToolTip="相似度为结构相似度（SSIM），越接近 100% 越像。PSNR "+psnr.ToString("0.00")+" dB，越高越好。";
    Label("Subtitle",j.subtitles==null?"":j.subtitles[i]??"");
    Overlay(comparing?orig:null);
   }else{lastIndex=-1;if(trial==null)comparing=false;Overlay(null);Label("Subtitle","");Display(Source(),"原片  ·  静音预览");}
  }
  void View(bool rendered,bool preserve=false){
   Pause();debounce.Stop();lastIndex=-1;sampleSource=null;changing=true;output=rendered;
   seek.Minimum=0;seek.Maximum=rendered?shown.p.start+shown.duration:movie.info[0];
   seek.Minimum=rendered?shown.p.start:0;
   if(rendered){if(!preserve)seek.Value=shown.p.start;}else if(shown!=result)shown=null;
   changing=false;Markers();Render();
  }
  void Pause(){timer.Stop();watch.Stop();playing=false;PlayIcon(false);}
  void PlayIcon(bool on){
   var p=C<Path>("PlayIcon");if(p!=null)p.Data=Geometry.Parse(on?"M0,0 L3.5,0 L3.5,12 L0,12 Z M6.5,0 L10,0 L10,12 L6.5,12 Z":"M0,0 L10,6 L0,12 Z");
  }
  void Play(){
   if(playing){Pause();lastIndex=-1;Render();return;}
   debounce.Stop();baseTime=seek.Value>=seek.Maximum-.001?seek.Minimum:seek.Value;
   playing=true;PlayIcon(true);watch.Restart();timer.Start();
  }
  void Tick(){
   double t=baseTime+watch.Elapsed.TotalSeconds;
   changing=true;seek.Value=Math.Min(seek.Maximum,t);changing=false;Render();if(t>=seek.Maximum)Pause();
  }

  // ---------- settings panel ----------
  void Estimate(){
   if(movie==null)return;
   double a,b,mb;int fps,cap;
   bool okA=Num("Start",out a)&&a>=0&&a<movie.info[0];
   bool okB=Num("End",out b)&&b>=0&&(b==0||b<=movie.info[0]+.002);
   if(okA&&okB&&b!=0&&b<=a){okB=false;}
   bool okF=Int("Fps",out fps)&&fps>=1&&fps<=30;
   bool okC=Int("Cap",out cap)&&cap>=16&&cap<=Project.MaxCap;
   bool okM=Num("Budget",out mb)&&mb>=.1&&mb<=20;
   Flag("Start",!okA);Flag("End",!okB);Flag("Fps",!okF);Flag("Cap",!okC);Flag("Budget",!okM);
   string problem=!okA?"入点需在 0 到 "+movie.info[0].ToString("0.###")+" 秒之间。":!okB?"出点需大于入点且不超过片长，填 0 表示到片尾。":
    !okF?"帧率请填 1–30 的整数。":!okC?"图元上限请填 16–"+Project.MaxCap+" 的整数。":!okM?"预算请填 0.1–20 MB。":null;
   C<TextBlock>("Estimate").Foreground=problem==null?(Brush)win.FindResource("muted"):Bad;
   if(problem!=null){Label("Estimate",problem);return;}
   if(b==0)b=movie.info[0];
   int n=(int)Math.Ceiling((b-a)*fps-1e-7);
   if(n>8000){C<TextBlock>("Estimate").Foreground=Bad;Label("Estimate",String.Format("{0} 帧，超过 8000 帧上限。请缩短片段或降低帧率。",n));return;}
   Label("Estimate",String.Format("{0:0.###} 秒  ·  {1} 帧  ·  平均 {2:0.0} KB / 帧",b-a,n,mb*1000/n)+(cap>2000?"\n图元超过 2000 时手机可能明显卡顿":""));
  }
  bool Num(string k,out double v){return Double.TryParse(Get(k),NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&!Double.IsNaN(v)&&!Double.IsInfinity(v);}
  bool Int(string k,out int v){return Int32.TryParse(Get(k),out v);}
  void Flag(string k,bool bad){var b=Box(k);if(bad)b.BorderBrush=Bad;else b.ClearValue(Control.BorderBrushProperty);}
  void AdvancedUi(){
   C<FrameworkElement>("AdvancedBox").Visibility=Check("Advanced")?Visibility.Visible:Visibility.Collapsed;
  }
  // 用途预设：播放方式、帧率、图元上限、预算和抠像。任何一项改动后显示为「自定义」。
  class Preset{public string name;public int mode,fps,cap;public double mb;public bool black;}
  static readonly Preset[] Presets={
   new Preset{name="视频",mode=0,fps=16,cap=1500,mb=10,black=false},
   new Preset{name="技能大招",mode=1,fps=16,cap=800,mb=2,black=true},
   new Preset{name="剧情过场",mode=1,fps=16,cap=1200,mb=6,black=false},
   new Preset{name="动态背景",mode=2,fps=12,cap=600,mb=2,black=false}};
  void ApplyPreset(int k){
   var v=Presets[k];
   changing=true;
   C<ComboBox>("Mode").SelectedIndex=v.mode;
   Set("Fps",v.fps);Set("Cap",v.cap);Set("Budget",Pack.F(v.mb));
   changing=false;
   ModeChanged(true);
   if(v.mode!=0){C<CheckBox>("Black").IsChecked=v.black;KeyUi();}
   if(v.mode==1&&!Check("Notify"))C<CheckBox>("Notify").IsChecked=true;
   Describe();SearchHint();Estimate();Markers();Changed();
   Status("已套用「"+v.name+(k==0?"预设":"")+"」。参数只是起点，建议先试转动作最密集的两秒。");
  }
  // 当前参数和哪个预设一致；都不一致时为「自定义」
  void ShowPreset(){
   int found=-1;
   for(int k=0;k<Presets.Length&&found<0;k++){
    var v=Presets[k];int fps,cap;double mb;
    if(Index("Mode")==v.mode&&Int("Fps",out fps)&&fps==v.fps&&Int("Cap",out cap)&&cap==v.cap&&Num("Budget",out mb)&&Math.Abs(mb-v.mb)<1e-9&&(v.mode==0||Check("Black")==v.black))found=k;
   }
   bool was=changing;changing=true;C<ComboBox>("Preset").SelectedIndex=found<0?Presets.Length:found;changing=was;
   Label("PresetName",found<0?"自定义":Presets[found].name+"预设");
   C<Border>("PresetBadge").Background=found<0?(Brush)win.FindResource("field"):(Brush)win.FindResource("accentSoft");
   C<TextBlock>("PresetName").Foreground=found<0?(Brush)win.FindResource("muted"):(Brush)win.FindResource("accent");
  }
  int Search(){
   int n;
   if(!Int32.TryParse(Get("Strength"),out n)||n<1||n>2000)throw new Exception("搜索强度请填写 1–2000 的整数。");
   return n==DefaultStrength?0:n;
  }
  bool levelSync;
  static readonly int[] strengths={38,82,240,1200};
  void ApplyLevel(int i){
   if(i<0||i>3)return;
   levelSync=true;
   try{
    C<CheckBox>("Reuse").IsChecked=true;
    C<CheckBox>("denseFlow").IsChecked=i>=2;
    C<CheckBox>("residualFit").IsChecked=i>=2;
    C<CheckBox>("localRepair").IsChecked=i==3;
    Set("Strength",strengths[i]);
   }finally{levelSync=false;}
   SyncLevel();Changed();
  }
  void SyncLevel(){
   if(levelSync)return;
   levelSync=true;
   try{
    int v;int i=int.TryParse(Get("Strength"),out v)?Array.IndexOf(strengths,v):-1;
    if(i<0||!Check("Reuse")||Check("denseFlow")!=(i>=2)||Check("residualFit")!=(i>=2)||Check("localRepair")!=(i==3))i=4;
    C<ComboBox>("FitLevel").SelectedIndex=i;
    bool active=!Check("Black");
    C<CheckBox>("denseFlow").IsEnabled=active&&Check("Reuse");
    C<CheckBox>("residualFit").IsEnabled=C<CheckBox>("localRepair").IsEnabled=active;
    Label("LevelNote",!active?"抠像时仅调整搜索强度":new[]{"适合试片，优先速度","日常使用，沿用 1.2 默认设置","追踪运动，改善轮廓细节","逐帧修补，适合最终出片","已使用自定义参数"}[i]);
   }finally{levelSync=false;}
  }
  void SearchHint(){
   SyncLevel();
   int n;bool ok=Int32.TryParse(Get("Strength"),out n)&&n>0&&n<=2000;
   Flag("Strength",!ok);
   Label("SearchInfo",ok?(n==DefaultStrength?"默认":"自定义")+"  ·  每个新图元 "+n+" 次初选，"+(2*n)+" 次微调":"请填写 1–2000 的整数");
  }
  void ModeChanged(bool reset){
   bool cinema=Index("Mode")==0;
   if(reset){
    Set("Lead",cinema?"0.535":"0");if(cinema)C<CheckBox>("Black").IsChecked=false;
   }
   Box("Lead").IsEnabled=cinema;
   C<CheckBox>("Black").IsEnabled=!cinema;
   C<CheckBox>("Danmaku").IsEnabled=cinema;if(!cinema)C<CheckBox>("Danmaku").IsChecked=false;
   Box("Threshold").IsEnabled=!cinema&&Check("Black");KeyUi();
   C<FrameworkElement>("KeyBox").Visibility=cinema?Visibility.Collapsed:Visibility.Visible;
   C<UIElement>("AreaBox").IsEnabled=!cinema;if(cinema){Set("AreaX",0);Set("AreaY",0);Set("AreaScale",1);}
   if(reset)C<Expander>("TriggerBox").IsExpanded=Index("Mode")==1;
   Describe();
  }
  void Describe(){
   if(Index("Mode")<0)return;
   string name=Get("NameBox");
   Label("Hint",new[]{"自动开播，结束后显示重播按钮。","后台预热，收到「"+name+"播放」后显示。","自动循环，不显示加载与结算界面。"}[Index("Mode")]);
   Label("Signals",(Index("Mode")==1?"接收  "+name+"播放、"+name+"停止\n":"")+(Check("Notify")?"完整参数见导出的 AI 接入包。":"已关闭回传，请清空时间点和乐谱。"));
  }

  // ---------- project ----------
  void Load(Project p){
   Pause();debounce.Stop();p.Check();
   var m=new Movie(p.input);
   try{p.Length(m.info[0]);m.Read(p.start,p.framing=="crop");}catch{m.Dispose();throw;}
   if(movie!=null)movie.Dispose();
   movie=m;input=p.input;
   changing=true;output=false;result=null;shown=null;trial=null;latest=null;lastIndex=-1;sampleSource=null;comparing=false;
   foreach(string k in new[]{"Folder","Copy","Movie","Refit"})C<Button>(k).Visibility=Visibility.Collapsed;
   C<Button>("Result").IsEnabled=false;stale=true;C<Button>("ExportBtn").Content="开始拟合";
   Label("File",input=="@demo"?"星芒  ·  内置演示":System.IO.Path.GetFileName(input));
   C<TextBlock>("File").ToolTip=input=="@demo"?null:input;
   Label("Metadata",String.Format("{0} × {1}   ·   {2:0.##} fps   ·   {3:0.###} 秒",m.info[1],m.info[2],m.info[3],m.info[0]));
   Set("NameBox",p.name);Set("Start",p.start);Set("End",p.end);Set("Budget",p.budgetMB);Set("Fps",p.fps);Set("Cap",p.cap);
   Set("Lead",p.lead);HideStill();
   Set("ContainerId",p.container);Set("ImageId",p.image);Set("TextId",p.text);Set("CursorId",p.cursor);
   Set("Threshold",p.blackKey<0?18:p.blackKey);
   keyColor=p.keyColor;Set("KeyTol",p.keyTolerance);Set("AreaX",p.areaX);Set("AreaY",p.areaY);Set("AreaScale",p.areaScale);C<ComboBox>("KeyMode").SelectedIndex=Math.Max(0,Array.IndexOf(keyModes,p.keyMode));
   C<CheckBox>("Black").IsChecked=p.blackKey>=0;C<CheckBox>("Notify").IsChecked=p.signals;C<CheckBox>("Reuse").IsChecked=p.reuse;C<CheckBox>("Danmaku").IsChecked=p.danmaku;
   C<ComboBox>("Resolution").SelectedIndex=Math.Max(0,Array.IndexOf(Project.Widths,p.width));
   C<CheckBox>("denseFlow").IsChecked=p.denseFlow;C<CheckBox>("residualFit").IsChecked=p.residualFit;C<CheckBox>("localRepair").IsChecked=p.localRepair;Set("Strength",p.searchStrength>0?p.searchStrength:DefaultStrength);SearchHint();
   C<ComboBox>("Framing").SelectedIndex=p.framing=="crop"?1:0;
   C<ComboBox>("Mode").SelectedIndex=Array.IndexOf(modes,p.mode);
   Set("Events",String.Join(", ",p.events.Select(c=>c.Text())));
   seek.Minimum=0;seek.Maximum=m.info[0];seek.Value=p.start;
   changing=false;ModeChanged(false);Estimate();ShowPreset();Markers();Render();Status("原片预览为静音。点「单帧试拟」或「试转 2 秒」查看效果，满意后点「开始拟合」。");
   CutsLater();
  }

  // ---------- keying ----------
  static readonly string[] keyModes={"black","green","white","color"};
  int keyColor=0x00B140;
  bool picking;
  void KeyUi(){
   SyncLevel();
   bool on=Check("Black")&&C<CheckBox>("Black").IsEnabled,color=Index("KeyMode")>0;
   C<ComboBox>("KeyMode").IsEnabled=on;Box("KeyTol").IsEnabled=on;
   var vis=color?Visibility.Visible:Visibility.Collapsed;
   Box("KeyTol").Visibility=C<TextBlock>("KeyTolLabel").Visibility=C<Border>("KeySwatch").Visibility=vis;
   C<Border>("KeySwatch").Background=new SolidColorBrush(Color.FromRgb((byte)(keyColor>>16),(byte)(keyColor>>8),(byte)keyColor));
   if(!on||Index("KeyMode")!=3)picking=false;
  }
  void Pick(MouseButtonEventArgs e){
   var img=C<Image>("Picture");var at=e.GetPosition(img);
   if(img.ActualWidth<1||at.X<0||at.Y<0||at.X>=img.ActualWidth||at.Y>=img.ActualHeight){Status("请点在画面里。");return;}
   int x=(int)(at.X/img.ActualWidth*704),y=(int)(at.Y/img.ActualHeight*396);
   var px=Source();int k=(Math.Min(395,y)*704+Math.Min(703,x))*3;
   keyColor=(px[k+2]<<16)|(px[k+1]<<8)|px[k];picking=false;KeyUi();Changed();
   Status("已取背景色 #"+keyColor.ToString("X6")+"。点「单帧试拟」查看抠像效果。");
  }

  // ---------- 画面突变点 ----------
  // 素材、起止或构图变化后在后台重算，结果只用于时间轴上的空心标记。
  List<double> cuts;
  string cutKey;
  CancellationTokenSource cutting;
  DispatcherTimer cutLater=new DispatcherTimer();
  string CurrentCutKey(){try{return Cuts.Key(ReadConfig(true));}catch(Exception){return null;}}
  void CutsLater(){}   // 时间轴上不再显示画面突变点，不做后台检测
  async void DetectCuts(){
   Project p;try{p=ReadConfig(true);}catch(Exception){return;}
   string key=Cuts.Key(p);if(key==cutKey)return;
   if(cutting!=null)cutting.Cancel();
   var token=new CancellationTokenSource();cutting=token;
   try{
    var found=await Task.Run(()=>Cuts.Detect(p,token.Token,null));
    if(cutting!=token)return;
    cuts=found;cutKey=key;Markers();
   }catch(OperationCanceledException){}
   catch(Exception){}
   finally{if(cutting==token)cutting=null;}
  }

  // ---------- 时间轴右键菜单 ----------
  void LaneMenu(double x){
   Pause();Scrub(x);debounce.Stop();Render();
   var menu=new ContextMenu{PlacementTarget=C<Grid>("Lane")};
   Func<string,string,Action,MenuItem> item=(text,key,a)=>{var m=new MenuItem{Header=text,InputGestureText=key};m.Click+=(s,e)=>Guard(a);menu.Items.Add(m);return m;};
   bool inside=!output;
   item("设为入点","I",SetIn).IsEnabled=inside;
   item("设为出点","O",SetOut).IsEnabled=inside;
   menu.Items.Add(new Separator());
   item("在这里添加事件","M",AddCue);
   item("清除入点和出点","",()=>{Pause();if(output)View(false);Set("Start",0);Set("End",0);Status("已清除入点和出点，片段为整段视频。");}).IsEnabled=inside;
   menu.IsOpen=true;
  }

  // ---------- 参数变化 ----------
  // 拟合之后改动参数：回到「开始拟合」，旧结果仍可在「成片」里查看，但不能直接导出。
  void Watch(DependencyObject root){
   foreach(object o in LogicalTreeHelper.GetChildren(root)){
    var d=o as DependencyObject;if(d==null)continue;
    if(d is TextBox)((TextBox)d).TextChanged+=(s,e)=>Changed();
    else if(d is ComboBox){if(((ComboBox)d).Name!="Preset")((ComboBox)d).SelectionChanged+=(s,e)=>Changed();}
    else if(d is CheckBox){if(((CheckBox)d).Name!="Advanced")((CheckBox)d).Click+=(s,e)=>Changed();}
    if(!(d is ComboBox))Watch(d);
   }
  }
  static bool SameFit(Project a,Project b){
   return a.input==b.input&&a.start==b.start&&a.end==b.end&&a.fps==b.fps&&a.width==b.width&&
    a.cap==b.cap&&a.budgetMB==b.budgetMB&&a.framing==b.framing&&a.reuse==b.reuse&&a.denseFlow==b.denseFlow&&a.residualFit==b.residualFit&&a.localRepair==b.localRepair&&
    a.Strength()==b.Strength()&&a.quality==b.quality&&a.blackKey==b.blackKey&&
    (a.blackKey<0||(a.keyMode==b.keyMode&&a.keyColor==b.keyColor&&a.keyTolerance==b.keyTolerance));
  }
  void Changed(){
   if(changing||movie==null)return;
   ShowPreset();
   if(trial!=null){trial=null;lastIndex=-1;Markers();if(!output&&!busy)Guard(Render);}
   if(result==null)return;
   bool reuse=false;
   try{reuse=SameFit(result.p,Read());}catch(Exception){}
   stale=!reuse;
   C<Button>("ExportBtn").Content=reuse?"导出到…":"开始拟合";
   C<Button>("Refit").Visibility=reuse?Visibility.Visible:Visibility.Collapsed;
   Status(reuse?"可以复用已拟合的画面。导出时应用当前设置。":"请检查参数，画面设置变化后需要重新拟合。");
  }

  // Keep the level's template indices when switching material.
  void Templates(Project p){
   int a,b,c,d;
   if(Int32.TryParse(Get("ContainerId"),out a)&&Int32.TryParse(Get("ImageId"),out b)&&Int32.TryParse(Get("TextId"),out c)&&Int32.TryParse(Get("CursorId"),out d)&&Distinct(a,b,c,d)){
    p.container=a;p.image=b;p.text=c;p.cursor=d;
   }else if(Distinct(prefs.container,prefs.image,prefs.text,prefs.cursor)){
    p.container=prefs.container;p.image=prefs.image;p.text=prefs.text;p.cursor=prefs.cursor;
   }
  }
  static bool Distinct(params int[] ids){return ids.All(x=>x>0)&&ids.Distinct().Count()==ids.Length;}
  // 启动时载入内置示例，按视频预设。导入视频后沿用当前参数。
  void Demo(){
   var v=Presets[0];
   var p=new Project{mode=modes[v.mode],fps=v.fps,cap=v.cap,budgetMB=v.mb,lead=.535,blackKey=-1,events=new[]{new Cue{at=.45,id=1},new Cue{at=2.4,id=2}}};
   Templates(p);
   if(prefs.last!=null){
    var s=prefs.last;
    var q=new Project{mode=s.mode,fps=s.fps,cap=s.cap,budgetMB=s.budgetMB,width=s.width,framing=s.framing,reuse=s.reuse,denseFlow=s.denseFlow,residualFit=s.residualFit,localRepair=s.localRepair,searchStrength=s.searchStrength,blackKey=s.blackKey,keyMode=s.keyMode,keyColor=s.keyColor,keyTolerance=s.keyTolerance,
     areaX=s.areaX,areaY=s.areaY,areaScale=s.areaScale,lead=s.lead,signals=true,danmaku=s.danmaku,events=p.events,container=p.container,image=p.image,text=p.text,cursor=p.cursor};
    try{Load(q);Status("已恢复上次拟合时的参数。导入视频或把视频拖进窗口就能换素材。");return;}catch(Exception){}
   }
   Load(p);
   Status("内置示例。导入视频或把视频拖进窗口就能换素材。");
  }
  // 每次拟合成功时记下当时的参数（写一次设置文件），下次打开时恢复。
  void Remember(Project p){
   prefs.last=new Project{mode=p.mode,fps=p.fps,cap=p.cap,budgetMB=p.budgetMB,width=p.width,framing=p.framing,reuse=p.reuse,denseFlow=p.denseFlow,residualFit=p.residualFit,localRepair=p.localRepair,searchStrength=p.searchStrength,blackKey=p.blackKey,keyMode=p.keyMode,keyColor=p.keyColor,keyTolerance=p.keyTolerance,
    areaX=p.areaX,areaY=p.areaY,areaScale=p.areaScale,lead=p.lead,input="",name="片段",events=new Cue[0]};
   WritePrefs();
  }
  string Choose(string filter){
   Pause();var d=new OpenFileDialog{Filter=filter};return d.ShowDialog(win)==true?d.FileName:null;
  }
  void Import(){
   var f=Choose("视频文件|*.mp4;*.mov;*.m4v;*.m4s;*.wmv;*.avi;*.mkv;*.webm|所有文件|*.*");
   if(f!=null)ImportFile(f);
  }
  // 导入新视频：保留界面上的全部参数，只换素材，清空入出点和事件。
  void ImportFile(string f){
   var p=Snapshot();p.events=new Cue[0];p.start=0;p.end=0;if(input=="@demo"&&p.name=="星芒")p.name="片段";
   p.input=f;
   using(var m=new Movie(f))if(m.info[0]>30)p.end=30;
   try{Load(p);}
   catch(Exception e){
    var v=Presets[0];var q=new Project{input=f,name=p.name,mode=modes[v.mode],fps=v.fps,cap=v.cap,budgetMB=v.mb,lead=.535,blackKey=-1,end=p.end};Templates(q);Load(q);
    Status("当前参数有误（"+Friendly(e)+"），已改用视频预设。");return;
   }
   if(p.end>0)Status("已选取前 30 秒。右键时间轴可以重设入点和出点，单次最多 8,000 帧。");
  }
  // 读界面上的参数，不做校验；无效的数字保持默认值。
  Project Snapshot(){
   var p=new Project{input=input,name=Get("NameBox"),mode=modes[Math.Max(0,Index("Mode"))],quality="fine",width=Project.Widths[Math.Max(0,Index("Resolution"))],framing=Index("Framing")==1?"crop":"fit",
    signals=Check("Notify"),reuse=Check("Reuse"),denseFlow=Check("denseFlow"),residualFit=Check("residualFit"),localRepair=Check("localRepair"),danmaku=Check("Danmaku"),keyMode=keyModes[Math.Max(0,Index("KeyMode"))],keyColor=keyColor,srt="",midi=""};
   int i;double d;
   if(Int("Fps",out i))p.fps=i;if(Int("Cap",out i))p.cap=i;if(Num("Budget",out d))p.budgetMB=d;if(Num("Lead",out d))p.lead=d;
   if(Int("Strength",out i)&&i!=DefaultStrength)p.searchStrength=i;
   p.blackKey=Check("Black")&&Int("Threshold",out i)?i:-1;if(Int("KeyTol",out i))p.keyTolerance=i;
   if(Num("AreaX",out d))p.areaX=d;if(Num("AreaY",out d))p.areaY=d;if(Num("AreaScale",out d))p.areaScale=d;
   if(p.mode=="cinema"){p.blackKey=-1;p.keyMode="black";p.areaX=p.areaY=0;p.areaScale=1;}else{p.lead=0;p.danmaku=false;}
   Templates(p);
   return p;
  }
  void Help(){
   string dir=AppDomain.CurrentDomain.BaseDirectory;
   foreach(string name in new[]{"使用说明.txt","README.md"}){
    string f=System.IO.Path.Combine(dir,name);
    if(File.Exists(f)){Process.Start("notepad.exe","\""+f+"\"");return;}
   }
   throw new Exception("找不到使用说明.txt。请完整解压工具包。");
  }
  string Latest(){
   if(latest==null||!Directory.Exists(latest))throw new Exception("上次导出的目录已被移动或删除，请重新导出。");
   return latest;
  }
  static void CopyText(string s){
   for(int i=0;;i++){
    try{Clipboard.SetDataObject(s,true);return;}
    catch(System.Runtime.InteropServices.ExternalException){
     if(i>=5)throw new Exception("剪贴板被其他程序占用，请稍后再试。");
     Thread.Sleep(80);
    }
   }
  }
  void LibraryInfo(){
   int songs=0;try{songs=Tracks.Library.slices.Select(s=>s.bgm).Distinct().Count();}catch(Exception){}
   Label("MusicInfo",songs>0?"音色：多音色拟合，切片来自 "+songs+" 首背景音乐":"音色：经典单音色（10127）"+(songs==0?"，未找到切片库":""));
  }
  double D(string k){double v;if(!Num(k,out v))throw new Exception("请输入有效数字，小数点使用英文句点。");return v;}
  int N(string k){int v;if(!Int32.TryParse(Get(k),out v))throw new Exception("帧率、图元、阈值与模板索引请填写整数。");return v;}
  Project Read(){return ReadConfig(false);}
  Project ReadConfig(bool visualOnly){
   Project p=new Project{input=input,name=Get("NameBox"),mode=modes[Index("Mode")],quality="fine",width=Project.Widths[Math.Max(0,Index("Resolution"))],searchStrength=Search(),framing=Index("Framing")==1?"crop":"fit",
    budgetMB=D("Budget"),start=D("Start"),end=D("End"),lead=D("Lead"),cap=N("Cap"),fps=N("Fps"),signals=Check("Notify"),reuse=Check("Reuse"),denseFlow=Check("denseFlow"),residualFit=Check("residualFit"),localRepair=Check("localRepair"),danmaku=Check("Danmaku")&&Index("Mode")==0,
    blackKey=Check("Black")?N("Threshold"):-1,keyMode=Check("Black")?keyModes[Math.Max(0,Index("KeyMode"))]:"black",keyColor=keyColor,keyTolerance=Index("KeyMode")>0&&Check("Black")?N("KeyTol"):28,areaX=D("AreaX"),areaY=D("AreaY"),areaScale=D("AreaScale"),srt="",midi="",music="auto",drums=false,container=N("ContainerId"),image=N("ImageId"),text=N("TextId"),cursor=N("CursorId")};
   if(visualOnly){p.midi="";p.srt="";}
   else p.events=Events().Select(x=>{
    var c=Cue.Parse(x);
    if(c==null)throw new Exception("事件格式示例：0.45=1 命中, 1.2=2（名称可省略）");
    return c;}).ToArray();
   p.Check();p.Length(movie.info[0]);return p;
  }
  void ReadPrefs(){
   try{if(SettingsFile!=null&&File.Exists(SettingsFile))prefs=new JavaScriptSerializer().Deserialize<Prefs>(File.ReadAllText(SettingsFile))??new Prefs();}
   catch{prefs=new Prefs();}
  }
  void WritePrefs(){
   if(SettingsFile==null)return;
   try{
    int a,b,c,d;
    if(Int32.TryParse(Get("ContainerId"),out a)&&Int32.TryParse(Get("ImageId"),out b)&&Int32.TryParse(Get("TextId"),out c)&&Int32.TryParse(Get("CursorId"),out d)&&Distinct(a,b,c,d)){
     prefs.container=a;prefs.image=b;prefs.text=c;prefs.cursor=d;
    }
    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile));
    File.WriteAllText(SettingsFile,Export.Json(prefs),Export.utf);
   }catch{}
  }

  // ---------- long operations ----------
  void Busy(bool state){
   busy=state;Pause();debounce.Stop();
   foreach(string k in new[]{"ProjectButtons","Settings","MusicSettings","ImageSettings","ModeVideo","ModeMusic","ModeImage","SaveStill","ExportBtn","Refit","Original","Sample","Trial","Prev","Next","Play","Start","End","Seek"})C<UIElement>(k).IsEnabled=!state;
   C<Button>("Listen").IsEnabled=!state&&musicJob!=null;
   C<Button>("Result").IsEnabled=!state&&result!=null;
   C<Button>("Movie").Visibility=(shown??result??trial)!=null?Visibility.Visible:Visibility.Collapsed;C<Button>("Movie").IsEnabled=!state;
   C<Button>("Compare").IsEnabled=!state&&(output||sampleSource!=null||trial!=null);
   C<Button>("Cancel").Visibility=state?Visibility.Visible:Visibility.Collapsed;
   if(musicView)C<Button>("Movie").Visibility=Visibility.Collapsed;
   if(!state&&closing)win.Dispatcher.BeginInvoke(new Action(()=>win.Close()));
  }
  async void Trial(){
   try{
    Pause();var p=ReadConfig(true);double length=p.Length(movie.info[0]);
    double t=seek.Value;
    if(t<p.start||t>p.start+length-.033)t=p.start;
    double len=Math.Min(2,p.start+length-t);
    p.start=t;p.end=t+len;
    p.budgetMB=Math.Min(p.budgetMB,Math.Max(.1,.048+(p.budgetMB-.048)*len/length));
    cts=new CancellationTokenSource();Busy(true);Status("试转画面…");
    var job=new Job(p){cancel=cts.Token};
    job.report=(n,s)=>win.Dispatcher.BeginInvoke(new Action(()=>{if(busy)Status(s,n);}));
    await Task.Run(()=>job.Convert());
    job.script=null;trial=job;comparing=true;   // 新的试转替换上一段
    if(output)View(false);else Markers();
    changing=true;seek.Value=t;changing=false;lastIndex=-1;Render();
    string done=String.Format("试转 {0:0.##} 秒  ·  {1:0.00} MB  ·  用时 {2:0.0} 秒  ·  时间轴上的绿色段可以播放和对比，未写文件",len,job.bytes/1e6,job.seconds);
    Status(done,100);Similarity(job,done);
   }catch(OperationCanceledException){Status("试转已取消。");}
   catch(Exception e){Status("试转未完成");Fail(e);}
   finally{Busy(false);}
  }
  async void Sample(){
   try{
    Pause();var p=ReadConfig(true);var img=Source();
    var fitImg=img;if(p.width!=704)using(var m=new Movie(p.input,p.width))fitImg=m.Read(Math.Min(seek.Value,Math.Max(0,movie.info[0]-.5/movie.info[3])),Index("Framing")==1);
    cts=new CancellationTokenSource();
    Busy(true);Status("正在试拟当前帧…",30);
    var job=new Job(p){cancel=cts.Token};
    var items=await Task.Run(()=>job.FitStill(fitImg));
    cts.Token.ThrowIfCancellationRequested();
    var pixels=Job.Draw(items,p.blackKey);
    ShowStill(items,p);
    sampleSource=img;lastIndex=-1;comparing=true;Label("Subtitle","");Overlay(img);
    Display(pixels,"单帧试拟  ·  "+p.cap+" 图元上限"+(p.blackKey<0?"  ·  "+Metrics.Text(Metrics.Ssim(img,pixels,704,396),Metrics.Psnr(img,pixels)):""));Status("拖动分隔线对比原片与拟合。满意的话可以点「保存图片 Lua」把这一帧单独导出。");
   }catch(OperationCanceledException){Status("单帧试拟已取消。");}
   catch(Exception e){Status("试拟未完成");Fail(e);}
   finally{Busy(false);}
  }
  async void MakeMovie(){
   var j=output?shown:(trial??result);if(j==null)return;
   var d=new SaveFileDialog{FileName=j.p.name+"_预览.mp4",Filter="成片版 MP4（只有拟合画面）|*.mp4|对比版 MP4（左原片、右拟合）|*.mp4"};
   if(!String.IsNullOrEmpty(prefs.exportDir)&&Directory.Exists(prefs.exportDir))d.InitialDirectory=prefs.exportDir;
   if(d.ShowDialog(win)!=true)return;
   bool compare=d.FilterIndex==2;string path=d.FileName;
   try{
    if(String.Equals(System.IO.Path.GetFullPath(path),System.IO.Path.GetFullPath(j.p.input),StringComparison.OrdinalIgnoreCase))
     throw new IOException("预览不能覆盖原视频，请另选文件名。");
    cts=new CancellationTokenSource();Busy(true);Status("正在写预览视频…");
    var token=cts.Token;
    var outPath=await Task.Run(()=>PreviewVideo.SafeWrite(j,path,compare,(n,s)=>win.Dispatcher.BeginInvoke(new Action(()=>{if(busy)Status(s,n);})),token));
    Status(outPath.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)?"预览视频已保存："+outPath:"这台电脑不能写 MP4（可能缺少媒体组件），已改存为 PNG 序列："+outPath,100);
   }catch(OperationCanceledException){Status("预览视频已取消。");}
   catch(Exception e){Status("预览视频未完成");Fail(e);}
   finally{Busy(false);}
  }
  // 全片平均相似度：均匀取至多 24 帧，在后台用单独的解码器读原片。抠像片段不计算。
  async void Similarity(Job j,string text){
   if(j.p.blackKey>=0)return;
   try{
    var r=await Task.Run(()=>{
     double s=0,q=0;int n=Math.Min(24,j.frames.Length);
     using(var m=new Movie(j.p.input))for(int k=0;k<n;k++){
      int i=(int)((k+.5)*j.frames.Length/n);
      var a=m.Read(j.p.start+(double)i/j.p.fps,j.p.framing=="crop");var b=j.Preview(i);
      s+=Metrics.Ssim(a,b,704,396);q+=Metrics.Psnr(a,b);
     }
     return new[]{s/n,q/n};
    });
    if(busy||(shown!=j&&result!=j&&trial!=j))return;
    Status(text+"  ·  平均"+Metrics.Text(r[0],r[1])+"（PSNR "+r[1].ToString("0.0")+" dB）",100);
   }catch(Exception){}
  }
  // 第一步：拟合整段，结果留在内存里，可以在「成片」里逐帧查看。
  async void Fit(){
   try{
    Pause();var p=Read();
    cts=new CancellationTokenSource();Busy(true);Status("开始拟合…");
    var j=new Job(p){cancel=cts.Token,keepItems=true};
    j.report=(n,s)=>win.Dispatcher.BeginInvoke(new Action(()=>{if(busy)Status(s,n);}));
    await Task.Run(()=>j.Convert());
    shown=result=j;trial=null;stale=false;latest=null;Remember(p);
    C<Button>("ExportBtn").Content="导出到…";C<Button>("Refit").Visibility=Visibility.Visible;
    C<Button>("Folder").Visibility=C<Button>("Copy").Visibility=Visibility.Collapsed;
    changing=true;seek.Value=p.start;changing=false;View(true);
    string done=String.Format("拟合完成  ·  {0:0.000} MB  ·  {1} 帧  ·  平均 {2:0} / 峰值 {3} 图元  ·  用时 {4:0.0} 秒",j.bytes/1e6,j.frames.Length,j.average,j.peak,j.seconds);
    Status(done,100);Similarity(j,done);
   }catch(OperationCanceledException){Status("拟合已取消。");}
   catch(Exception e){Status("拟合未完成");Fail(e);}
   finally{Busy(false);}
  }
 }
}
