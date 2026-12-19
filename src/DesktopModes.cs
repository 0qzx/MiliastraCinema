using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Rectangle = System.Windows.Shapes.Rectangle;
using Path = System.Windows.Shapes.Path;

namespace Cinema {
 // 三个模式（动画 / 音乐 / 图片）、单帧保存为图片 Lua、动画和音乐联合导出。图片页见 DesktopImage.cs。
 public partial class Desktop {
  bool musicView, loadingMusic;
  MusicJob musicJob;
  bool musicStale = true;
  Shape[] stillItems;
  Project stillProject;
  MediaPlayer listener;
  DispatcherTimer listenTimer;
  string listenFile;
  Rectangle rollHead;
  static readonly string[] musicModes = { "auto", "trigger", "loop" };

  // 动效：淡入并从下方轻轻上移。只在元素没有自己的变换时加位移，避免覆盖已有动画。
  static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
  static void FadeIn(UIElement e, double dy, int ms) {
   if (e == null) return;
   e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut });
   if (dy == 0) return;
   var t = e.RenderTransform as TranslateTransform;
   if (t == null) { if (e.RenderTransform != null && e.RenderTransform != Transform.Identity) return; t = new TranslateTransform(); e.RenderTransform = t; }
   t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut });
  }
  void SetupModes() {
   // 启动时整个界面淡入
   FadeIn(win.Content as UIElement, 0, 320);
   On("ModeVideo", () => SwitchMode(0));
   On("ModeMusic", () => SwitchMode(1));
   SetupImage();
   On("PickMusic", () => { var f = Choose("MIDI 乐谱|*.mid;*.midi"); if (f != null) Set("MusicMidi", f); });
   On("Listen", Listen);
   On("SaveStill", SaveStill);
   loadingMusic = true;
   Set("MusicName", prefs.musicName ?? "配乐");
   C<ComboBox>("MusicMode").SelectedIndex = Math.Max(0, Array.IndexOf(musicModes, prefs.musicMode));
   C<ComboBox>("MusicVoice").SelectedIndex = prefs.musicVoice == "classic" ? 1 : 0;
   C<CheckBox>("MusicDrums").IsChecked = prefs.musicDrums;
   loadingMusic = false;
   Box("MusicMidi").TextChanged += (s, e) => MusicChanged();
   Box("MusicName").TextChanged += (s, e) => MusicChanged();
   C<ComboBox>("MusicMode").SelectionChanged += (s, e) => MusicChanged();
   C<ComboBox>("MusicVoice").SelectionChanged += (s, e) => MusicChanged();
   C<CheckBox>("MusicDrums").Click += (s, e) => MusicChanged();
   C<Canvas>("Roll").SizeChanged += (s, e) => DrawRoll();
   LibraryInfo();
  }

  // ---------- 模式切换 ----------
  void SwitchMode(bool music) { SwitchMode(music ? 1 : 0); }
  // 0 动画，1 音乐，2 图片
  void SwitchMode(int mode) {
   int now = musicView ? 1 : imageView ? 2 : 0;
   if (busy || mode == now) return;
   Pause(); StopListen(); musicView = mode == 1; imageView = mode == 2;
   var shift = (TranslateTransform)win.FindName("ModeShift");
   var anim = new DoubleAnimation(84 * mode, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
   shift.BeginAnimation(TranslateTransform.XProperty, anim);
   C<Button>("ModeVideo").Tag = mode == 0 ? "on" : null; C<Button>("ModeMusic").Tag = mode == 1 ? "on" : null; C<Button>("ModeImage").Tag = mode == 2 ? "on" : null;
   var show = Visibility.Visible; var hide = Visibility.Collapsed;
   C<FrameworkElement>("VideoView").Visibility = mode == 0 ? show : hide;
   C<FrameworkElement>("MusicView").Visibility = mode == 1 ? show : hide;
   C<FrameworkElement>("ImageView").Visibility = mode == 2 ? show : hide;
   C<FrameworkElement>("Settings").Visibility = mode == 0 ? show : hide;
   C<FrameworkElement>("MusicSettings").Visibility = mode == 1 ? show : hide;
   C<FrameworkElement>("ImageSettings").Visibility = mode == 2 ? show : hide;
   C<FrameworkElement>("TimelineRow").Visibility = mode == 0 ? show : hide;
   C<FrameworkElement>("ProjectButtons").Visibility = mode == 0 ? show : hide;
   string[] views = { "VideoView", "MusicView", "ImageView" }, panels = { "Settings", "MusicSettings", "ImageSettings" };
   FadeIn(C<FrameworkElement>(views[mode]), 10, 240);
   FadeIn(C<FrameworkElement>(panels[mode]), 10, 280);
   UpdateActions();
   Status(mode == 1 ? (musicJob == null ? "选择 MIDI 乐谱后点「生成音乐」。" : "音乐已生成，可以试听或导出。")
    : mode == 2 ? (imageSrc == null ? "把图片拖进窗口，或在右侧选择图片。" : "图片模式。") : "动画模式。");
  }
  static void Appear(UIElement e, bool on) {
   bool was = e.Visibility == Visibility.Visible;
   e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
   if (on && !was) FadeIn(e, 6, 220);
  }
  void UpdateActions() {
   var go = C<Button>("ExportBtn"); var again = C<Button>("Refit");
   if (imageView) {
    bool ready = imageJob != null && !imageStale;
    go.Content = ready ? "导出到…" : "开始拟合"; again.Content = "重新拟合";
    Appear(again, ready);
    C<Button>("Movie").Visibility = Visibility.Collapsed;
   } else if (musicView) {
    bool ready = musicJob != null && !musicStale;
    go.Content = ready ? "导出到…" : "生成音乐"; again.Content = "重新生成";
    Appear(again, ready);
    C<Button>("Movie").Visibility = Visibility.Collapsed;
   } else {
    bool ready = result != null && !stale;
    go.Content = ready ? "导出到…" : "开始拟合"; again.Content = "重新拟合";
    Appear(again, ready);
    C<Button>("Movie").Visibility = (shown ?? result) != null ? Visibility.Visible : Visibility.Collapsed;
   }
  }
  void Primary() {
   if (imageView) { if (imageJob != null && !imageStale) ExportImage(); else FitImage(); }
   else if (musicView) { if (musicJob != null && !musicStale) ExportMusic(); else BuildMusic(); }
   else { if (result != null && !stale) ExportTo(); else Fit(); }
  }

  // ---------- 单帧保存为图片 Lua ----------
  void ShowStill(Shape[] items, Project p) {
   stillItems = items; stillProject = p;
   var b = C<Button>("SaveStill");
   if (b.Visibility != Visibility.Visible) { b.Visibility = Visibility.Visible; FadeIn(b, 6, 220); }
  }
  void HideStill() {
   stillItems = null; stillProject = null;
   var b = C<Button>("SaveStill"); if (b != null) b.Visibility = Visibility.Collapsed;
  }
  async void SaveStill() {
   if (stillItems == null) return;
   var p = stillProject; var items = stillItems;
   string dir = PickFolder(); if (dir == null) return;
   var ip = new ImageProject { name = p.name, mode = p.mode == "trigger" ? "signal" : "show", width = p.width, cap = p.cap, framing = p.framing,
    areaX = p.areaX, areaY = p.areaY, areaScale = Math.Max(.05, p.areaScale), container = p.container, image = p.image };
   var job = new ImageJob(ip, items, p.blackKey, p.blackKey < 0 ? "none" : p.keyMode);
   try {
    var path = Export.Clean(System.IO.Path.Combine(dir, p.name + "_图片_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    cts = new CancellationTokenSource(); Busy(true); Status("正在写入图片 Lua…", 50);
    await Task.Run(() => { job.Encode(); job.Write(path); });
    latest = path; C<Button>("Folder").Visibility = C<Button>("Copy").Visibility = Visibility.Visible;
    Status("已导出图片 Lua（" + job.shapes + " 个图元，" + (job.bytes / 1000.0).ToString("0.0") + " KB）到 " + path, 100);
   } catch (Exception e) { Status("图片未导出"); Fail(e); }
   finally { Busy(false); if (stillItems == null && items != null) { stillItems = items; stillProject = p; C<Button>("SaveStill").Visibility = Visibility.Visible; } }
  }
  string PickFolder() {
   Pause();
   var d = new System.Windows.Forms.FolderBrowserDialog { Description = "选择保存位置，工具会在里面新建一个目录。", ShowNewFolderButton = true };
   if (!String.IsNullOrEmpty(prefs.exportDir) && Directory.Exists(prefs.exportDir)) d.SelectedPath = prefs.exportDir;
   if (d.ShowDialog(new Owner { Handle = new WindowInteropHelper(win).Handle }) != System.Windows.Forms.DialogResult.OK) return null;
   prefs.exportDir = d.SelectedPath; return d.SelectedPath;
  }

  // ---------- 音乐 ----------
  MusicProject ReadMusic() {
   int container; if (!Int32.TryParse(Get("ContainerId"), out container)) container = prefs.container > 0 ? prefs.container : 1073741849;
   var m = new MusicProject { name = Get("MusicName"), midi = Get("MusicMidi"), voice = Index("MusicVoice") == 1 ? "classic" : "auto",
    mode = musicModes[Math.Max(0, Index("MusicMode"))], drums = Check("MusicDrums"), container = container };
   m.Check(); return m;
  }
  void MusicChanged() {
   if (loadingMusic) return;
   StopListen();
   string f = Get("MusicMidi");
   Label("MusicFile", f == "" ? "还没有乐谱" : System.IO.Path.GetFileName(f));
   if (musicJob != null && !musicStale) { musicStale = true; Label("MusicInfo", "参数已改动，需要重新生成。"); }
   if (musicView) UpdateActions();
  }
  async void BuildMusic() {
   try {
    StopListen(); var m = ReadMusic();
    cts = new CancellationTokenSource(); Busy(true); Status("正在生成音乐…", 30);
    var job = new MusicJob(m);
    await Task.Run(() => job.Build());
    musicJob = job; musicStale = false;
    prefs.musicName = m.name; prefs.musicVoice = m.voice; prefs.musicMode = m.mode; prefs.musicDrums = m.drums; WritePrefs();
    Label("MusicFile", System.IO.Path.GetFileName(m.midi));
    string voice = job.kind == "fit" ? "多音色拟合（" + job.voices + " 首背景音乐" + (job.folded > 0 ? "，" + job.folded + " 个音折返八度" : "") + "）" : "经典单音色";
    Label("MusicMeta", job.notes + " 个旋律音  ·  " + Pack.F(job.duration) + " 秒  ·  " + voice + (job.drumHits > 0 ? "  ·  鼓点 " + job.drumHits + " 次" : ""));
    Label("MusicInfo", "已生成  ·  Music.lua " + (job.bytes / 1000.0).ToString("0.0") + " KB");
    C<TextBlock>("MusicEmpty").Visibility = Visibility.Collapsed;
    DrawRoll(); UpdateActions();
    Status("音乐已生成：" + job.notes + " 个音，" + Pack.F(job.duration) + " 秒。可以试听，或点「导出到…」。", 100);
   } catch (Exception e) { Status("音乐未生成"); Fail(e); }
   finally { Busy(false); }
  }
  async void ExportMusic() {
   if (musicJob == null || musicStale) { BuildMusic(); return; }
   if (result != null && !stale) {
    var answer = MessageBox.Show(win, "动画也已经拟合好了。要把音乐合进动画的 Player.lua 一起导出吗？\n\n是：导出一个带音乐的 Player.lua（音乐从片段第 0 秒开始，按动画的音乐提前量对齐）\n否：只导出独立的 Music.lua", "联合导出", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
    if (answer == MessageBoxResult.Cancel) return;
    if (answer == MessageBoxResult.Yes) { ExportVideo(musicJob.p); return; }
   }
   string dir = PickFolder(); if (dir == null) return;
   var job = musicJob;
   try {
    var path = Export.Clean(System.IO.Path.Combine(dir, job.p.name + "_音乐_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    cts = new CancellationTokenSource(); Busy(true); Status("正在写入…", 50);
    await Task.Run(() => job.Write(path));
    latest = path; C<Button>("Folder").Visibility = C<Button>("Copy").Visibility = Visibility.Visible; WritePrefs();
    Status("已导出音乐到 " + path, 100);
   } catch (Exception e) { Status("导出未完成"); Fail(e); }
   finally { Busy(false); }
  }
  // 动画导出：音乐也生成好时询问是否联合导出
  void ExportTo() {
   if (musicJob != null && !musicStale) {
    var answer = MessageBox.Show(win, "音乐也已经生成好了。要把音乐合进动画的 Player.lua 一起导出吗？\n\n是：导出一个带音乐的 Player.lua（音乐从片段第 0 秒开始，按动画的音乐提前量对齐）\n否：只导出动画", "联合导出", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
    if (answer == MessageBoxResult.Cancel) return;
    ExportVideo(answer == MessageBoxResult.Yes ? musicJob.p : null); return;
   }
   ExportVideo(null);
  }
  // 拟合结果不变，只重新编码脚本头（加入或去掉音乐），然后写文件。
  async void ExportVideo(MusicProject music) {
   var source = result; if (source == null || stale || source.script == null) { Fit(); return; }
   string dir = PickFolder(); if (dir == null) return;
   try {
    var config=Read();
    if(!SameFit(source.p,config))throw new Exception("画面设置已变化，请重新拟合。");
    var j=CopyForExport(source,config);
    var path = Export.Clean(System.IO.Path.Combine(dir, j.p.name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    cts = new CancellationTokenSource(); j.cancel = cts.Token; Busy(true); Status(music != null ? "正在合入音乐…" : "正在写入…", 50);
    await Task.Run(() => { Embed(j, music); Export.Write(j, path); });
    latest = path; C<Button>("Folder").Visibility = C<Button>("Copy").Visibility = Visibility.Visible;
    WritePrefs();
    Status((music != null ? "已联合导出（" + j.notes + " 个音）到 " : "已导出到 ") + path, 100);
   } catch (OperationCanceledException) { Status("导出已取消。"); }
   catch (Exception e) { Status("导出未完成"); Fail(e); }
   finally { Busy(false); }
  }
  static Job CopyForExport(Job source,Project config){
   var j=new Job(config){duration=source.duration,sourceFps=source.sourceFps,seconds=source.seconds,
    subtitleData=source.subtitleData,subtitles=source.subtitles,captions=source.captions,keepItems=true};
   j.frames=source.frames.Select(f=>new Frame{id=f.id,alias=f.alias,reference=f.reference,
    items=f.items,flags=f.flags,keep=f.keep,shifts=f.shifts}).ToArray();
   return j;
  }
  static void Embed(Job j, MusicProject m) {

   if (m == null) { j.p.midi = ""; j.p.drums = false; }
   else { j.p.midi = m.midi; j.p.music = m.voice; j.p.drums = m.drums; j.p.signals = true; }
   j.notes = 0; j.drumHits = 0; j.drumDropped = 0; j.folded = 0; j.voices = 0;
   j.scoreData = Tracks.Midi(j);
   Pack.Encode(j);
   j.average = j.frames.Average(f => (f.alias < 0 ? f : j.frames[f.alias]).Display.Length);
  }

  // ---------- 钢琴卷帘 ----------
  void DrawRoll() {
   var c = C<Canvas>("Roll"); c.Children.Clear(); rollHead = null;
   double w = c.ActualWidth, h = c.ActualHeight;
   if (musicJob == null || w <= 0 || h <= 0) return;
   var notes = musicJob.melody; double dur = Math.Max(.1, musicJob.duration);
   if (notes.Count == 0) return;
   int lo = notes.Min(n => n.key) - 2, hi = notes.Max(n => n.key) + 2;
   double band = musicJob.drumNotes.Count > 0 ? 18 : 0, top = h - band - 4, row = Math.Max(2, Math.Min(10, top / Math.Max(1, hi - lo)));
   var accent = (Brush)win.FindResource("accent"); var grid = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x21));
   for (int k = lo; k <= hi; k++) if (k % 12 == 0) {
     var line = new Rectangle { Width = w, Height = 1, Fill = grid }; Canvas.SetTop(line, (hi - k) * top / (hi - lo)); c.Children.Add(line);
    }
   for (int i = 0; i < notes.Count; i++) {
    var n = notes[i]; double next = i + 1 < notes.Count ? notes[i + 1].t : dur;
    double x = n.t / dur * w, len = Math.Max(2, Math.Min(n.dur, next - n.t) / dur * w - 1);
    var r = new Rectangle { Width = len, Height = row, Fill = accent, RadiusX = 1.5, RadiusY = 1.5, Opacity = .55 + .45 * Math.Min(1, n.vel / 110.0) };
    Canvas.SetLeft(r, x); Canvas.SetTop(r, (hi - n.key) * top / (hi - lo) - row / 2); c.Children.Add(r);
   }
   var dim = (Brush)win.FindResource("dim");
   foreach (var d in musicJob.drumNotes) {
    var r = new Rectangle { Width = 2, Height = 10, Fill = dim }; Canvas.SetLeft(r, d.t / dur * w); Canvas.SetTop(r, h - band + 4); c.Children.Add(r);
   }
   rollHead = new Rectangle { Width = 1.5, Height = h, Fill = Brushes.White, Visibility = Visibility.Collapsed }; c.Children.Add(rollHead);
  }

  // ---------- 试听（正弦近似） ----------
  void Listen() {
   if (listener != null) { StopListen(); return; }
   if (musicJob == null) return;
   listenFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "千星映像_试听_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
   File.WriteAllBytes(listenFile, Synth(musicJob));
   listener = new MediaPlayer();
   listener.MediaEnded += (s, e) => StopListen();
   listener.Open(new Uri(listenFile)); listener.Play();
   C<Path>("ListenIcon").Data = Geometry.Parse("M0,0 L3.5,0 L3.5,12 L0,12 Z M6.5,0 L10,0 L10,12 L6.5,12 Z");
   if (listenTimer == null) { listenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; listenTimer.Tick += (s, e) => ListenTick(); }
   listenTimer.Start();
  }
  void ListenTick() {
   if (listener == null || musicJob == null) return;
   double t = listener.Position.TotalSeconds;
   Label("MusicTime", t.ToString("0.0") + " / " + musicJob.duration.ToString("0.0") + " 秒");
   var c = C<Canvas>("Roll");
   if (rollHead != null && c.ActualWidth > 0) { rollHead.Visibility = Visibility.Visible; Canvas.SetLeft(rollHead, t / Math.Max(.1, musicJob.duration) * c.ActualWidth); }
  }
  void StopListen() {
   if (listenTimer != null) listenTimer.Stop();
   if (listener != null) { try { listener.Stop(); listener.Close(); } catch (Exception) { } listener = null; }
   if (listenFile != null) { try { File.Delete(listenFile); } catch (Exception) { } listenFile = null; }
   var icon = C<Path>("ListenIcon"); if (icon != null) icon.Data = Geometry.Parse("M0,0 L10,6 L0,12 Z");
   if (rollHead != null) rollHead.Visibility = Visibility.Collapsed;
   C<Button>("Listen").IsEnabled = musicJob != null && !busy;
  }
  // 每个旋律音用正弦加二次谐波、指数衰减；鼓点用一小段噪声。22050 Hz 16 位单声道。
  static byte[] Synth(MusicJob job) {
   const int sr = 22050;
   int n = (int)((job.duration + 1) * sr);
   var buf = new float[n];
   var mel = job.melody;
   for (int i = 0; i < mel.Count; i++) {
    var note = mel[i]; double next = i + 1 < mel.Count ? mel[i + 1].t : job.duration;
    double len = Math.Min(1.6, Math.Max(.08, next - note.t)), f = 440 * Math.Pow(2, (note.key - 69) / 12.0), amp = .22 * Math.Min(1, note.vel / 100.0 + .3);
    int s0 = (int)(note.t * sr), s1 = Math.Min(n, s0 + (int)(len * sr));
    for (int s = s0; s < s1; s++) {
     double t = (s - s0) / (double)sr, env = Math.Min(1, t / .005) * Math.Exp(-t * 2.8) * Math.Min(1, (s1 - s) / (sr * .02));
     buf[s] += (float)(amp * env * (Math.Sin(2 * Math.PI * f * t) + .3 * Math.Sin(4 * Math.PI * f * t)));
    }
   }
   if (job.p.drums) {
    var rng = new Random(7);
    foreach (var d in job.drumNotes) {
     int s0 = (int)(d.t * sr), s1 = Math.Min(n, s0 + sr / 16);
     for (int s = s0; s < s1; s++) buf[s] += (float)(.12 * (rng.NextDouble() * 2 - 1) * Math.Exp(-(s - s0) / (sr * .015)));
    }
   }
   var ms = new MemoryStream(); var w = new BinaryWriter(ms);
   w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
   w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16);
   w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
   for (int i = 0; i < n; i++) w.Write((short)Math.Max(-32767, Math.Min(32767, buf[i] * 32767)));
   return ms.ToArray();
  }
 }
}
