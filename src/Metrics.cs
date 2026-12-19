using System;

namespace Cinema {
 // 拟合画面和原片的相似度。输入为同尺寸 BGR。
 // SSIM 在亮度上计算：8×8 窗口、步长 4，常数取 (0.01·255)² 和 (0.03·255)²，结果 0–1。
 // PSNR 按 RGB 三通道的均方误差，单位 dB，完全相同时返回 99。
 public static class Metrics {
  public static double Psnr(byte[] a, byte[] b) {
   if (a.Length != b.Length) throw new ArgumentException("尺寸不一致");
   long s = 0;
   for (int i = 0; i < a.Length; i++) { int d = a[i] - b[i]; s += d * d; }
   double mse = (double)s / a.Length;
   return mse <= 0 ? 99 : 10 * Math.Log10(255.0 * 255.0 / mse);
  }
  public static double Ssim(byte[] a, byte[] b, int W, int H) {
   if (a.Length != b.Length || a.Length != W * H * 3) throw new ArgumentException("尺寸不一致");
   var x = Luma(a, W, H); var y = Luma(b, W, H);
   const double C1 = 6.5025, C2 = 58.5225;
   const int win = 8, step = 4;
   double total = 0; int count = 0;
   for (int j = 0; j + win <= H; j += step)
    for (int i = 0; i + win <= W; i += step) {
     double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
     for (int v = j; v < j + win; v++) {
      int o = v * W + i;
      for (int u = 0; u < win; u++) {
       double p = x[o + u], q = y[o + u];
       sx += p; sy += q; sxx += p * p; syy += q * q; sxy += p * q;
      }
     }
     const double n = win * win;
     double mx = sx / n, my = sy / n;
     double vx = sxx / n - mx * mx, vy = syy / n - my * my, cxy = sxy / n - mx * my;
     total += ((2 * mx * my + C1) * (2 * cxy + C2)) / ((mx * mx + my * my + C1) * (vx + vy + C2));
     count++;
    }
   return count == 0 ? 1 : total / count;
  }
  static float[] Luma(byte[] p, int W, int H) {
   var l = new float[W * H];
   for (int i = 0, k = 0; i < l.Length; i++, k += 3) l[i] = .114f * p[k] + .587f * p[k + 1] + .299f * p[k + 2];
   return l;
  }
  public static string Text(double ssim, double psnr) {
   return "相似度 " + (ssim * 100).ToString("0.0") + "%";
  }
 }
}
