using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Cinema {
 // 图片模式：一张图拟合成图元，导出只显示这张图的客户端脚本。
 public class ImageProject {
  public int schema = 1;
  public string input = "", name = "图片", mode = "show", framing = "fit", key = "auto";   // mode: show / signal；key: auto / none / alpha / black / green / white / color
  public int cap = 1500, width = 1280, searchStrength = 0, threshold = 18, keyColor = 0x00B140, keyTolerance = 28;
  public double areaX = 0, areaY = 0, areaScale = 1;
  public int container = 1073741849, image = 1073741847;
  public string Signal(string s) { return name + s; }
  public void Check() {
   if (schema != 1 || !Regex.IsMatch(name ?? "", @"\A[\u4e00-\u9fffA-Za-z0-9_]{1,16}\z")) throw new Exception("请用 1–16 个中文、字母、数字或下划线命名。");
   if (!new[] { "show", "signal" }.Contains(mode ?? "")) throw new Exception("显示方式应为 show 或 signal。");
   if (!new[] { "fit", "crop" }.Contains(framing ?? "")) throw new Exception("构图应为 fit 或 crop。");
   if (!new[] { "auto", "none", "alpha", "black", "green", "white", "color" }.Contains(key ?? "")) throw new Exception("抠像方式应为 auto、none、alpha、black、green、white 或 color。");
   if (!(cap >= 16 && cap <= Project.MaxCap)) throw new Exception("图元数请填 16–" + Project.MaxCap + "。");
   if (!Project.Widths.Contains(width)) throw new Exception("拟合分辨率宽度应为 512、704、960、1280 或 1920。");
   if (searchStrength < 0 || searchStrength > 2000) throw new Exception("搜索强度应为 1–2000，0 表示默认。");
   if (threshold < 0 || threshold > 200 || keyColor < 0 || keyColor > 0xFFFFFF || keyTolerance < 1 || keyTolerance > 200) throw new Exception("抠像阈值 0–200，背景色为 RGB，容差 1–200。");
   if (!(areaScale >= .05 && areaScale <= 1 && Math.Abs(areaX) <= 640 && Math.Abs(areaY) <= 360)) throw new Exception("位置：缩放 0.05–1，水平偏移 ±640，垂直偏移 ±360。");
   if (container <= 0 || image <= 0 || container == image) throw new Exception("容器和图片模板索引必须为不同的正整数。");
  }
  public static ImageProject Load(string path) {
   var js = new JavaScriptSerializer();
   var obj = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
   foreach (var k in obj.Keys) if (typeof(ImageProject).GetField(k) == null) throw new Exception("未知配置项 " + k);
   var p = js.ConvertToType<ImageProject>(obj);
   if (!String.IsNullOrEmpty(p.input)) p.input = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), p.input);
   p.Check(); return p;
  }
 }

 // 解码后的原图（BGRA，未缩放）
 public class Bitmap32 { public int W, H; public byte[] bgra; public bool alpha; }

 public class ImageJob {
  public ImageProject p;
  public Bitmap32 src;
  public byte[] fitImage, view;          // 拟合分辨率的输入（已抠像处理），704×396 的原图（界面预览与相似度用）
  public Shape[] items;
  public string script, keyUsed;
  public int bytes, shapes, threshold = -1;
  public double seconds;
  public CancellationToken cancel;
  public ImageJob(ImageProject proj, Bitmap32 image) { p = proj; src = image; }
  // 已经拟合好的一帧（动画模式的单帧试拟），threshold 为抠像阈值，-1 表示不透明。
  public ImageJob(ImageProject proj, Shape[] shapes, int keyThreshold, string key) { p = proj; items = shapes; threshold = keyThreshold; keyUsed = key; }

  public string ResolvedKey() { return p.key == "auto" ? (src.alpha ? "alpha" : "none") : p.key; }

  // 按构图把原图采样到 W×H，等比留边或居中裁切，双线性。返回 BGR 和每像素是否在图内且不透明。
  public static byte[] Frame(Bitmap32 s, int W, int H, bool crop, out byte[] opaque) {
   var dst = new byte[W * H * 3]; opaque = new byte[W * H];
   double scale = crop ? Math.Min(s.W / (double)W, s.H / (double)H) : Math.Max(s.W / (double)W, s.H / (double)H);
   for (int j = 0; j < H; j++) for (int i = 0; i < W; i++) {
     double u = (i - (W - 1) * .5) * scale + s.W * .5, v = (j - (H - 1) * .5) * scale + s.H * .5;
     int o = (j * W + i) * 3;
     if (u < 0 || v < 0 || u >= s.W || v >= s.H) continue;
     double x = Math.Max(0, u - .5), y = Math.Max(0, v - .5);
     int a = (int)x, b = (int)y, c = Math.Min(a + 1, s.W - 1), d = Math.Min(b + 1, s.H - 1);
     double f = x - a, g = y - b;
     int r0 = b * s.W, r1 = d * s.W;
     double al = 0;
     for (int k = 0; k < 4; k++) {
      double val = (s.bgra[(r0 + a) * 4 + k] * (1 - f) + s.bgra[(r0 + c) * 4 + k] * f) * (1 - g) + (s.bgra[(r1 + a) * 4 + k] * (1 - f) + s.bgra[(r1 + c) * 4 + k] * f) * g;
      if (k < 3) dst[o + k] = (byte)Math.Min(255, val + .5); else al = val;
     }
     opaque[j * W + i] = (byte)(s.alpha && al < 128 ? 0 : 1);
    }
   return dst;
  }

  Project FitProject() {
   string k = ResolvedKey();
   var fp = new Project { input = "@demo", name = "图片", mode = "trigger", cap = p.cap, width = p.width, framing = p.framing, quality = "fine", searchStrength = p.searchStrength, signals = false };
   if (k == "none") fp.blackKey = -1;
   else if (k == "alpha") { fp.blackKey = 6; fp.keyMode = "black"; }
   else { fp.blackKey = k == "black" ? p.threshold : Math.Min(p.threshold, 6); fp.keyMode = k; fp.keyColor = k == "white" ? 0xFFFFFF : k == "green" && p.keyColor == 0 ? 0x00B140 : p.keyColor; fp.keyTolerance = p.keyTolerance; }
   return fp;
  }

  // 准备两份图：拟合用（拟合分辨率），预览用（704×396）。透明 PNG：透明处变成纯黑，主体暗部提亮，再按黑底抠像。
  public void Prepare() {
   p.Check();
   string k = ResolvedKey(); keyUsed = k;
   byte[] opaque;
   view = Frame(src, 704, 396, p.framing == "crop", out opaque);
   var img = Frame(src, p.width, p.width * 9 / 16, p.framing == "crop", out opaque);
   if (k == "alpha") {
    for (int i = 0, o = 0; i < opaque.Length; i++, o += 3) {
     if (opaque[i] == 0) { img[o] = img[o + 1] = img[o + 2] = 0; continue; }
     if (Math.Max(img[o], Math.Max(img[o + 1], img[o + 2])) < 9) { img[o] = (byte)Math.Max(img[o], (byte)9); img[o + 1] = (byte)Math.Max(img[o + 1], (byte)9); img[o + 2] = (byte)Math.Max(img[o + 2], (byte)9); }
    }
   }
   fitImage = img;
  }

  public void Fit() {
   var timer = Stopwatch.StartNew();
   if (fitImage == null) Prepare();
   var fp = FitProject(); threshold = fp.blackKey;
   var job = new Job(fp) { cancel = cancel };
   items = job.FitStill(fitImage);
   cancel.ThrowIfCancellationRequested();
   seconds = timer.Elapsed.TotalSeconds;
  }

  public byte[] Preview() { return Job.Draw(items, threshold); }

  public void Encode() {
   int count;
   string data = Pack.Still(items, threshold, out count);
   shapes = count;
   string template;
   using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("image"))) template = r.ReadToEnd().Replace("\r", "");
   var xs = new Dictionary<string, string> {
    { "templates", "{container=" + p.container + ",image=" + p.image + "}" }, { "mode", p.mode },
    { "signals", "{show='" + p.Signal("显示") + "',hide='" + p.Signal("隐藏") + "'}" },
    { "area", Pack.F(p.areaX) + "," + Pack.F(p.areaY) + "," + Pack.F(p.areaScale) }, { "key", threshold >= 0 ? "true" : "false" }, { "data", data } };
   script = Regex.Replace(template, @"@@([a-z]+)@@", m => xs[m.Groups[1].Value]);
   bytes = Encoding.UTF8.GetByteCount(script);
  }

  public void Write(string target) {
   if (script == null) Encode();
   string folder = Export.Clean(target);
   string scratch = folder + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
   var ai = Path.Combine(scratch, "AI");
   var rows = new List<object>(); var table = new StringBuilder();
   Action<string, string, string> add = (name, args, meaning) => {
    rows.Add(new { direction = "服务器 → 客户端", name = name, args = new string[0], meaning = meaning });
    table.AppendLine("| 服务器 → 客户端 | " + name + " | 无 | " + meaning + " |");
   };
   if (p.mode == "signal") { add(p.Signal("显示"), "", "显示图片。图元还没建完时会在建完后显示。"); add(p.Signal("隐藏"), "", "隐藏图片，图元保留，再次显示不用重建。"); }
   bool keyed = threshold >= 0;
   var doc = new StringBuilder();
   doc.AppendLine("# " + p.name + " · 千星映像图片接入说明\n");
   doc.AppendLine("这个文件夹可以单独交给 AI。只包含接入信息，不含图片内容或本机路径。\n");
   doc.AppendLine("## 显示条件\n");
   doc.AppendLine("- 将上一级的 Image.lua 全文作为客户端脚本，挂在始终启用的全屏 UI 容器上。画布以 1280 × 720 为基准等比缩放。");
   doc.AppendLine("- 模板索引：容器 " + p.container + "，图片 " + p.image + "（基础形状）。共 " + shapes + " 个图元，每帧创建 240 个，约 " + Math.Max(1, (shapes + 239) / 240) + " 帧建完。");
   doc.AppendLine("- " + (keyed ? "背景透明（" + (keyUsed == "alpha" ? "图片自带透明通道" : keyUsed == "black" ? "黑底抠像" : keyUsed == "green" ? "绿幕" : keyUsed == "white" ? "白底" : "指定颜色") + "），只创建可见的图元，没有边框遮罩。" : "不透明图片。画布外有一圈 40 像素的窄边框遮住溢出的图元。"));
   if (p.areaScale != 1 || p.areaX != 0 || p.areaY != 0) doc.AppendLine("- 位置：中心偏移 (" + Pack.F(p.areaX) + ", " + Pack.F(p.areaY) + ")，缩放 " + Pack.F(p.areaScale) + "（按 1280×720 画布计）。");
   doc.AppendLine("- " + (p.mode == "show" ? "常显：脚本启动、图元建完后一直显示。" : "信号控制：默认隐藏，收到「" + p.Signal("显示") + "」显示、「" + p.Signal("隐藏") + "」隐藏。"));
   doc.AppendLine("\n## 节点接口\n");
   if (rows.Count == 0) doc.AppendLine("这张图不需要节点信号。");
   else doc.AppendLine("| 方向 | 信号名 | 参数顺序 | 行为 |\n|---|---|---|---|\n" + table + "\n服务器节点图中用「发送客户端脚本信号」，目标玩家接要看到图片的玩家。");
   doc.AppendLine("\n## 给协作 AI 的任务\n\n请先读取 manifest.json 和本文，结合我的现有工程列出节点接线和最小修改。不要猜测未提供的 API、触发源或实体路由。");
   var meta = new { schema = "miliastra-cinema-image/1", toolVersion = "1.4.1", script = "Image.lua", clip = p.name, mode = p.mode, shapes = shapes, fitWidth = p.width, framing = p.framing,
    key = keyUsed, transparent = keyed, scriptBytes = bytes, templates = new { p.container, p.image }, area = new { x = p.areaX, y = p.areaY, scale = p.areaScale }, signals = rows };
   Directory.CreateDirectory(ai);
   bool published = false;
   try {
    File.WriteAllText(Path.Combine(scratch, "Image.lua"), script, Export.utf);
    File.WriteAllText(Path.Combine(ai, "manifest.json"), Export.Json(meta), Export.utf);
    File.WriteAllText(Path.Combine(ai, "README_AI.md"), doc.ToString(), Export.utf);
    Directory.Move(scratch, folder); published = true;
   } finally { if (!published && Directory.Exists(scratch)) try { Directory.Delete(scratch, true); } catch { } }
  }
 }
}
