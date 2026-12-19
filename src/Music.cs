using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Cinema {
 // 音乐模式：MIDI → 只放音乐的客户端脚本。音色、鼓点和信号与动画里的音乐完全一致，只是不创建画面。
 public class MusicProject {
  public int schema = 1;
  public string name = "配乐", midi = "", voice = "auto", mode = "auto";   // voice: auto / fit / classic；mode: auto / trigger / loop
  public bool drums = false;
  public int container = 1073741849;
  public string Signal(string s) { return name + s; }
  public void Check() {
   if (schema != 1 || !Regex.IsMatch(name ?? "", @"\A[\u4e00-\u9fffA-Za-z0-9_]{1,16}\z")) throw new Exception("请用 1–16 个中文、字母、数字或下划线命名。");
   if (String.IsNullOrEmpty(midi)) throw new Exception("请先选择 MIDI 乐谱。");
   if (!File.Exists(midi)) throw new Exception("找不到乐谱文件：" + midi);
   if (!new[] { "auto", "fit", "classic" }.Contains(voice ?? "")) throw new Exception("音色应为 auto、fit 或 classic。");
   if (!new[] { "auto", "trigger", "loop" }.Contains(mode ?? "")) throw new Exception("播放方式应为 auto、trigger 或 loop。");
   if (container <= 0) throw new Exception("容器模板索引必须为正整数。");
  }
  public static MusicProject Load(string path) {
   var js = new JavaScriptSerializer();
   var obj = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
   foreach (var k in obj.Keys) if (typeof(MusicProject).GetField(k) == null) throw new Exception("未知配置项 " + k);
   var p = js.ConvertToType<MusicProject>(obj);
   if (!String.IsNullOrEmpty(p.midi)) p.midi = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), p.midi);
   p.Check(); return p;
  }
 }

 public class MusicJob {
  public MusicProject p;
  public string script, kind;
  public double duration;
  public int bytes, notes, drumHits, drumDropped, folded, voices;
  public List<Note> melody = new List<Note>(), drumNotes = new List<Note>();   // 预览用
  public MusicJob(MusicProject proj) { p = proj; }

  public void Build() {
   p.Check();
   var all = AudioFit.ReadMidi(p.midi);
   if (all.Count == 0) throw new Exception("乐谱里没有音符。");
   duration = Math.Ceiling((all.Max(n => n.t + n.dur) + .3) * 100) / 100;
   melody = AudioFit.Melody(all, duration);
   drumNotes = all.Where(n => n.ch == 9).ToList();
   var j = new Job(new Project { input = "@demo", name = p.name, mode = "trigger", midi = p.midi, music = p.voice, drums = p.drums, lead = 0, signals = true });
   j.duration = duration;
   string score = Tracks.Midi(j);
   notes = j.notes; kind = j.musicKind; folded = j.folded; voices = j.voices; drumHits = j.drumHits; drumDropped = j.drumDropped;
   string template;
   using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("music"))) template = r.ReadToEnd().Replace("\r", "");
   var xs = new Dictionary<string, string> {
    { "container", p.container.ToString() }, { "mode", p.mode },
    { "signals", "{play='" + p.Signal("播放") + "',stop='" + p.Signal("停止") + "',finish='" + p.Signal("结束") + "',music='音乐旋律'}" },
    { "duration", Pack.F(duration) }, { "score", score }, { "fit", j.fitData ?? "" } };
   script = Regex.Replace(template, @"@@([a-z]+)@@", m => xs[m.Groups[1].Value]);
   bytes = Encoding.UTF8.GetByteCount(script);
  }

  public void Write(string target) {
   string folder = Export.Clean(target);
   string scratch = folder + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
   var ai = Path.Combine(scratch, "AI");
   var rows = new List<object>(); var table = new StringBuilder();
   Action<string, string, string, string> add = (dir, name, args, meaning) => {
    rows.Add(new { direction = dir, name = name, args = args == "" ? new string[0] : args.Split(','), meaning = meaning });
    table.AppendLine("| " + dir + " | " + name + " | " + (args == "" ? "无" : args) + " | " + meaning + " |");
   };
   string sc = "服务器 → 客户端", cs = "客户端 → 服务器";
   if (p.mode == "trigger") {
    add(sc, p.Signal("播放"), "", "从头开始播放；正在播放时也会从头开始。");
    add(sc, p.Signal("停止"), "", "停止发送后续的音，已经在响的音不撤回。");
   }
   add(cs, "音乐旋律", "背景音乐索引:int,开始时间:float,结束时间:float,音量:int,播放速度:float", "按此顺序连接「设置玩家背景音乐」。");
   if (drumHits > 0) add(cs, "音乐鼓点", "音效1:int,音效2:int,音量:int", "用两个「玩家播放单次2D音效」播放，音效2 为 0 时跳过。");
   if (p.mode != "loop") add(cs, p.Signal("结束"), "轮次:int", "最后一个音发出后发送，轮次从 1 开始。不需要可以不创建。");
   var doc = new StringBuilder();
   doc.AppendLine("# " + p.name + " · 千星映像音乐接入说明\n");
   doc.AppendLine("这个文件夹可以单独交给 AI。只包含接入信息，不含乐谱内容或本机路径。\n");
   doc.AppendLine("## 播放条件\n");
   doc.AppendLine("- 将上一级的 Music.lua 全文作为客户端脚本，挂在始终启用的 UI 容器上。脚本不创建画面，只用容器模板 " + p.container + " 建一个看不见的计时控件。");
   doc.AppendLine("- " + Pack.F(duration) + " 秒，" + notes + " 个旋律音" + (kind == "fit" ? "，多音色拟合（取自 " + voices + " 首官方背景音乐" + (folded > 0 ? "，" + folded + " 个音超出音域折返了八度" : "") + "）" : "，经典单音色（10127）") + (drumHits > 0 ? "，鼓点 " + drumHits + " 次" : "") + "。");
   doc.AppendLine("- " + (p.mode == "auto" ? "自动播放：脚本启动后播放一次。" : p.mode == "loop" ? "循环播放：脚本启动后一直循环。" : "信号播放：收到「" + p.Signal("播放") + "」才播放。"));
   doc.AppendLine("- 每个音替换当前背景音乐，所以一次只有一个声部。单人关卡将目标实体接玩家自身，循环与渐入渐出都关闭。多人需要自行确认来源和路由。不要让动画脚本和音乐脚本同时放音乐。");
   doc.AppendLine("\n## 节点接口\n");
   doc.AppendLine("| 方向 | 信号名 | 参数顺序 | 行为 |\n|---|---|---|---|\n" + table);
   if (drumHits > 0) doc.AppendLine("鼓点接法：服务端监听「音乐鼓点」，接两个「玩家播放单次2D音效」节点，目标实体接玩家自身，音效资产索引分别接音效1、音效2，音量接第三个参数，播放速度填 1。音效和背景音乐的延迟、音量通道不同，需要实机试听。\n");
   doc.AppendLine("## 给协作 AI 的任务\n\n请先读取 manifest.json 和本文，结合我的现有工程列出节点接线和最小修改。不要猜测未提供的 API、触发源或实体路由。");
   var meta = new { schema = "miliastra-cinema-music/1", toolVersion = "1.4.1", script = "Music.lua", clip = p.name, mode = p.mode, durationSeconds = duration,
    voice = kind, notes = notes, voices = voices, folded = folded, drumHits = drumHits, scriptBytes = bytes, container = p.container, signals = rows };
   Directory.CreateDirectory(ai);
   bool published = false;
   try {
    File.WriteAllText(Path.Combine(scratch, "Music.lua"), script, Export.utf);
    File.WriteAllText(Path.Combine(ai, "manifest.json"), Export.Json(meta), Export.utf);
    File.WriteAllText(Path.Combine(ai, "README_AI.md"), doc.ToString(), Export.utf);
    Directory.Move(scratch, folder); published = true;
   } finally { if (!published && Directory.Exists(scratch)) try { Directory.Delete(scratch, true); } catch { } }
  }
 }
}
