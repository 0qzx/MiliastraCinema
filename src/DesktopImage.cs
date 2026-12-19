using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cinema {
 // 图片模式：一张图拟合成图元，导出只显示这张图的 Image.lua。拖入图片时自动切到这一页。
 public partial class Desktop {
  bool imageView, imageOriginal = true;
  ImageJob imageJob;
  bool imageStale = true;
  Bitmap32 imageSrc;
  string imagePath;
  static readonly string[] imageKeys = { "auto", "none", "alpha", "black", "green", "white" };

  void SetupImage() {
   On("ModeImage", () => SwitchMode(2));
   On("PickImage", () => {
    var f = Choose("图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|所有文件|*.*");
    if (f != null) LoadImage(f);
   });
   On("ImageOriginal", () => ShowImage(true));
   On("ImageResult", () => ShowImage(false));
   Set("ImageName", "图片"); Set("ImageCap", 1500); Set("ImageThreshold", 18);
   C<ComboBox>("ImageMode").SelectedIndex = 0; C<ComboBox>("ImageFraming").SelectedIndex = 0;
   C<ComboBox>("ImageWidth").SelectedIndex = Array.IndexOf(Project.Widths, 1280);
   C<ComboBox>("ImageKey").SelectedIndex = 0;
   foreach (string k in new[] { "ImageName", "ImageCap", "ImageThreshold" }) Box(k).TextChanged += (s, e) => ImageChanged();
   foreach (string k in new[] { "ImageMode", "ImageWidth", "ImageKey" }) C<ComboBox>(k).SelectionChanged += (s, e) => ImageChanged();
   C<ComboBox>("ImageFraming").SelectionChanged += (s, e) => { ImageChanged(); if (imageSrc != null) ShowImage(true); };
  }

  void LoadImage(string f) {
   var src = ImageFile.Load(f);
   imageSrc = src; imagePath = f; imageJob = null; imageStale = true;
   Set("ImagePath", f);
   Label("ImageFile", System.IO.Path.GetFileName(f));
   Label("ImageMeta", src.W + " × " + src.H + (src.alpha ? "   ·   带透明通道" : ""));
   C<TextBlock>("ImageEmpty").Visibility = Visibility.Collapsed;
   C<Button>("ImageResult").IsEnabled = false;
   Label("ImageInfo", "");
   ShowImage(true); UpdateActions();
   Status("已载入图片。设置好参数后点「开始拟合」，满意了再「导出到…」。");
  }

  ImageProject ReadImage() {
   if (imageSrc == null) throw new Exception("请先选择或拖入一张图片。");
   int cap, threshold, container, image;
   if (!Int32.TryParse(Get("ImageCap"), out cap)) throw new Exception("图元数请填整数。");
   if (!Int32.TryParse(Get("ImageThreshold"), out threshold)) threshold = 18;
   if (!Int32.TryParse(Get("ContainerId"), out container)) container = prefs.container > 0 ? prefs.container : 1073741849;
   if (!Int32.TryParse(Get("ImageId"), out image)) image = prefs.image > 0 ? prefs.image : 1073741847;
   var p = new ImageProject { input = imagePath, name = Get("ImageName"), mode = Index("ImageMode") == 1 ? "signal" : "show",
    framing = Index("ImageFraming") == 1 ? "crop" : "fit", cap = cap, width = Project.Widths[Math.Max(0, Index("ImageWidth"))],
    key = imageKeys[Math.Max(0, Index("ImageKey"))], threshold = threshold, container = container, image = image };
   p.Check(); return p;
  }

  void ImageChanged() {
   if (imageJob != null && !imageStale) { imageStale = true; Label("ImageInfo", "参数已改动，需要重新拟合。"); }
   if (imageView) UpdateActions();
  }

  // 原图 / 拟合 两个视图，都按 704×396 显示
  void ShowImage(bool original) {
   if (imageSrc == null) return;
   if (!original && (imageJob == null || imageJob.items == null)) original = true;
   imageOriginal = original;
   C<Button>("ImageOriginal").Tag = original ? "on" : null; C<Button>("ImageResult").Tag = original ? null : "on";
   byte[] px;
   if (original) { byte[] opaque; px = ImageJob.Frame(imageSrc, 704, 396, Index("ImageFraming") == 1, out opaque); }
   else px = imageJob.Preview();
   C<Image>("ImagePicture").Source = BitmapSource.Create(704, 396, 96, 96, PixelFormats.Bgr24, null, px, 704 * 3);
  }

  async void FitImage() {
   try {
    var p = ReadImage();
    cts = new CancellationTokenSource(); Busy(true); Status("正在拟合图片…", 30);
    var job = new ImageJob(p, imageSrc) { cancel = cts.Token };
    await Task.Run(() => { job.Prepare(); job.Fit(); });
    imageJob = job; imageStale = false;
    C<Button>("ImageResult").IsEnabled = true; ShowImage(false);
    string score = job.threshold < 0 ? "   ·   " + Metrics.Text(Metrics.Ssim(job.view, job.Preview(), 704, 396), Metrics.Psnr(job.view, job.Preview())) : "";
    Label("ImageInfo", job.items.Length + " 个图元   ·   用时 " + job.seconds.ToString("0.0") + " 秒" + score);
    Status("拟合完成：" + job.items.Length + " 个图元。切换「原图 / 拟合」对比，满意的话点「导出到…」。", 100);
   } catch (OperationCanceledException) { Status("图片拟合已取消。"); }
   catch (Exception e) { Status("图片未拟合"); Fail(e); }
   finally { Busy(false); UpdateActions(); }
  }

  async void ExportImage() {
   if (imageJob == null || imageStale) { FitImage(); return; }
   string dir = PickFolder(); if (dir == null) return;
   var job = imageJob;
   try {
    var path = Export.Clean(System.IO.Path.Combine(dir, job.p.name + "_图片_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
    cts = new CancellationTokenSource(); Busy(true); Status("正在写入图片 Lua…", 50);
    await Task.Run(() => { job.Encode(); job.Write(path); });
    latest = path; C<Button>("Folder").Visibility = C<Button>("Copy").Visibility = Visibility.Visible; WritePrefs();
    Status("已导出图片 Lua（" + job.shapes + " 个图元，" + (job.bytes / 1000.0).ToString("0.0") + " KB）到 " + path, 100);
   } catch (Exception e) { Status("图片未导出"); Fail(e); }
   finally { Busy(false); }
  }
 }
}
