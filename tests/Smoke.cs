using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cinema;

// Uses only the embedded demo. No desktop window or network connection required.
class Smoke {
 static void Expect(bool condition,string detail){if(!condition)throw new Exception(detail);}
 static Window win;
 static T Control<T>(string name) where T:class {return (T)win.FindName(name);}
 static void Click(string name){
  var b=Control<Button>(name);Expect(b.IsEnabled,name+" disabled");
  b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 }
 static void Draw(int w,int h,string path){
  var grid=(Grid)win.Content;grid.Background=win.Background;
  grid.Measure(new Size(w,h));grid.Arrange(new Rect(0,0,w,h));grid.UpdateLayout();
  if(Control<FrameworkElement>("VideoView").Visibility==Visibility.Visible)foreach(string name in new[]{"Trial","Compare","Next","Resolution","ExportBtn"}){
   var v=Control<FrameworkElement>(name);Expect(v.ActualWidth>0,name+" width");
  }
  if(path==null)return;
  var png=new PngBitmapEncoder();
  var img=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);img.Render(grid);
  png.Frames.Add(BitmapFrame.Create(img));using(var file=File.Open(path,FileMode.Create))png.Save(file);
 }
 static void Pump(Func<bool> done,int seconds,string what){
  var wait=Stopwatch.StartNew();
  while(!done()){
   if(wait.Elapsed.TotalSeconds>seconds)throw new TimeoutException(what+" timeout");
   var frame=new DispatcherFrame();
   win.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
   Dispatcher.PushFrame(frame);Thread.Sleep(5);
  }
 }
 // 四个音（C4 D4 E4 G4），每拍一个，120 BPM
 static byte[] Midi(){
  var t=new System.Collections.Generic.List<byte>();
  foreach(int k in new[]{60,62,64,67}){t.AddRange(new byte[]{0x00,0x90,(byte)k,100,0x83,0x60,0x80,(byte)k,0});}
  t.AddRange(new byte[]{0x83,0x60,0xFF,0x2F,0x00});
  var m=new System.Collections.Generic.List<byte>{0x4D,0x54,0x68,0x64,0,0,0,6,0,0,0,1,0x01,0xE0,0x4D,0x54,0x72,0x6B};
  int n=t.Count;m.AddRange(new byte[]{(byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n});m.AddRange(t);return m.ToArray();
 }
 static void Exercise(string[] args){
  Desktop.SettingsFile=null;
  var d=new Desktop();win=d.Create();
  Draw(948,635,null);
  var flags=BindingFlags.NonPublic|BindingFlags.Instance;
  Func<Project> read=()=> (Project)typeof(Desktop).GetMethod("Read",flags).Invoke(d,null);
  // 启动即视频预设：独立播放、16 帧、1500 图元、10 MB、精细
  Expect(Control<ComboBox>("Preset").SelectedIndex==0&&Control<TextBlock>("PresetName").Text=="视频预设","video preset");
  Expect(read().mode=="cinema"&&read().fps==16&&read().cap==1500&&read().budgetMB==10&&read().quality=="fine"&&read().width==704,"defaults");
  var strength=Control<TextBox>("Strength");strength.Text="160";
  Expect(read().Strength()==160,"strength");
  var levels=Control<ComboBox>("FitLevel");
  Expect(levels.SelectedIndex==4,"custom quality");
  levels.SelectedIndex=3;
  Expect(read().Strength()==1200&&read().denseFlow&&read().residualFit&&read().localRepair,"max quality");
  levels.SelectedIndex=0;
  Expect(read().Strength()==38&&!read().denseFlow&&!read().residualFit&&!read().localRepair,"quick quality");
  levels.SelectedIndex=2;
  Expect(read().Strength()==240&&read().denseFlow&&read().residualFit&&!read().localRepair,"fine quality");
  Click("ResetSearch");Expect(strength.Text=="82"&&read().Strength()==82,"default strength");
  Control<ComboBox>("Resolution").SelectedIndex=3;Expect(read().width==1280,"resolution");
  Control<ComboBox>("Resolution").SelectedIndex=1;
  Control<TextBox>("Cap").Text="3000";Expect(read().cap==3000,"cap above 2000");
  Control<TextBox>("Cap").Text="300";
  Expect(Control<ComboBox>("Preset").SelectedIndex==4&&Control<TextBlock>("PresetName").Text=="自定义","custom preset");
  Control<TextBox>("Start").Text="0.25";
  var seek=Control<Slider>("Seek");seek.Value=.625;
  typeof(Desktop).GetMethod("AddCue",flags).Invoke(d,null);
  Expect(read().events.Any(c=>c.id==3&&c.at==.375),"relative cue");
  var advanced=Control<CheckBox>("Advanced");advanced.IsChecked=true;advanced.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
  Expect(Control<FrameworkElement>("AdvancedBox").Visibility==Visibility.Visible,"advanced on");
  Click("Trial");
  var timeout=Stopwatch.StartNew();
  while(!Control<Button>("Trial").IsEnabled){
   if(timeout.Elapsed.TotalSeconds>35)throw new TimeoutException("trial timeout");
   var frame=new DispatcherFrame();
   win.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
   Dispatcher.PushFrame(frame);Thread.Sleep(5);
  }
  var job=(Job)typeof(Desktop).GetField("trial",flags).GetValue(d);
  Expect(typeof(Desktop).GetField("shown",flags).GetValue(d)==null&&seek.Minimum==0&&seek.Maximum==3&&seek.Value==.625,"trial keeps full timeline");
  var trialFill=typeof(Desktop).GetField("TrialFill",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  Expect(Control<Canvas>("Range").Children.OfType<System.Windows.Shapes.Rectangle>().Any(r=>r.Fill==trialFill),"trial band");
  Expect(job!=null&&job.frames.Length==32&&job.p.start==.625&&job.p.events.Length==0,"trial");
  Expect(job.bytes<=job.p.budgetMB*1e6&&read().events.Length==3,"unchanged project");
  Expect(Control<Image>("Underlay").Source!=null&&Control<Canvas>("Guide").Visibility==Visibility.Visible,"split");
  Expect(Control<TextBlock>("ViewLabel").Text.Contains("相似度"),"similarity label");
  Expect(Metrics.Ssim(new byte[704*396*3],new byte[704*396*3],704,396)>.999,"ssim identical");
  Click("Next");Expect(seek.Value==.6875,"next");
  Click("Prev");Expect(seek.Value==.625,"prev");
  typeof(Desktop).GetMethod("Wipe",flags).Invoke(d,new object[]{310d});
  Draw(1150,790,args.Length==0?null:args[0]);
  Expect(Control<Canvas>("Ticks").Children.Count==3,"markers on full timeline");
  Click("Compare");Expect(Control<Image>("Underlay").Source==null,"overlay reset");
  Click("Original");Expect(seek.Maximum==3,"full timeline");
  Expect(Control<Canvas>("Ticks").Children.Count==3,"original markers");
  var cts=new CancellationTokenSource();
  var cancelJob=new Job(new Project{searchStrength=2000,cap=2000}){cancel=cts.Token};
  using(var src=new Movie("@demo")){
   var pixels=src.Read(.5,false);cts.CancelAfter(20);
   try{cancelJob.Sample(pixels);throw new Exception("cancel ignored");}
   catch(OperationCanceledException){}
  }
  var p=new Project{mode="cinema",cap=256,quality="quick",budgetMB=.1};
  var j=new Job(p);j.Convert();
  Expect(j.bytes==Encoding.UTF8.GetByteCount(j.script)&&j.bytes<=100000,"budget");
  Expect(j.frames.Length==48&&j.frames.All(f=>f.alias<0||j.frames[f.alias].alias<0),"timeline");
  string tmp=Path.GetTempFileName();
  try{
   File.WriteAllText(tmp,"1\n00:00:00,000 --> 00:00:00,500\nTest\n");
   p.srt=tmp;var pre=new Job(p);pre.Preflight(3);
   Expect(pre.captions==1&&pre.subtitles[7]=="Test"&&pre.subtitles[8]==null,"SRT");
   File.WriteAllText(tmp,"bad subtitle");
   bool rejected=false;try{new Job(p).Preflight(3);}catch{rejected=true;}
   Expect(rejected,"bad SRT");
  }finally{File.Delete(tmp);}
  // Presets, timeline drawing and friendly errors.
  Control<ComboBox>("Preset").SelectedIndex=1;
  Expect(Control<ComboBox>("Mode").SelectedIndex==1&&Control<CheckBox>("Black").IsChecked==true&&Control<TextBox>("Cap").Text=="800","preset");
  Expect(Control<ComboBox>("Preset").SelectedIndex==1&&Control<TextBlock>("PresetName").Text=="技能大招预设","preset shown");
  Expect(Control<Canvas>("Ruler").Children.Count>0&&Control<Canvas>("Range").Children.Count>=2,"timeline");
  Control<TextBox>("Fps").Text="31";
  var flag=Control<TextBox>("Fps").BorderBrush as SolidColorBrush;
  Expect(flag!=null&&flag.Color==Color.FromRgb(0xE0,0x64,0x4F),"field flag");
  Control<TextBox>("Fps").Text="16";
  Expect(Desktop.Friendly(new DllNotFoundException("x")).Contains("CinemaCore.dll"),"friendly dll");
  Expect(Control<Button>("Queue")!=null&&Control<Button>("Movie")!=null&&Control<Button>("Refit")!=null,"controls");
  // 开始拟合 → 重新拟合 / 导出到；改参数后回到开始拟合
  Control<TextBox>("Start").Text="0";
  var go=Control<Button>("ExportBtn");Expect((string)go.Content=="开始拟合","fit label");
  Click("ExportBtn");
  var wait=Stopwatch.StartNew();
  while(!go.IsEnabled){
   if(wait.Elapsed.TotalSeconds>60)throw new TimeoutException("fit timeout");
   var frame=new DispatcherFrame();
   win.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
   Dispatcher.PushFrame(frame);Thread.Sleep(5);
  }
  Expect((string)go.Content=="导出到…"&&Control<Button>("Refit").Visibility==Visibility.Visible&&Control<Button>("Result").IsEnabled,"fitted");
  var fitted=(Job)typeof(Desktop).GetField("result",flags).GetValue(d);
  Expect(fitted!=null&&fitted.script!=null&&fitted.frames.Length==48,"fit result");
  Control<TextBox>("NameBox").Text="Trial12";
  Expect((string)go.Content=="导出到…","rename reused");
  var staticFlags=BindingFlags.NonPublic|BindingFlags.Static;
  var copy=typeof(Desktop).GetMethod("CopyForExport",staticFlags);
  var embed=typeof(Desktop).GetMethod("Embed",staticFlags);
  var cfg=read();cfg.signals=false;cfg.events=new Cue[0];cfg.danmaku=false;
  var plain=(Job)copy.Invoke(null,new object[]{fitted,cfg});
  embed.Invoke(null,new object[]{plain,null});
  Expect(!plain.script.Contains("DM_BEGIN")&&plain.script.Contains("trigger\",true,false"),"export options");
  var linked=(Job)copy.Invoke(null,new object[]{fitted,read()});
  var midPath=Path.GetTempFileName();
  try{
   File.WriteAllBytes(midPath,Midi());
   embed.Invoke(null,new object[]{linked,new MusicProject{midi=midPath,voice="classic"}});
   Expect(linked.notes>0&&plain.notes==0&&fitted.notes==0&&!plain.p.signals,"audio isolation");
  }finally{File.Delete(midPath);}
  string oldPreview=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()+".mp4");
  try{
   File.WriteAllText(oldPreview,"old");
   try{PreviewVideo.SafeWrite(plain,oldPreview,false,null,new CancellationToken(true));}catch(OperationCanceledException){}
   Expect(File.ReadAllText(oldPreview)=="old","preserved preview");
  }finally{File.Delete(oldPreview);}
  Click("Original");
  Control<TextBox>("Cap").Text="801";
  Expect((string)go.Content=="开始拟合"&&Control<Button>("Refit").Visibility!=Visibility.Visible,"stale after change");
  // 事件名称：文本里写名称，读出的项目带 label
  var events=Control<TextBox>("Events");string keep=events.Text;
  events.Text="0.2=1 命中, 0.4=2";
  Expect(read().events[0].label=="命中"&&read().events[1].label==null,"event label");
  events.Text=keep;
  // 抠像方式：绿幕时阈值从 18 降到 6，读出 keyMode
  var mode=Control<ComboBox>("Mode");int keepMode=mode.SelectedIndex;
  mode.SelectedIndex=2;Control<CheckBox>("Black").IsChecked=true;Control<TextBox>("Threshold").Text="18";
  Control<ComboBox>("KeyMode").SelectedIndex=1;
  Expect(read().keyMode=="green"&&read().blackKey==6&&read().keyColor==0x00B140,"green key");
  Control<ComboBox>("KeyMode").SelectedIndex=0;Control<CheckBox>("Black").IsChecked=false;mode.SelectedIndex=keepMode;
  // 单帧试拟后出现「保存图片 Lua」，换画面后消失
  Click("Sample");Pump(()=>Control<Button>("Sample").IsEnabled,60,"sample");
  Expect(Control<Button>("SaveStill").Visibility==Visibility.Visible,"still button");
  Click("Next");Expect(Control<Button>("SaveStill").Visibility!=Visibility.Visible,"still hidden");
  // 导入时保留参数：快照读出界面上的值
  Control<TextBox>("Fps").Text="12";
  var snap=(Project)typeof(Desktop).GetMethod("Snapshot",flags).Invoke(d,null);
  Expect(snap.fps==12&&snap.width==704&&snap.events.Length==0,"snapshot");
  Expect(((Prefs)typeof(Desktop).GetField("prefs",flags).GetValue(d)).last!=null,"remember on fit");
  // 音乐模式：生成独立音乐脚本
  string mid=Path.Combine(Path.GetTempPath(),"cinema_smoke_"+Guid.NewGuid().ToString("N")+".mid");
  File.WriteAllBytes(mid,Midi());
  try{
   Click("ModeMusic");
   Expect(Control<FrameworkElement>("MusicView").Visibility==Visibility.Visible&&Control<FrameworkElement>("TimelineRow").Visibility!=Visibility.Visible,"music view");
   Control<TextBox>("MusicMidi").Text=mid;
   Expect((string)go.Content=="生成音乐","music label");
   Click("ExportBtn");Pump(()=>go.IsEnabled,60,"music build");
   var mj=(MusicJob)typeof(Desktop).GetField("musicJob",flags).GetValue(d);
   Expect(mj!=null&&mj.notes==4&&mj.script.Contains("音乐旋律")&&(string)go.Content=="导出到…","music built");
   Draw(1150,790,args.Length==0?null:args[0].Replace(".png","_music.png"));
   Expect(Control<Canvas>("Roll").Children.Count>=4,"piano roll");
   Click("ModeVideo");Expect(Control<FrameworkElement>("VideoView").Visibility==Visibility.Visible,"video view");
  }finally{File.Delete(mid);}
  // 图片模式：拖入图片切到图片页，拟合出图元
  string png=Path.Combine(Path.GetTempPath(),"cinema_smoke_"+Guid.NewGuid().ToString("N")+".png");
  try{
   var px=new byte[96*54*4];for(int q=0;q<96*54;q++){px[4*q]=(byte)(q%96*2);px[4*q+1]=(byte)(q/96*4);px[4*q+2]=200;px[4*q+3]=255;}
   var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(96,54,96,96,PixelFormats.Bgra32,null,px,96*4)));
   using(var fs=File.Create(png))enc.Save(fs);
   typeof(Desktop).GetMethod("Dropped",flags).Invoke(d,new object[]{png});
   Expect(Control<FrameworkElement>("ImageView").Visibility==Visibility.Visible&&Control<FrameworkElement>("TimelineRow").Visibility!=Visibility.Visible,"image view");
   Expect((string)go.Content=="开始拟合","image label");
   Control<TextBox>("ImageCap").Text="64";
   Click("ExportBtn");Pump(()=>go.IsEnabled,60,"image fit");
   var ij=(ImageJob)typeof(Desktop).GetField("imageJob",flags).GetValue(d);
   Expect(ij!=null&&ij.items!=null&&ij.items.Length>0&&ij.items.Length<=64&&(string)go.Content=="导出到…","image fitted");
   Expect(Control<Image>("ImagePicture").Source!=null&&Control<Button>("ImageResult").IsEnabled,"image preview");
   Draw(1150,790,args.Length==0?null:args[0].Replace(".png","_image.png"));
   Click("ModeVideo");Expect(Control<FrameworkElement>("VideoView").Visibility==Visibility.Visible,"back to video");
  }finally{File.Delete(png);}
  win.Close();
 }
 [STAThread] public static int Main(string[] args){
  var app=new Application();
  SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
  try{Exercise(args);Console.WriteLine("PASS desktop, presets, resolution, cap, trial, compare, cue, step, cancel, budget, SRT, timeline, fit-then-export, still, snapshot, music mode, image mode, labels, keying");return 0;}
  catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
  finally{app.Shutdown();}
 }
}