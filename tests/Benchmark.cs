using System;
using Cinema;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
class Measure{
 static void Main(string[] args){
  foreach(string path in args){
   var p=Project.Load(path);
   if(p.blackKey>=0)throw new ArgumentException("Use an opaque clip for RGB metrics.");
   var j=new Job(p);var sw=Stopwatch.StartNew();j.Convert();sw.Stop();
   double se=0,te=0,ma=0,worst=0,edge=0,num=0;int count=0;byte[] last=null,prev=null;
   using(var m=new Movie(p.input)){
    for(int i=0;i<j.frames.Length;i++){
     var a=m.Read(p.start+(double)i/p.fps,p.framing=="crop");var b=j.Preview(i);
     double e=0;
     for(int k=0;k<a.Length;k++){
      int d=a[k]-b[k];e+=d*d;ma+=Math.Abs(d);
      if(prev!=null){int t=d-(prev[k]-last[k]);te+=t*t;}
      if(k>=2112&&Math.Abs(a[k]-a[k-2112])+Math.Abs(a[k]-a[k-3])>40){num++;edge+=d*d;}
     }
     se+=e;worst=Math.Max(worst,e);count++;last=b;prev=a;
    }
   }
   Console.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0} {1:f2}s {2}B PSNR {3:f2} worst {4:f2} MAE {5:f2} temporal {6:f2} edge {7:f2} alias {8} refs {9} peak {10}",path,sw.Elapsed.TotalSeconds,j.bytes,10*Math.Log10(65025.0*Movie.Size*(double)count/se),10*Math.Log10(65025.0*Movie.Size/worst),ma/count/Movie.Size,Math.Sqrt(te/Math.Max(1,count-1)/Movie.Size),Math.Sqrt(edge/Math.Max(1,num)),j.frames.Count(f=>f.alias>=0),j.frames.Count(f=>f.reference>=0),j.peak));
  }
 }
}