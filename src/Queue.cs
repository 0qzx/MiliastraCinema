using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Cinema {
 // 批量队列：顺序导出多个片段到同一个父目录，失败的记下原因继续下一项。
 public class QueueWindow {
  readonly Window owner;
  readonly Func<Project> current;
  readonly Prefs prefs;
  readonly Action savePrefs;
  Window w;
  ListBox list;
  TextBlock total, status;
  Button run, cancel, cancelAll;
  readonly List<Project> items = new List<Project>();
  readonly Dictionary<Project, string> states = new Dictionary<Project, string>();
  CancellationTokenSource all, one;
  public bool Running { get { return all != null; } }

  public QueueWindow(Window owner, Func<Project> current, Prefs prefs, Action savePrefs) {
   this.owner = owner; this.current = current; this.prefs = prefs; this.savePrefs = savePrefs;
  }

  Button Btn(string text, Action a, string tip) {
   var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 4, 10, 4), ToolTip = tip };
   b.Click += (s, e) => { try { a(); } catch (Exception ex) { MessageBox.Show(w, Desktop.Friendly(ex), "千星映像", MessageBoxButton.OK, MessageBoxImage.Warning); } };
   return b;
  }

  public void Show() {
   if (w != null) { w.Activate(); return; }
   w = new Window { Title = "批量队列", Width = 620, Height = 440, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Resources = owner.Resources, Background = owner.Background, Foreground = owner.Foreground, FontFamily = owner.FontFamily, FontSize = owner.FontSize };
   var root = new DockPanel { Margin = new Thickness(14) };
   var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
   top.Children.Add(Btn("加入当前项目", AddCurrent, "把当前设置原样放进队列"));
   top.Children.Add(Btn("批量添加视频", AddVideos, "多选视频，共用当前参数，片段名按文件名自动生成"));
   top.Children.Add(Btn("移除", Remove, "移除选中的项"));
   top.Children.Add(Btn("打开队列", LoadQueue, "读取保存过的队列文件"));
   top.Children.Add(Btn("保存队列", SaveQueue, "保存为项目数组 JSON，也可以用 CinemaCLI batch 运行"));
   DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
   var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
   run = Btn("开始", Run, "选择父目录，按顺序导出");
   run.Style = (Style)owner.TryFindResource("primary") ?? run.Style;
   cancel = Btn("取消当前", () => { if (one != null) one.Cancel(); }, "只停当前这一项，继续下一项");
   cancelAll = Btn("全部取消", () => { if (all != null) all.Cancel(); if (one != null) one.Cancel(); }, "停止整个队列");
   cancel.Visibility = cancelAll.Visibility = Visibility.Collapsed;
   var right = new StackPanel { Orientation = Orientation.Horizontal };
   right.Children.Add(cancel); right.Children.Add(cancelAll); right.Children.Add(run);
   DockPanel.SetDock(right, Dock.Right); bottom.Children.Add(right);
   var info = new StackPanel();
   total = new TextBlock { TextWrapping = TextWrapping.Wrap };
   status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .75, Margin = new Thickness(0, 3, 0, 0) };
   info.Children.Add(total); info.Children.Add(status);
   bottom.Children.Add(info);
   DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
   list = new ListBox { SelectionMode = SelectionMode.Extended };
   root.Children.Add(list);
   w.Content = root;
   w.Closing += (s, e) => { if (Running) { e.Cancel = true; status.Text = "队列还在运行，请先全部取消。"; } };
   w.Closed += (s, e) => { w = null; };
   Refresh();
   w.Show();
  }

  void Refresh() {
   if (w == null) return;
   list.Items.Clear();
   foreach (var p in items) {
    string st; states.TryGetValue(p, out st);
    list.Items.Add(p.name + "   ·   " + p.mode + "   ·   " + (p.input == "@demo" ? "内置演示" : Path.GetFileName(p.input)) + "   ·   " + p.budgetMB.ToString("0.##") + " MB" + (st != null ? "   ·   " + st : ""));
   }
   double sum = items.Sum(p => p.budgetMB);
   total.Text = items.Count == 0 ? "队列为空。" : items.Count + " 个片段，预算合计 " + sum.ToString("0.##") + " MB" +
    (sum > Batch.Reserve ? "，超过 " + Batch.Reserve + " MB 预留线：同一关卡的存档上限是 20 MB，请为其他内容留出空间。" : "");
   run.IsEnabled = items.Count > 0 && !Running;
  }

  static Project Clone(Project p) {
   var js = new JavaScriptSerializer();
   return js.Deserialize<Project>(js.Serialize(p));
  }
  HashSet<string> Names() { return new HashSet<string>(items.Select(x => x.name)); }

  void AddCurrent() {
   var p = Clone(current());
   if (Names().Contains(p.name)) p.name = Batch.AutoName(p.name, Names());
   items.Add(p); Refresh();
  }

  void AddVideos() {
   var d = new OpenFileDialog { Multiselect = true, Filter = "视频文件|*.mp4;*.mov;*.m4v;*.m4s;*.wmv;*.avi;*.mkv;*.webm|所有文件|*.*" };
   if (d.ShowDialog(w) != true) return;
   var baseP = current();
   var used = Names();
   foreach (var f in d.FileNames) {
    var p = Clone(baseP);
    p.input = f; p.start = 0; p.end = 0;
    p.events = new Cue[0]; p.srt = ""; p.midi = "";   // 字幕、乐谱、时间点属于当前片段，不带过去
    p.name = Batch.AutoName(f, used);
    items.Add(p);
   }
   Refresh();
  }

  void Remove() {
   if (Running) return;
   var idx = list.SelectedItems.Cast<object>().Select(o => list.Items.IndexOf(o)).OrderByDescending(i => i).ToList();
   foreach (int i in idx) items.RemoveAt(i);
   Refresh();
  }

  void SaveQueue() {
   var d = new SaveFileDialog { FileName = "队列.json", Filter = "千星映像队列|*.json" };
   if (d.ShowDialog(w) == true) { File.WriteAllText(d.FileName, Export.Json(items), Export.utf); status.Text = "队列已保存，包含本机素材路径。"; }
  }

  void LoadQueue() {
   var d = new OpenFileDialog { Filter = "千星映像队列|*.json" };
   if (d.ShowDialog(w) != true) return;
   var loaded = Project.LoadMany(d.FileName);
   var used = Names();
   foreach (var p in loaded) { if (used.Contains(p.name)) p.name = Batch.AutoName(p.name, used); else used.Add(p.name); items.Add(p); }
   Refresh();
  }

  async void Run() {
   var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择保存位置，队列会在里面新建一个目录。", ShowNewFolderButton = true };
   if (!String.IsNullOrEmpty(prefs.exportDir) && Directory.Exists(prefs.exportDir)) dlg.SelectedPath = prefs.exportDir;
   if (dlg.ShowDialog(new Owner { Handle = new WindowInteropHelper(w).Handle }) != System.Windows.Forms.DialogResult.OK) return;
   prefs.exportDir = dlg.SelectedPath; savePrefs();
   string parent = Path.Combine(dlg.SelectedPath, "队列_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
   var snapshot = items.ToList();
   states.Clear();
   all = new CancellationTokenSource();
   run.IsEnabled = false; cancel.Visibility = cancelAll.Visibility = Visibility.Visible;
   try {
    var res = await Task.Run(() => Batch.Run(snapshot, parent,
     (i, pct, s) => w.Dispatcher.BeginInvoke(new Action(() => {
      if (i < snapshot.Count) { states[snapshot[i]] = pct >= 100 ? Word(s) : pct + "%"; Refresh(); status.Text = "第 " + (i + 1) + " / " + snapshot.Count + " 项：" + s; }
     })),
     all.Token,
     () => { one = CancellationTokenSource.CreateLinkedTokenSource(all.Token); return one.Token; }));
    for (int i = 0; i < res.Count; i++) states[snapshot[i]] = Word(res[i].status) + (res[i].error != null ? "：" + res[i].error : "");
    int ok = res.Count(r => r.status == "ok");
    status.Text = "完成 " + ok + " / " + res.Count + " 项，输出在 " + parent + "。汇总见 queue.json。";
   } catch (Exception e) {
    status.Text = "队列未能开始：" + Desktop.Friendly(e);
   } finally {
    all = null; one = null;
    cancel.Visibility = cancelAll.Visibility = Visibility.Collapsed;
    Refresh();
   }
  }
  static string Word(string s) { return s == "ok" ? "完成" : s == "failed" ? "失败" : s == "cancelled" ? "已取消" : s; }
 }
}
