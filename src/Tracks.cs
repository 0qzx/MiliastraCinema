using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace Cinema {
 public class Tracks {
  static string Quote(string s){return "\""+s.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\t"," ").Replace("\0","")+"\"";}
  static double Sec(string s){
   var a=s.Split(':',',','.').Select(Int32.Parse).ToArray();return a[0]*3600+a[1]*60+a[2]+a[3]/1000.0;
  }
  static string Load(string path){
   if(new FileInfo(path).Length>4000000)throw new Exception("字幕或乐谱文件过大。");
   return path;
  }
  public static string Subtitles(Job j){
   if(String.IsNullOrEmpty(j.p.srt))return "{}";
   j.subtitles=new string[j.frames.Length];var lines=new List<string>();int previous=0;
   foreach(string block in Regex.Split(File.ReadAllText(Load(j.p.srt),new UTF8Encoding(false,true)).Replace("\r","").Trim(),@"\n[ \t]*\n+")){
    var m=Regex.Match(block,@"(?m)^(\d{1,3}:\d\d:\d\d[.,]\d{3})\s+-->\s+(\d{1,3}:\d\d:\d\d[.,]\d{3})[^\n]*\n");
    if(!m.Success)throw new Exception("字幕格式不正确，请选择 UTF-8 SRT。");
    int a=(int)Math.Round(Sec(m.Groups[1].Value)*j.p.fps),b=(int)Math.Round(Sec(m.Groups[2].Value)*j.p.fps);
    if(a>=j.frames.Length)continue;
    if(a<previous||b<=a)throw new Exception("字幕时间重叠或不足一帧。");
    previous=b;
    var words=block.Substring(m.Index+m.Length).Trim().Split('\n');
    if(words.Length>2)throw new Exception("单条字幕最多支持两行。");
    string preview=String.Join("\n",words);
    for(int k=a;k<Math.Min(b,j.frames.Length);k++)j.subtitles[k]=preview;
    lines.Add("{"+a+","+b+","+String.Join(",",words.Select(Quote))+"}");
   }
   j.captions=lines.Count;if(lines.Count==0)throw new Exception("片段范围内没有字幕，字幕请从片段 0 秒开始计时。");
   return "{"+String.Join(",\n",lines)+"}";
  }
  class Hit {public long tick;public int tempo,note,vel;}
  static int Number(BinaryReader br,int n){int v=0;while(n-->0)v=(v<<8)|br.ReadByte();return v;}
  static int Var(BinaryReader br){int x=0;for(int j=0;j<4;j++){int b=br.ReadByte();x=x*128+(b&127);if(b<128)return x;}throw new Exception("MIDI 变长数据异常。");}
  static SoundLibrary library;
  public static SoundLibrary Library{get{if(library==null)library=SoundLibrary.Load(null);return library;}set{library=value;}}
  static string N(double x){return x.ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);}
  public static string Midi(Job j){
   j.fitData="";j.musicKind="";
   if(String.IsNullOrEmpty(j.p.midi))return "{}";
   var lib=Library;
   bool fit=j.p.music=="fit"||(j.p.music=="auto"&&lib.slices.Length>0);
   if(j.p.music=="fit"&&lib.slices.Length==0)throw new Exception("没有找到背景音乐切片库 audio_library.json，请改用经典音色。");
   string score=fit?Fitted(j,lib):Classic(j);
   j.musicKind=fit?"fit":"classic";
   if(j.p.drums)DrumBlock(j,lib);
   return score;
  }
  // 拟合：分数表仍是“时间、编号、音量、36”四项一组，编号指向 FIT 表；插入代码把 sendNote 换成按表发送。
  static string Fitted(Job j,SoundLibrary lib){
   var all=AudioFit.ReadMidi(Load(j.p.midi));
   var mel=AudioFit.Melody(all,j.duration);
   var rows=AudioFit.FitMelody(mel,lib,j.duration);
   var score=new List<string>();var fit=new List<string>();
   for(int i=0;i<rows.Count;i++){
    var r=rows[i];int cs=(int)Math.Round(r.t*100);
    if(cs>=j.duration*100)continue;
    fit.Add("{"+r.bgm+","+N(r.start)+","+N(r.end)+","+r.vol+","+N(r.speed)+"}");
    score.Add(cs+","+fit.Count+","+r.vol+",36");
   }
   j.notes=score.Count;j.folded=rows.Count(r=>r.folded);j.voices=rows.Select(r=>r.bgm).Distinct().Count();
   if(score.Count==0)throw new Exception("片段内未找到旋律音符，请检查 MIDI 是否仅含打击乐或音符超出时长。");
   j.fitData+="do\n local FIT={"+String.Join(",",fit)+"}\n"+
    " sendNote=function(at,p,v,d,remaining)\n  local r=FIT[p]\n  local sig=game.ServerSignal(SIGNAL.music)\n"+
    "  sig:AddInt(r[1]);sig:AddFloat(r[2]);sig:AddFloat(r[3])\n  sig:AddInt(r[4]);sig:AddFloat(r[5]);sig:SendSignal()\n end\nend\n";
   return "{"+String.Join(",",score)+"}";
  }
  // 鼓点：和旋律走同一条服务端路径（同样的延迟），每次最多两个音效。迟到超过 80 毫秒的不补发。
  static void DrumBlock(Job j,SoundLibrary lib){
   int dropped;var hits=AudioFit.Drums(AudioFit.ReadMidi(Load(j.p.midi)),lib,j.duration,out dropped);
   j.drumHits=hits.Count;j.drumDropped=dropped;
   if(hits.Count==0)return;
   var list=hits.Select(h=>(int)Math.Round(h.t*100)+","+h.a+","+h.b+","+h.vol);
   j.fitData+="do\n local DRUM={"+String.Join(",",list)+"}\n local at,last=1,-1\n"+
    " local function hit(i)\n  local sig=game.ServerSignal('音乐鼓点')\n  sig:AddInt(DRUM[i+1]);sig:AddInt(DRUM[i+2]);sig:AddInt(DRUM[i+3]);sig:SendSignal()\n end\n"+
    " local melody=music\n music=function()\n  melody()\n  if paused then return end\n"+
    "  local target=(tm+(LEAD-preRoll)*SPEED)*100+.0001\n  if target<last-1 then at=1 end\n  last=target\n  local chosen\n"+
    "  while at<=#DRUM and DRUM[at]<=target do\n   if target-DRUM[at]<=8*SPEED then chosen=at end\n   at=at+4\n  end\n"+
    "  if chosen then\n   local ok,err=pcall(hit,chosen)\n   if not ok then print('[Cinema] DRUM ERROR '..tostring(err)) end\n  end\n end\nend\n";
  }
  static string Classic(Job j){
   List<Hit> notes=new List<Hit>();int division;
   using(var b=new BinaryReader(File.OpenRead(Load(j.p.midi)))){
    if(Number(b,4)!=0x4d546864||Number(b,4)!=6||Number(b,2)>1)throw new Exception("请选择标准 MIDI 格式 0 或 1。");
    int n=Number(b,2);division=Number(b,2);
    if(division<1||division>32767)throw new Exception("仅支持 PPQ 格式 MIDI。");
    for(int i=0;i<n;i++){
     if(Number(b,4)!=0x4d54726b)throw new Exception("MIDI 轨道无效。");
     int size=Number(b,4);long end=b.BaseStream.Position+size,tick=0;
     if(size<0||end>b.BaseStream.Length)throw new Exception("MIDI 轨道长度异常。");
     int status=0;
     while(b.BaseStream.Position<end){
      tick+=Var(b);int k=b.ReadByte();
      if(k>=128)status=k;else b.BaseStream.Position--;
      if(status==255){
       int tag=b.ReadByte(),count=Var(b);if(tag==81&&count==3)notes.Add(new Hit{tick=tick,tempo=Number(b,3)});else b.BaseStream.Position+=count;
       status=0;
      }else if(status==240||status==247){int count=Var(b);b.BaseStream.Position+=count;status=0;}
      else{
       if(status<128||status>239)throw new Exception("MIDI 状态异常。");
       int key=b.ReadByte(),type=status>>4;
       if(type==12||type==13)continue;
       int vel=b.ReadByte();
       if(type==9&&vel>0&&(status&15)!=9&&key>0&&key<=127)notes.Add(new Hit{tick=tick,note=key,vel=vel});
      }
     }
     if(b.BaseStream.Position!=end)throw new Exception("MIDI 数据越界。");
    }
   }
   var result=new List<string>();long last=0;int tempo=500000,prev=-18;
   double time=0;
   foreach(var group in notes.GroupBy(x=>x.tick).OrderBy(g=>g.Key)){
    time+=(group.Key-last)*(double)tempo/1000000/division;last=group.Key;
    foreach(Hit h in group)if(h.tempo>0)tempo=h.tempo;
    if(time>=j.duration)break;
    var winner=group.OrderByDescending(x=>x.note).First();
    int cs=(int)Math.Round(time*100);
    if(winner.note==0||cs<prev+18||cs>=j.duration*100)continue;
    prev=cs;result.Add(cs+","+winner.note+","+Math.Max(20,Math.Min(96,winner.vel*3/4))+",36");
   }
   j.notes=result.Count;if(result.Count==0)throw new Exception("片段内未找到旋律音符，请检查 MIDI 是否仅含打击乐或音符超出时长。");
   return "{"+String.Join(",",result)+"}";
  }
 }
}