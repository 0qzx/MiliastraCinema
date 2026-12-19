using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

namespace Cinema {
 // 画面突变点（镜头切换）候选，供时间轴显示和事件打点参考。
 // 每 4 像素取样的灰度，相邻原片帧的平均绝对差；得分 = 差值 ÷（前后 8 帧中位数 + 1.5），
 // 大于 3、差值大于 6、且是前后 3 帧内最大的帧为候选。片段太长时只看中间 2400 帧。
 public static class Cuts {
  const int MaxFrames = 2400;
  public static string Key(Project p) { return p.input + "|" + p.start + "|" + p.end + "|" + p.framing; }
  public static List<double> Detect(Project p, CancellationToken cancel, Action<int> report) {
   var cuts = new List<double>();
   using (var video = new Movie(p.input)) {
    double src = p.input == "@demo" || !(video.info[3] > 0) ? 30 : video.info[3];
    double duration = p.Length(video.info[0]);
    int total = Math.Max(1, (int)Math.Floor(duration * src + 1e-6)), n = Math.Min(total, MaxFrames);
    double from = p.start + Math.Max(0, (total - n) / 2) / src;
    const int W = 704, H = 396;
    var img = new byte[Movie.Size];
    var gray = new short[2][]; var diffs = new List<double>();
    for (int k = 0; k < n; k++) {
     cancel.ThrowIfCancellationRequested();
     video.ReadInto(from + k / src, p.framing == "crop", img);
     var g = gray[k % 2] ?? (gray[k % 2] = new short[(H / 4) * (W / 4)]);
     for (int y = 0, q = 0; y < H; y += 4) for (int x = 0; x < W; x += 4) { int o = (y * W + x) * 3; g[q++] = (short)((img[o] + img[o + 1] + img[o + 2]) * 4 / 3); }
     if (k > 0) { var pg = gray[(k - 1) % 2]; long dsum = 0; for (int i = 0; i < g.Length; i++) dsum += Math.Abs(g[i] - pg[i]); diffs.Add(dsum / 4.0 / g.Length); }
     if (k % 50 == 0 && report != null) report(k * 100 / n);
    }
    for (int i = 0; i < diffs.Count; i++) {
     var win = diffs.Skip(Math.Max(0, i - 8)).Take(Math.Min(diffs.Count, i + 9) - Math.Max(0, i - 8)).OrderBy(v => v).ToList();
     double med = win.Count % 2 == 1 ? win[win.Count / 2] : (win[win.Count / 2 - 1] + win[win.Count / 2]) / 2;
     double d = diffs[i];
     bool peak = true;
     for (int j = Math.Max(0, i - 3); j <= Math.Min(diffs.Count - 1, i + 3); j++) if (diffs[j] > d) peak = false;
     if (d / (med + 1.5) > 3 && d > 6 && peak) cuts.Add(from + (i + 1) / src);
    }
   }
   return cuts;
  }
 }
}
