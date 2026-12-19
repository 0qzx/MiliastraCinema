using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Cinema {
 // 音频拟合：把 MIDI 的每个旋律音换成某首官方背景音乐里音高最接近的一小段，用播放速度补足音高差；
 // 鼓轨换成资料库里的短音效。切片库由 research/audiofit/analyze.py 从背景音乐录音生成。
 public class Note { public double t, dur; public int key, vel, ch; }
 public class Slice { public int bgm; public double start, len, midi, score, loud, bright; }
 public class Fitted { public double t; public int bgm, vol; public double start, end, speed, error; public bool folded, sustain; }
 public class Hit { public double t; public int a, b, vol; }
 public class SoundLibrary {
  public int version = 1;
  public Slice[] slices = new Slice[0];
  public Dictionary<string, int[]> drums = new Dictionary<string, int[]>();
  public static string DefaultPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audio_library.json"); } }
  public static SoundLibrary Load(string path) {
   if (path == null) path = DefaultPath;
   if (!File.Exists(path)) return Fallback();
   var js = new JavaScriptSerializer { MaxJsonLength = 64 << 20 };
   var lib = js.Deserialize<SoundLibrary>(File.ReadAllText(path));
   if (lib.slices == null) lib.slices = new Slice[0];
   if (lib.drums == null || lib.drums.Count == 0) lib.drums = Fallback().drums;
   return lib;
  }
  // 没有切片库时的默认鼓组。底鼓、军鼓、踩镲、边击与社区作品实测使用的一致，其余按频谱特征挑选。
  public static SoundLibrary Fallback() {
   var lib = new SoundLibrary();
   lib.drums["kick"] = new[] { 30068 };
   lib.drums["snare"] = new[] { 40028 };
   lib.drums["hat"] = new[] { 50893 };
   lib.drums["open"] = new[] { 50416 };
   lib.drums["tom"] = new[] { 50900, 50901 };
   lib.drums["rim"] = new[] { 50888 };
   return lib;
  }
 }

 public static class AudioFit {
  // ---------- MIDI ----------
  static int Number(BinaryReader br, int n) { int v = 0; while (n-- > 0) v = (v << 8) | br.ReadByte(); return v; }
  static int Var(BinaryReader br) { int x = 0; for (int j = 0; j < 4; j++) { int b = br.ReadByte(); x = x * 128 + (b & 127); if (b < 128) return x; } throw new Exception("MIDI 变长数据异常。"); }
  class Raw { public long tick; public int tempo, key, vel, ch; public bool on, off; }

  public static List<Note> ReadMidi(string path) {
   if (new FileInfo(path).Length > 4000000) throw new Exception("字幕或乐谱文件过大。");
   var events = new List<Raw>(); int division;
   using (var b = new BinaryReader(File.OpenRead(path))) {
    if (Number(b, 4) != 0x4d546864 || Number(b, 4) != 6 || Number(b, 2) > 1) throw new Exception("请选择标准 MIDI 格式 0 或 1。");
    int n = Number(b, 2); division = Number(b, 2);
    if (division < 1 || division > 32767) throw new Exception("仅支持 PPQ 格式 MIDI。");
    for (int i = 0; i < n; i++) {
     if (Number(b, 4) != 0x4d54726b) throw new Exception("MIDI 轨道无效。");
     int size = Number(b, 4); long end = b.BaseStream.Position + size, tick = 0;
     if (size < 0 || end > b.BaseStream.Length) throw new Exception("MIDI 轨道长度异常。");
     int status = 0;
     while (b.BaseStream.Position < end) {
      tick += Var(b); int k = b.ReadByte();
      if (k >= 128) status = k; else b.BaseStream.Position--;
      if (status == 255) {
       int tag = b.ReadByte(), count = Var(b);
       if (tag == 81 && count == 3) events.Add(new Raw { tick = tick, tempo = Number(b, 3) }); else b.BaseStream.Position += count;
       status = 0;
      } else if (status == 240 || status == 247) { int count = Var(b); b.BaseStream.Position += count; status = 0; }
      else {
       if (status < 128 || status > 239) throw new Exception("MIDI 状态异常。");
       int key = b.ReadByte(), type = status >> 4;
       if (type == 12 || type == 13) continue;
       int vel = b.ReadByte();
       if (type == 9 && vel > 0) events.Add(new Raw { tick = tick, key = key, vel = vel, ch = status & 15, on = true });
       else if (type == 8 || (type == 9 && vel == 0)) events.Add(new Raw { tick = tick, key = key, ch = status & 15, off = true });
      }
     }
     if (b.BaseStream.Position != end) throw new Exception("MIDI 数据越界。");
    }
   }
   // 按 tick 排序后换算成秒；同一 tick 先处理速度变化和音符关，再处理音符开
   var ordered = events.Select((e, i) => new { e, i }).OrderBy(x => x.e.tick).ThenBy(x => x.e.tempo > 0 ? 0 : x.e.off ? 1 : 2).ThenBy(x => x.i).Select(x => x.e).ToList();
   var notes = new List<Note>(); var open = new Dictionary<int, List<Note>>();
   long last = 0; double time = 0; int tempo = 500000;
   foreach (var e in ordered) {
    time += (e.tick - last) * (double)tempo / 1000000 / division; last = e.tick;
    if (e.tempo > 0) { tempo = e.tempo; continue; }
    int id = e.ch * 128 + e.key;
    if (e.on) {
     if (e.key <= 0 || e.key > 127) continue;
     var nt = new Note { t = time, key = e.key, vel = e.vel, ch = e.ch, dur = -1 };
     notes.Add(nt);
     List<Note> list; if (!open.TryGetValue(id, out list)) open[id] = list = new List<Note>();
     list.Add(nt);
    } else {
     List<Note> list;
     if (open.TryGetValue(id, out list) && list.Count > 0) { list[0].dur = time - list[0].t; list.RemoveAt(0); }
    }
   }
   foreach (var nt in notes) if (nt.dur <= 0) nt.dur = nt.ch == 9 ? .1 : .5;
   return notes;
  }

  // ---------- 旋律 ----------
  public const double MinGap = .18, MinSpeed = .5, MaxSpeed = 2;
  // 音色连贯和续音的参数（1.2）。SwitchCost：相邻音换背景音乐的代价；ShortWeight：切片不够长的扣分；
  // Sustain：长音用同一切片重复触发撑满，间隔不短于 SustainStep，音量每次乘 SustainDecay，不低于原音量的 SustainFloor。
  public static double SwitchCost = 1.2, ShortWeight = 3, SustainStep = .27, SustainDecay = .85, SustainFloor = .5;
  public static bool Sustain = true, AutoOctave = true;
  // 自动八度：比较原调、降一个八度、升一个八度的拟合代价，明显更好（低 10% 以上）才整体移调。结果记在 LastShift。
  [ThreadStatic] public static int LastShift;
  static double OctaveCost(List<Note> melody, SoundLibrary lib, int shift, double best) {
   double total = 0;
   for (int i = 0; i < melody.Count; i++) {
    double next = i + 1 < melody.Count ? melody[i + 1].t : melody[i].t + melody[i].dur;
    double want = Math.Max(.08, Math.Min(melody[i].dur, next - melody[i].t)), m = 99;
    foreach (var s in lib.slices) {
     double speed = Math.Pow(2, (melody[i].key + shift - s.midi) / 12.0);
     if (speed < MinSpeed || speed > MaxSpeed) continue;
     double need = want * speed, shortfall = s.len >= need ? 0 : (need - s.len) / need;
     m = Math.Min(m, 4 * Math.Pow(Log2(speed), 2) + 3.0 * (1 - s.score / best) + ShortWeight * shortfall);
    }
    total += m;
   }
   return total;
  }

  // 与原来的规则一致：每个起音取最高音，距上一个保留音不足 0.18 秒的丢弃。
  public static List<Note> Melody(List<Note> all, double duration) {
   var res = new List<Note>(); double prev = -1;
   foreach (var g in all.Where(n => n.ch != 9).GroupBy(n => Math.Round(n.t * 1000)).OrderBy(g => g.Key)) {
    var w = g.OrderByDescending(n => n.key).First();
    if (w.t >= duration) break;
    if (prev >= 0 && w.t < prev + MinGap - 1e-6) continue;
    prev = w.t; res.Add(w);
   }
   return res;
  }

  class Cand { public Slice s; public double speed, local; public int key; public bool folded; }

  static double Log2(double v) { return Math.Log(v) / Math.Log(2); }

  public static List<Fitted> FitMelody(List<Note> melody, SoundLibrary lib, double duration) {
   var res = new List<Fitted>();
   if (melody.Count == 0 || lib.slices.Length == 0) return res;
   double best = lib.slices.Max(s => s.score);
   if (!(best > 0)) best = 1;
   int K = 24;
   LastShift = 0;
   if (AutoOctave) {
    double c0 = OctaveCost(melody, lib, 0, best), low = c0;
    foreach (int sh in new[] { -12, 12 }) { double c = OctaveCost(melody, lib, sh, best); if (c < low && c < c0 * .9) { low = c; LastShift = sh; } }
    if (LastShift != 0) melody = melody.Select(m => new Note { t = m.t, dur = m.dur, key = m.key + LastShift, vel = m.vel, ch = m.ch }).ToList();
   }
   var cands = new List<List<Cand>>();
   for (int i = 0; i < melody.Count; i++) {
    var nt = melody[i];
    double next = i + 1 < melody.Count ? melody[i + 1].t : Math.Min(duration, nt.t + nt.dur);
    double want = Math.Max(.08, Math.Min(nt.dur, next - nt.t));
    var list = new List<Cand>();
    // 找不到能用的切片时才折返八度，并记下来
    for (int fold = 0; fold <= 2 && list.Count == 0; fold++) {
     foreach (int shift in fold == 0 ? new[] { 0 } : new[] { 12 * fold, -12 * fold }) {
      int key = nt.key + shift;
      foreach (var s in lib.slices) {
       double speed = Math.Pow(2, (key - s.midi) / 12.0);
       if (speed < MinSpeed || speed > MaxSpeed) continue;
       double need = want * speed;
       double shortfall = s.len >= need ? 0 : (need - s.len) / need;
       double local = 4 * Math.Pow(Log2(speed), 2) + 3.0 * (1 - s.score / best) + ShortWeight * shortfall;
       list.Add(new Cand { s = s, speed = speed, local = local, key = key, folded = shift != 0 });
      }
     }
    }
    list = list.OrderBy(c => c.local).Take(K).ToList();
    if (list.Count == 0) throw new Exception("切片库里没有能覆盖第 " + (i + 1) + " 个音的音色。");
    cands.Add(list);
   }
   // Viterbi：换歌或音色明暗差太多要付代价，让相邻音尽量来自同一种乐器
   int n = cands.Count;
   var cost = new double[n][]; var from = new int[n][];
   cost[0] = cands[0].Select(c => c.local).ToArray(); from[0] = new int[cands[0].Count];
   for (int i = 1; i < n; i++) {
    double gap = melody[i].t - melody[i - 1].t;
    double w = gap > 1.0 ? .1 : 1; // 隔得远就不在乎换音色
    cost[i] = new double[cands[i].Count]; from[i] = new int[cands[i].Count];
    for (int j = 0; j < cands[i].Count; j++) {
     double bestc = double.MaxValue; int arg = 0; var c = cands[i][j];
     for (int k = 0; k < cands[i - 1].Count; k++) {
      var p = cands[i - 1][k];
      double t = 0;
      if (p.s.bgm != c.s.bgm) t += SwitchCost;
      double br = Math.Abs(Log2((c.s.bright + 1) / (p.s.bright + 1)));
      t += .3 * Math.Min(1, br);
      if (p.s == c.s && melody[i].key != melody[i - 1].key) t -= .05;
      double v = cost[i - 1][k] + w * t;
      if (v < bestc) { bestc = v; arg = k; }
     }
     cost[i][j] = bestc + c.local; from[i][j] = arg;
    }
   }
   var pick = new int[n];
   pick[n - 1] = Array.IndexOf(cost[n - 1], cost[n - 1].Min());
   for (int i = n - 1; i > 0; i--) pick[i - 1] = from[i][pick[i]];
   for (int i = 0; i < n; i++) {
    var nt = melody[i]; var c = cands[i][pick[i]];
    double next = i + 1 < n ? melody[i + 1].t : Math.Min(duration, nt.t + nt.dur);
    double want = Math.Max(.08, Math.Min(nt.dur, next - nt.t));
    double len = Math.Min(c.s.len, want * c.speed);
    // 响度补偿：切片越响，音量给得越小
    double gain = Math.Pow(10, (-14 - c.s.loud) / 20); gain = Math.Max(.6, Math.Min(1.6, gain));
    int vol = (int)Math.Round(Math.Max(20, Math.Min(96, nt.vel * 3 / 4)) * gain);
    res.Add(new Fitted { t = nt.t, bgm = c.s.bgm, start = c.s.start, end = c.s.start + len, speed = c.speed, vol = Math.Max(10, Math.Min(100, vol)), folded = c.folded,
     error = 0 });
    // 续音：切片实际只响 len/speed 秒，比这个音短得多时用同一切片重复触发，免得长音只响一下就没声
    double real = len / c.speed, until = nt.t + want - MinGap * .5;
    if (Sustain && want - real > .12) {
     double step = Math.Max(MinGap, Math.Max(SustainStep, real)), g = 1;
     for (double at = nt.t + step; at + MinGap <= nt.t + want + 1e-6 && at < until + 1e-6; at += step) {
      g = Math.Max(SustainFloor, g * SustainDecay);
      res.Add(new Fitted { t = at, bgm = c.s.bgm, start = c.s.start, end = c.s.start + len, speed = c.speed, vol = Math.Max(10, Math.Min(100, (int)Math.Round(vol * g))), folded = c.folded, sustain = true });
     }
    }
   }
   return res;
  }

  // ---------- 鼓 ----------
  static string Role(int key) {
   switch (key) {
    case 35: case 36: return "kick";
    case 38: case 39: case 40: return "snare";
    case 37: case 56: case 75: case 76: case 77: return "rim";
    case 42: case 44: case 51: case 53: case 59: case 54: case 70: case 69: return "hat";
    case 46: case 49: case 52: case 55: case 57: return "open";
    case 41: case 43: case 45: case 47: case 48: case 50: return "tom";
    default: return null;
   }
  }
  static readonly string[] Priority = { "kick", "snare", "open", "tom", "rim", "hat" };

  // 同一时刻最多发两个音效；两次发送至少隔 60 毫秒，挤不下的按优先级丢掉
  public static List<Hit> Drums(List<Note> all, SoundLibrary lib, double duration, out int dropped) {
   var res = new List<Hit>(); dropped = 0; double prev = -1;
   var groups = all.Where(n => n.ch == 9 && n.t < duration - .01 && Role(n.key) != null).GroupBy(n => Math.Round(n.t * 100)).OrderBy(g => g.Key);
   foreach (var g in groups) {
    var parts = g.Select(n => new { n, r = Role(n.key) }).Where(x => lib.drums.ContainsKey(x.r) && lib.drums[x.r].Length > 0)
     .OrderBy(x => Array.IndexOf(Priority, x.r)).ThenByDescending(x => x.n.vel).ToList();
    if (parts.Count == 0) continue;
    double t = g.Min(n => n.t);
    if (prev >= 0 && t < prev + .06 - 1e-6) { dropped += parts.Count; continue; }
    var ids = new List<int>();
    foreach (var x in parts) {
     var pool = lib.drums[x.r];
     int id = x.r == "tom" && pool.Length > 1 ? pool[x.n.key >= 47 ? 1 : 0] : pool[0];
     if (!ids.Contains(id)) ids.Add(id);
    }
    dropped += Math.Max(0, parts.Count - 2);
    int vol = (int)Math.Round(Math.Max(20, Math.Min(100, parts.Max(x => x.n.vel) * 100 / 127.0)));
    res.Add(new Hit { t = t, a = ids[0], b = ids.Count > 1 ? ids[1] : 0, vol = vol });
    prev = t;
   }
   return res;
  }
 }
}
