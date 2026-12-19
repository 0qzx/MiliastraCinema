using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cinema {
 // 用 Windows 自带的图片解码器读 PNG、JPG、BMP、GIF、TIFF（装了扩展时也能读 WebP、HEIC）。
 public static class ImageFile {
  public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic" };
  public static bool IsImage(string path) { return Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()); }
  public static Bitmap32 Load(string path) {
   if (!File.Exists(path)) throw new Exception("找不到图片：" + path);
   BitmapSource frame;
   try {
    using (var fs = File.OpenRead(path)) {
     var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
     frame = dec.Frames[0];
    }
   } catch (Exception) { throw new Exception("Windows 无法读取这张图片，请转成 PNG 或 JPG。"); }
   int W = frame.PixelWidth, H = frame.PixelHeight;
   if (W < 1 || H < 1 || (long)W * H > 64000000) throw new Exception("图片尺寸异常或过大（最多 6400 万像素）。");
   var fmt = frame.Format;
   bool alphaFormat = fmt == PixelFormats.Bgra32 || fmt == PixelFormats.Pbgra32 || fmt == PixelFormats.Prgba64 || fmt == PixelFormats.Rgba64 || fmt == PixelFormats.Prgba128Float || fmt == PixelFormats.Rgba128Float || (frame.Palette != null && frame.Palette.Colors.Any(c => c.A < 255));
   var conv = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
   var buf = new byte[W * H * 4];
   conv.CopyPixels(buf, W * 4, 0);
   bool alpha = false;
   if (alphaFormat) for (int i = 3; i < buf.Length; i += 4) if (buf[i] < 250) { alpha = true; break; }
   return new Bitmap32 { W = W, H = H, bgra = buf, alpha = alpha };
  }
 }
}
