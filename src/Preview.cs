using System;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Globalization;

namespace Cinema {
 // 导出拟合预览视频：1280×720，和游戏内画布一致。成片版只有拟合画面；对比版左右并排原片和拟合。
 // 用 Windows 自带的 Media Foundation 写 H.264 MP4；写不了时（如 N 版缺媒体组件）退回 PNG 序列。不导音频。
 public static class PreviewVideo {
  [DllImport("CinemaCore.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int writerOpen(string path, int w, int h, int fps, int kbps, out IntPtr handle);
  [DllImport("CinemaCore.dll")] static extern int writerFrame(IntPtr handle, byte[] bgra);
  [DllImport("CinemaCore.dll")] static extern int writerClose(IntPtr handle, int finish);
  public const int W = 1280, H = 720;

  // 返回实际写出的路径：MP4 文件，或 PNG 序列所在目录
  public static string SafeWrite(Job j,string target,bool compare,Action<int,string> progress,CancellationToken token){
   target=Path.GetFullPath(target);
   string tmp=Path.Combine(Path.GetDirectoryName(target),".cinema_"+Guid.NewGuid().ToString("N")+".mp4");
   try{
    var saved=Write(j,tmp,compare,progress,token);
    if(!String.Equals(saved,tmp,StringComparison.OrdinalIgnoreCase))return saved;
    token.ThrowIfCancellationRequested();
    if(File.Exists(target))File.Replace(tmp,target,null);else File.Move(tmp,target);
    return target;
   }finally{if(File.Exists(tmp))File.Delete(tmp);}
  }
  public static string Write(Job j, string path, bool compare, Action<int, string> report, CancellationToken cancel) {
   string result = null; Exception error = null;
   var t = new Thread(() => {
    try { result = Run(j, path, compare, report ?? delegate { }, cancel); } catch (Exception e) { error = e; }
   });
   t.SetApartmentState(ApartmentState.STA);
   t.Start(); t.Join();
   if (error != null) throw error;
   return result;
  }

  static string Run(Job j, string path, bool compare, Action<int, string> report, CancellationToken cancel) {
   var p = j.p;
   int n = j.frames.Length;
   IntPtr handle = IntPtr.Zero;
   string pngDir = null;
   int hr = -1;
   try { hr = writerOpen(Path.GetFullPath(path), W, H, p.fps, 6000, out handle); } catch (EntryPointNotFoundException) { } catch (DllNotFoundException) { }
   if (hr < 0 || handle == IntPtr.Zero) {
    pngDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileNameWithoutExtension(path) + "_png");
    if (Directory.Exists(pngDir) || File.Exists(pngDir)) throw new IOException("PNG 序列目录已存在：" + pngDir);
    Directory.CreateDirectory(pngDir);
   }
   bool finished = false;
   Movie movie = null;
   try {
    if (compare) movie = new Movie(p.input);
    var pixels = new byte[W * H * 4];
    for (int i = 0; i < n; i++) {
     cancel.ThrowIfCancellationRequested();
     var fitted = Bitmap(j.PreviewAt(i, compare ? 640 : W, compare ? 360 : H), compare ? 640 : W, compare ? 360 : H);
     var dv = new DrawingVisual();
     using (var dc = dv.RenderOpen()) {
      dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, W, H));
      if (compare) {
       var src = Bitmap(movie.Read(p.start + (double)i / p.fps, p.framing == "crop"), 704, 396);
       dc.DrawImage(src, new Rect(0, 180, 640, 360));
       dc.DrawImage(fitted, new Rect(640, 180, 640, 360));
       Caption(dc, "原片", 320, 150, 22, false);
       Caption(dc, "拟合  ·  " + p.fps + " 帧  ·  上限 " + p.cap, 960, 150, 22, false);
      } else dc.DrawImage(fitted, new Rect(0, 0, W, H));
      string sub = j.subtitles == null ? null : j.subtitles[i];
      if (!String.IsNullOrEmpty(sub)) Caption(dc, sub, W / 2.0, compare ? 600 : 640, compare ? 26 : 34, true);
     }
     var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
     rtb.Render(dv);
     if (pngDir != null) {
      var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
      using (var fs = File.Create(Path.Combine(pngDir, (i + 1).ToString("D5") + ".png"))) enc.Save(fs);
     } else {
      rtb.CopyPixels(pixels, W * 4, 0);
      int r = writerFrame(handle, pixels);
      if (r < 0) throw new Exception("写入预览视频失败，错误 " + r.ToString("X8"));
     }
     if (i % 5 == 0 || i == n - 1) report((i + 1) * 100 / n, "预览视频 " + (i + 1) + " / " + n);
    }
    finished = true;
   } finally {
    if (movie != null) movie.Dispose();
    if (handle != IntPtr.Zero) {
     int r = writerClose(handle, finished ? 1 : 0);
     if (!finished) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
     else if (r < 0) throw new Exception("保存预览视频失败，错误 " + r.ToString("X8"));
    }
   }
   return pngDir ?? Path.GetFullPath(path);
  }

  static BitmapSource Bitmap(byte[] bgr, int w, int h) {
   var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, bgr, w * 3);
   b.Freeze(); return b;
  }

  static void Caption(DrawingContext dc, string text, double cx, double cy, double size, bool outline) {
   var ft = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, Brushes.White, 1.0);
   ft.TextAlignment = TextAlignment.Center;
   var origin = new Point(cx, cy - ft.Height / 2);
   if (outline) {
    var geo = ft.BuildGeometry(origin);
    dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(220, 0, 0, 0)), 4) { LineJoin = PenLineJoin.Round }, geo);
    dc.DrawGeometry(Brushes.White, null, geo);
   } else {
    var dim = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), size, new SolidColorBrush(Color.FromRgb(170, 170, 170)), 1.0);
    dim.TextAlignment = TextAlignment.Center;
    dc.DrawText(dim, origin);
   }
  }

  // 编码器自检：上半红、下半蓝，写 1 秒后用解码器读回，检查方向和颜色。冒烟测试用。
  public static string SelfTest(string path) {
   IntPtr h;
   int hr = writerOpen(Path.GetFullPath(path), W, H, 10, 2000, out h);
   if (hr < 0) return "UNAVAILABLE " + hr.ToString("X8");
   var px = new byte[W * H * 4];
   for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int k = (y * W + x) * 4; bool top = y < H / 2; px[k] = (byte)(top ? 0 : 255); px[k + 1] = 0; px[k + 2] = (byte)(top ? 255 : 0); px[k + 3] = 255; }
   for (int i = 0; i < 10; i++) writerFrame(h, px);
   hr = writerClose(h, 1);
   if (hr < 0) return "FINALIZE " + hr.ToString("X8");
   using (var m = new Movie(path)) {
    var img = m.Read(.5, false);   // 704×396 BGR
    int top = (100 * 704 + 352) * 3, bottom = (300 * 704 + 352) * 3;
    bool ok = img[top + 2] > 180 && img[top] < 80 && img[bottom] > 180 && img[bottom + 2] < 80;
    return (ok ? "PASS" : "FAIL") + " top BGR " + img[top] + "," + img[top + 1] + "," + img[top + 2] + " bottom " + img[bottom] + "," + img[bottom + 1] + "," + img[bottom + 2] + " size " + m.info[1] + "x" + m.info[2];
   }
  }
 }
}
