#include <cstdlib>
#include <cstring>
#include <algorithm>
#include <cmath>
#include <vector>
#include <cstdint>
using namespace std;
struct S {float x,y,w,h;int rot,t;};
struct Row {int y,l,r;};
struct P {int b,g,r,s;};
struct Rec {short x,y,w,h,a,t,b,g,r;};
// Score candidates on the grid used by the Lua renderer. Store only the
// closest quarter pixel in Rec; snapping that value reconstructs the grid.
struct Grid {
 float size[4609];
 Grid(){
  constexpr int values[]={4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,58,59,60,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80,81,82,83,84,85,86,87,88,89,90,91,92,93,94,95,96,97,98,99,100,101,102,103,104,105,106,110,113,117,121,125,130,134,139,144,148,154,159,164,170,176,182,188,194,201,208,215,222,230,238,246,254,263,272,282,291,301,311,322,333,345,356,369,381,394,408,422,436,451,467,483,499,516,534,552,571,591,611,632,653,676,699,723,748,773,800,827,855,885,915,946,979,1012,1047,1083,1120,1158,1198,1239,1281,1325,1371,1418,1466,1516,1568,1622,1678,1735,1795,1856,1920,1985,2053,2124,2196,2272,2350,2430,2513,2599,2688,2780,2876,2974,3076,3181,3290,3403,3520,3640,3765,3894,4027,4165,4308,4455,4608};
  int k=0;
  for(int n=0;n<=4608;n++){
   while(k<214 && 2*n>values[k]+values[k+1])k++;
   size[n]=values[k]*.25f;
  }
 }
};
static const Grid grid;
inline float coord(float x){return floorf(x*(24.f/11)+.5f)*(11.f/24);}
struct Fit {
 int W,H,N,M,D,Q; const volatile int* cancel=nullptr;
 // 拟合像素与存储网格（704 宽）之比。存储、压缩和播放器都按 704 宽的网格，k=1 时与原来完全一致。
 float k=1;
 inline float cK(float x){return coord(x/k)*k;}
 const unsigned char* im;
 vector<P> I;
 vector<int> err,owner,prefix;
 vector<double> hist;
 vector<Row> rows;
 float co[360],si[360];
 unsigned seed=928392;
 inline unsigned randu(){seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;return seed;}
 inline float rnd(){return (randu()>>8)*(1.f/16777216);}
 float pm(){return rnd()*2-1;}
 int pick(){
   double v=rnd()*hist[1]; int i=1;
   while(i<M){i*=2;if(v>=hist[i])v-=hist[i++];}
   int y=min(H-1,i-M),x=int(rnd()*W),e=-1;
   if(hist[i]>0){
    int l=0,r=W-1;auto p=&prefix[y*(W+1)+1];while(l<r){int m=(l+r)>>1;if(p[m]+base[y*(W+1)+m+1]>v)r=m;else l=m+1;}x=l;
   }
   return y*W+x;
 }
 void rebuild(int y,int from,int to){
  int off=y*(W+1);auto p=prefix.data()+off;
  int s=p[from],old=p[to];
  for(int x=from;x<to;x++)p[x+1]=(s+=err[y*W+x]);
  int diff=s-old;
  if(diff)for(int x=to+1;x<=W;x++)p[x]+=diff;
  s=p[W];
  int i=M+y;double d=s+base[off+W]-hist[i];while(i){hist[i]+=d;i>>=1;}
 }
// pixel-centre spans for the six built-in shapes, screen space, angle clockwise
template<class F> inline void raster(S a, F fn){
 const float c=co[a.rot],s=si[a.rot],w=a.w*.5f,h=a.h*.5f;
 float ac=abs(c),as=abs(s);
 if(a.t==0){
  float dy=w*as+h*ac;
  int y0=max(0,int(a.y-dy+.5f)),y1=min(H,int(a.y+dy+.5f));
  float sc=s/c,cs=c/s,bw=w/ac,bh=h/as;
  for(int y=y0;y<y1;y++){
    float d=y+.5f-a.y,m=a.x-sc*d,j=a.x+cs*d;
    fn(y,max(m-bw,j-bh),min(m+bw,j+bh));
  }
  return;
 }
 if(a.t==1||a.t==5){
  float dy=sqrtf(h*h*c*c+w*w*s*s);
  float rx=w*h/dy,k=c*s*(w*w-h*h)/(dy*dy),f=1/(dy*dy);
  float outer=a.t==1?1.f:250.f/256,inner=202.f/256;
  int y0=max(0,int(a.y-dy*outer+.5f)),y1=min(H,int(a.y+dy*outer+.5f));
  for(int y=y0;y<y1;y++){
    float d=y+.5f-a.y,m=a.x+k*d,dd=d*d*f,dx=rx*sqrtf(max(0.f,outer*outer-dd));
    if(a.t==5 && dd<inner*inner){
     float q=rx*sqrtf(inner*inner-dd);fn(y,m-dx,m-q);fn(y,m+q,m+dx);
    } else fn(y,m-dx,m+dx);
  }
  return;
 }
 static const float X[3][10]={{0,1,-1},{0,.245f,1,.245f,0,-.245f,-1,-.245f},{0,.237f,1,.382f,.618f,0,-.618f,-.382f,-1,-.237f}};
 static const float Y[3][10]={{-1,1,1},{-1,-.245f,0,.245f,1,.245f,0,-.245f},{-1,-.237f,-.237f,.237f,1,.528f,1,.237f,-.237f,-.237f}};
 int k=a.t-2,n=k==0?3:(k==1?8:10);
 float xx[10],yy[10];float low=1e5f,hi=-1e5f;
 for(int j=0;j<n;j++){
  float x=w*X[k][j],y=h*Y[k][j];xx[j]=a.x+c*x-s*y; yy[j]=a.y+s*x+c*y;
  low=min(low,yy[j]);hi=max(hi,yy[j]);
 }
 int y0=max(0,int(low+.5f)),y1=min(H,int(hi+.5f));if(y0>=y1)return;
 // list non-horizontal edges for even-odd scan conversion
 int l[10],r[10],m=0; float u[10],v[10];
 for(int i=0,j=n-1;i<n;j=i++){
  int t=int(yy[i]+.5f),b=int(yy[j]+.5f);
  if(t==b)continue;
  l[m]=min(t,b);r[m]=max(t,b);v[m]=(xx[j]-xx[i])/(yy[j]-yy[i]);u[m]=xx[i]+(.5f-yy[i])*v[m];m++;
 }
 for(int y=y0;y<y1;y++){
  int count=0;float hits[10];
  for(int j=0;j<m;j++)if(l[j]<=y && y<r[j]){
   float x=u[j]+v[j]*y;int q=count++;
   while(q>0&&hits[q-1]>x){hits[q]=hits[q-1];q--;}hits[q]=x;
  }
  for(int i=1;i<count;i+=2)fn(y,hits[i-1],hits[i]);
 }
}
template<bool draw> double test(S a,int id){
 int n=0,b=0,g=0,r=0,nr=0,spill=0; double E=0;
 raster(a,[&](int y,float lo,float hi){
    int l=max(0,int(lo+.5f)),u=min(W,int(hi+.5f));if(l>=u)return;
    auto z=&I[y*(W+1)];auto a1=z[l],a2=z[u];
    n+=u-l;b+=a2.b-a1.b;g+=a2.g-a1.g;r+=a2.r-a1.r;E+=prefix[y*(W+1)+u]-prefix[y*(W+1)+l];
    if(transparent)spill+=holes[y*(W+1)+u]-holes[y*(W+1)+l];
    if(draw)rows[nr++]={y,l,u};
 });
 if(n==0||spill*100>n)return 0;
 double gain=E+(1.*b*b+1.*g*g+1.*r*r)/n;
 if(draw){
  b=(b+n/2)/n;g=(g+n/2)/n;r=(r+n/2)/n;
  for(int i=0;i<nr;i++){auto t=rows[i];for(int x=t.l;x<t.r;x++){
    int j=t.y*W+x;auto p=im+j*3;owner[j]=id;
    err[j]=b*b+g*g+r*r-2*(p[0]*b+p[1]*g+p[2]*r);
  }rebuild(t.y,t.l,t.r);}
 }
 return gain;
}
 // Actual squared residual for importance sampling, prefix sums store residual minus target squared.
 vector<int> base;
 void init(){
   for(int i=0;i<360;i++){float a=i*3.14159265f/180;co[i]=cosf(a);si[i]=sinf(a);if(abs(co[i])<1e-5)co[i]=1e-6;if(abs(si[i])<1e-5)si[i]=1e-6;}
   M=1;while(M<H)M*=2;
   I.resize((W+1)*H);prefix.resize((W+1)*H);hist.resize(2*M);err.resize(W*H);owner.resize(W*H);rows.resize(H*5);base.resize((W+1)*H);
   for(int y=0;y<H;y++){auto p=&I[y*(W+1)];auto z=&base[y*(W+1)];for(int x=0;x<W;x++){
    auto v=im+(y*W+x)*3;p[x+1]={p[x].b+v[0],p[x].g+v[1],p[x].r+v[2],0};z[x+1]=z[x]+v[0]*v[0]+v[1]*v[1]+v[2]*v[2];
   }}
 }
 S valid(S a){
  if(k==1){
   a.x=coord(clamp(a.x,0.f,float(W)));a.y=coord(clamp(a.y,0.f,float(H)));
   a.w=grid.size[int(clamp(a.w,1.f,W*1.5f)*4+.5f)];a.h=grid.size[int(clamp(a.h,1.f,H*2.f)*4+.5f)];
  }else{
   a.x=cK(clamp(a.x,0.f,float(W)));a.y=cK(clamp(a.y,0.f,float(H)));
   a.w=grid.size[int(clamp(a.w/k,1.f,W/k*1.5f)*4+.5f)]*k;a.h=grid.size[int(clamp(a.h/k,1.f,H/k*2.f)*4+.5f)]*k;
  }
  a.rot=(a.rot%360+360)%(a.t==2||a.t==4?360:180);return a;
 }
 vector<int> holes;bool transparent=false; Rec* key;int nk,limit;short* shifts;unsigned char* flags;int kept;double *metrics;
 Rec* prior=nullptr;int np=0;float alpha=.7f,rho=.6f;unsigned char* pmark=nullptr;
 int run(Rec*out){
   init();vector<S> list;S first={W*.5f,H*.5f,float(W),float(H),0,0};

   vector<int> from;
   auto replay=[&](S a,Rec u,bool write,int id){
    long long gain=0;int b=u.b,g=u.g,r=u.r;
    raster(a,[&](int y,float lo,float hi){
      int l=max(0,int(lo+.5f)),h=min(W,int(hi+.5f));if(l>=h)return;
      auto z=&I[y*(W+1)];auto v=z[l],w=z[h];
      gain+=prefix[y*(W+1)+h]-prefix[y*(W+1)+l]+2*((w.b-v.b)*b+(w.g-v.g)*g+(w.r-v.r)*r)-(h-l)*(b*b+g*g+r*r);
      if(write){
       for(int x=l;x<h;x++){int j=y*W+x;auto p=im+j*3;owner[j]=id;err[j]=b*b+g*g+r*r-2*(p[0]*b+p[1]*g+p[2]*r);}
       rebuild(y,l,h);
      }
    });
    return double(gain);
   };
   if(transparent){
    holes.resize((W+1)*H);
    for(int y=0;y<H;y++){
     int* row=holes.data()+y*(W+1);
     for(int x=0;x<W;x++){auto p=im+(y*W+x)*3;row[x+1]=row[x]+(p[0]+p[1]+p[2]==0);}
     rebuild(y,0,0);
    }
   }else test<true>(first,0);list.push_back(first);from.push_back(0);flags[0]=3;
   for(int i=1;i<nk && list.size()<limit*0.74;i++){
    Rec u=key[i];S a={cK(u.x*.25f*k),cK(u.y*.25f*k),u.w*.25f*k,u.h*.25f*k,u.a,u.t};
    int t=min(7,int(round(a.x*1536/W)/192))+8*min(4,int(round(a.y*1536/W)*5/864));
    S z=a;z.x+=shifts[2*t]*W/1536.f;z.y+=shifts[2*t+1]*W/1536.f;
    double b=replay(a,u,false,0),m=(z.x!=a.x||z.y!=a.y)?replay(z,u,false,0):0;
    double c=test<false>(a,0);
    int mode=1;
    if(c>max(0.,max(b,m))*1.55+9500){mode=3;}
    else if(m>b+50 && m>240){mode=2;a=z;}
    else if(b<240)continue;
    if(mode==3)test<true>(a,(int)list.size());else replay(a,u,true,(int)list.size());
    list.push_back(a);from.push_back(i);flags[i]=mode;
   }
   kept=(int)list.size();metrics[0]=kept;metrics[1]=hist[1]/(W*H*3.);
   vector<int> pool;
   vector<int> pidx(list.size(),-1);
   auto pshape=[&](const Rec&u){S a={cK(u.x*.25f*k),cK(u.y*.25f*k),u.w*.25f*k,u.h*.25f*k,u.a,u.t};return a;};
   if(alpha<0){
    // 关键帧：先按顺序重放上一帧的图元，能明显降低误差的保留，画面就不会在换关键帧时整幅跳动。
    for(int i=0;i<np && (int)list.size()<limit*0.8;i++){
     const Rec&u=prior[i];S a=pshape(u);
     double g=replay(a,u,false,0);if(g<240)continue;
     double tot=0;raster(a,[&](int y,float lo,float hi){int l=max(0,int(lo+.5f)),h=min(W,int(hi+.5f));if(l>=h)return;int o=y*(W+1);tot+=prefix[o+h]-prefix[o+l]+base[o+h]-base[o+l];});
     if(g<rho*tot)continue;
     replay(a,u,true,(int)list.size());list.push_back(a);pidx.push_back(i);
    }
   }else for(int i=0;i<np;i++)pool.push_back(i);
   int base=(int)list.size();
   N=std::min(N+base,limit);
   for(int step=base;step<N;step++){
    if((step&7)==0 && cancel && *cancel)return -1;
    if(hist[1]<W*H*1.2)break;
    S best=first;double top=0;
    auto probe=[&](S a){a=valid(a);if (a.t>=3 && (min(a.w,a.h)<3.f*k || (a.t==5&&min(a.w,a.h)<8.f*k)))return;
      double score=test<false>(a,0);
      if(a.t>=3)score*=.92;
      if(a.t==2)score*=.992;if(score>top){best=a;top=score;}};
    float scale=sqrtf(float(W*H)/(step-base+4.f));
    for(int j=0;j<Q;j++){
     int idx=pick();float x=idx%W+.5f,y=idx/W+.5f;
     float l=scale*(.16f+2.4f*rnd()*rnd()),h=l*(.045f+.94f*rnd()*rnd());
     if(j%6==1)l=1+scale*rnd()*.25f,h=l*(.2f+rnd());
     if(j%8==0)h=1.15f;
     int a=j%5==0?int(randu()%4)*90:randu()%360;
     int shape=(j+step*7)%20;
     shape=shape<6?0:shape<13?1:shape<17?2:shape-14;
     if(shape==2 || shape==3 || shape==4)swap(l,h);
     if(shape>=3 && min(l,h)<4)shape=1;
     // Align a subset of thin strokes with local edge tangents.
     if(j%7==0 && x>2 && y>2 && x<W-2 && y<H-2){
      auto p=im+idx*3;
      auto light=[&](int d){return p[3*d]+2*p[3*d+1]+p[3*d+2];};
      int gx=light(2)-light(-2),gy=light(2*W)-light(-2*W);
      if(abs(gx)+abs(gy)>64){
       a=int(atan2f(float(gy),float(gx))*57.29578f+90.5f);
       l=clamp(max(l,h),3.f,scale*1.3f);h=1.25f+(randu()%5)*.5f;shape=j%2;
      }
     }
     probe({x,y,l,h,a,shape});
     if(j==0)probe({x,y,1,1,0,1});
    }
    for(int j=0;j<Q*2;j++){
      if(j==Q || j==Q/3 || j==Q*3/2){S z=best;
       for(int t=0;t<6;t++){z.t=t;probe(z);if(t==2||t==4){z.rot+=180;probe(z);z.rot-=180;}}
      }
      S a=best;float size=max(a.w,a.h),u=pm()*max(1.f,size*(j<Q?.45f:.14f)),c=co[a.rot],s=si[a.rot];
      switch(randu()%12){
        case 0: case 1:a.x+=u*c;a.y+=u*s;break;
        case 2:a.x-=u*s;a.y+=u*c;break;
        case 3:case 4:a.rot+=int(pm()*(j<Q?22:6));break;
        case 5:if(randu()%3==0){a.t=randu()%3;if(randu()%2){a.rot+=90;swap(a.w,a.h);}}else{a.x+=pm()*1.45f;a.y+=pm()*1.45f;}break;
        case 6:case 7:{float d=(randu()%2?.5f:-.5f)*u;a.w+=u;a.x+=d*c;a.y+=d*s;break;}
        case 8:case 9:{u=pm()*max(1.f,a.h*.65f);float d=(randu()%2?.5f:-.5f)*u;a.h+=u;a.x-=d*s;a.y+=d*c;break;}
        case 10:a.w+=u;break;
        case 11:a.h+=pm()*max(1.f,a.h*.65f);break;
      }
      probe(a);
    }
    int took=-1;double pg=0;
    if(!pool.empty()){
     int K=min<int>(8,pool.size());vector<int> drop;
     for(int q=0;q<K;q++){
      const Rec&u=prior[pool[q]];double g=replay(pshape(u),u,false,0);
      if(g>pg){pg=g;took=q;}
      if(g<top*.12)drop.push_back(q);
     }
     if(took>=0&&pg>=alpha*top&&pg>0){
      const Rec&u=prior[pool[took]];S a=pshape(u);replay(a,u,true,(int)list.size());
      list.push_back(a);pidx.push_back(pool[took]);
      drop.push_back(took);
     }else took=-1;
     sort(drop.begin(),drop.end());drop.erase(unique(drop.begin(),drop.end()),drop.end());
     for(int q=(int)drop.size()-1;q>=0;q--)pool.erase(pool.begin()+drop[q]);
     if(took>=0)continue;
    }
    if(top<.05)break;
    test<true>(best,step);list.push_back(best);pidx.push_back(-1);
   }
   vector<P> cnt(list.size());for(int j=0;j<W*H;j++){auto &p=cnt[owner[j]];p.b+=im[j*3];p.g+=im[j*3+1];p.r+=im[j*3+2];p.s++;}
   metrics[2]=hist[1]/(W*H*3.);
   int k=0;for(int i=0;i<list.size();i++){auto a=list[i];auto p=cnt[i];int n=p.s;
   if(!n&&i){if(i<kept)flags[from[i]]=0;continue;}
   if(this->k!=1){a.x/=this->k;a.y/=this->k;a.w=roundf(a.w/this->k*4)*.25f;a.h=roundf(a.h/this->k*4)*.25f;}
   if(i<kept && flags[from[i]]!=3){Rec u=key[from[i]];out[k++]={short(round(a.x*4)),short(round(a.y*4)),u.w,u.h,u.a,u.t,u.b,u.g,u.r};continue;}
   if(i>=kept&&pidx[i]>=0){if(pmark)pmark[k]=1;out[k++]=prior[pidx[i]];continue;}
   n=max(1,n);out[k++]={short(roundf(a.x*4)),short(roundf(a.y*4)),short(a.w*4),short(a.h*4),short(a.rot),short(a.t),short((p.b+n/2)/n),short((p.g+n/2)/n),short((p.r+n/2)/n)};}
   return k;
 }
};
// im 为 W×H 的 BGR 图（16:9，W 为 512、704、960、1280 或 1920）。输出坐标始终按 704 宽的存储网格。
extern "C" __declspec(dllexport) int deltaPrior(unsigned char* im,int W,int H,int n,int q,Rec*key,int nk,int limit,short* shifts,unsigned char* flags,Rec*out,double* metrics,const int* stop,Rec*prior,int np,float alpha,unsigned char* pmark){
 Fit f;f.cancel=stop;f.im=im;f.W=W;f.H=H;f.k=W==704?1.f:W/704.f;f.N=n;f.Q=q;f.transparent=nk<0;if(nk<0)nk=0;f.key=key;f.nk=nk;f.limit=limit;f.shifts=shifts;f.flags=flags;f.metrics=metrics;
 f.prior=prior;f.np=np;f.alpha=alpha;f.pmark=pmark;return f.run(out);
}
extern "C" __declspec(dllexport) int deltaSized(unsigned char* im,int W,int H,int n,int q,Rec*key,int nk,int limit,short* shifts,unsigned char* flags,Rec*out,double* metrics,const int* stop){
 Fit f;f.cancel=stop;f.im=im;f.W=W;f.H=H;f.k=W==704?1.f:W/704.f;f.N=n;f.Q=q;f.transparent=nk<0;if(nk<0)nk=0;f.key=key;f.nk=nk;f.limit=limit;f.shifts=shifts;f.flags=flags;f.metrics=metrics;return f.run(out);
}
extern "C" __declspec(dllexport) int delta(unsigned char* im,int n,int q,Rec*key,int nk,int limit,short* shifts,unsigned char* flags,Rec*out,double* metrics,const int* stop){
 return deltaSized(im,704,396,n,q,key,nk,limit,shifts,flags,out,metrics,stop);
}
extern "C" __declspec(dllexport) void render(Rec*arr,int n,int W,int H,unsigned char*out){
 Fit z; z.W=W;z.H=H;
 for(int i=0;i<360;i++){float a=i*3.14159265f/180;z.co[i]=cosf(a);z.si[i]=sinf(a);if(abs(z.co[i])<1e-5)z.co[i]=1e-6;if(abs(z.si[i])<1e-5)z.si[i]=1e-6;}
 bool key=arr[0].w<0;float sc=float(W)/abs(arr[0].w);
 for(int i=0;i<n;i++){
   auto a=arr[i]; if(key && (!i||max({a.r,a.g,a.b})<=arr[0].b))continue; S b={coord(a.x*.25f)*sc*4,coord(a.y*.25f)*sc*4,sc*a.w,sc*a.h,a.a,a.t};
   z.raster(b,[&](int y,float lo,float hi){
    int l=max(0,int(lo+.5f)),u=min(W,int(hi+.5f));
    for(int j=l;j<u;j++){auto p=out+(y*W+j)*3;p[0]=a.b;p[1]=a.g;p[2]=a.r;}
   });
 }
}

void refineM(int keep,Rec*a,int n,int W,int H,const unsigned char*img,int passes,const unsigned char*mask);
extern "C" __declspec(dllexport) void refine(int keep,Rec*a,int n,int W,int H,const unsigned char*img,int passes){refineM(keep,a,n,W,H,img,passes,nullptr);}
extern "C" __declspec(dllexport) void refineMask(int keep,Rec*a,int n,int W,int H,const unsigned char*img,int passes,const unsigned char*mask){refineM(keep,a,n,W,H,img,passes,mask);}
void refineM(int keep,Rec*a,int n,int W,int H,const unsigned char*img,int passes,const unsigned char*mask){
 Fit z;z.W=W;z.H=H;
 for(int i=0;i<360;i++){float r=i*3.14159265f/180;z.co[i]=cosf(r);z.si[i]=sinf(r);if(abs(z.co[i])<1e-5)z.co[i]=1e-6;if(abs(z.si[i])<1e-5)z.si[i]=1e-6;}
 float sc=float(W)/a[0].w;z.k=sc*4;
 vector<int> owner(W*H),err(W*H);vector<S> list(n);
 for(int i=0;i<n;i++)list[i]={z.cK(a[i].x*sc),z.cK(a[i].y*sc),a[i].w*sc,a[i].h*sc,a[i].a,a[i].t};
 for(int it=0;it<passes;it++){
  for(int i=0;i<n;i++){
   z.raster(list[i],[&](int y,float l,float r){
    int start=max(0,int(l+.5f)),end=min(W,int(r+.5f));
    for(int x=start;x<end;x++)owner[y*W+x]=i;
   });
  }
  for(int i=0;i<n;i++){
   if(i<keep||(mask&&mask[i])){
    int B=a[i].b,G=a[i].g,R=a[i].r;
    z.raster(list[i],[&](int y,float l,float r){
     int start=max(0,int(l+.5f)),end=min(W,int(r+.5f));
     for(int x=start;x<end;x++){int k=y*W+x;auto p=img+k*3;err[k]=B*B+G*G+R*R-2*(B*p[0]+G*p[1]+R*p[2]);}
    });continue;
   }
   S best=list[i];double score=-1e30;int B=a[i].b,G=a[i].g,R=a[i].r;
   auto tryit=[&](S s){
    if(s.x<0||s.x>W||s.y<0||s.y>H||s.h<4*sc||s.w<4*sc||s.w*sc<=0||s.h>H*2||s.w>W*1.5f)return;
    if(i)s=z.valid(s);
    if(s.t>=3&&min(s.w,s.h)<(s.t==5?32:12)*sc)return;
    int b=0,g=0,r=0,c=0;long long tot=0;
    z.raster(s,[&](int y,float l,float right){
      int start=max(0,int(l+.5f)),end=min(W,int(right+.5f));
      for(int x=start;x<end;x++){int k=y*W+x;if(owner[k]>i)continue;
       auto p=img+k*3;b+=p[0];g+=p[1];r+=p[2];c++;tot+=err[k];}
    });
    if(c==0)return;
    double gain=tot+(1.*b*b+1.*g*g+1.*r*r)/c;
    if(gain>score){score=gain;B=(b+c/2)/c;G=(g+c/2)/c;R=(r+c/2)/c;best=s;}
   };
   tryit(best);
   if(i){
    float area=best.w*best.h;
    int count=area>30000?12:(area>3000?32:68);
    if(area<20000)for(int k=0;k<6;k++)if(k!=list[i].t){S b=list[i];b.t=k;tryit(b);if(k==2||k==4){b.rot=(b.rot+180)%360;tryit(b);}}
    for(int j=0;j<count;j++){
     S b=best;float c=z.co[b.rot],s=z.si[b.rot];float d=(z.randu()%2?1:-1)*sc*(j<count/2?float(1+z.randu()%5):1.f);
     switch(z.randu()%10){
      case 0:b.x+=d;break;case 1:b.y+=d;break;
      case 2:case 3:b.rot=(b.rot+360+(d>0?1:-1)*int(j<count/2?1+z.randu()%5:1))%360;break;
      case 4:b.h+=d;break;case 5:b.w+=d;break;
      case 6:case 7:{float u=z.randu()%2?d:-d;b.w+=2*d;b.x+=u*c;b.y+=u*s;break;}
      default:{float u=z.randu()%2?d:-d;b.h+=2*d;b.x-=u*s;b.y+=u*c;break;}
     }
     b.x=roundf(b.x/sc)*sc;b.y=roundf(b.y/sc)*sc;
     tryit(b);
    }
   }
   list[i]=best;
   a[i]={short(roundf(best.x/sc)),short(roundf(best.y/sc)),short(roundf(best.w/sc)),short(roundf(best.h/sc)),short(best.rot),short(best.t),short(B),short(G),short(R)};
   z.raster(best,[&](int y,float l,float right){
    int start=max(0,int(l+.5f)),end=min(W,int(right+.5f));
    for(int x=start;x<end;x++){int k=y*W+x;
      auto p=img+k*3;err[k]=B*B+G*G+R*R-2*(B*p[0]+G*p[1]+R*p[2]);}
   });
  }
 }
}

extern "C" __declspec(dllexport) int identical(const unsigned char*a,const unsigned char*b){return memcmp(a,b,704*396*3)==0;}
extern "C" __declspec(dllexport) int identicalSized(const unsigned char*a,const unsigned char*b,int bytes){return memcmp(a,b,bytes)==0;}
// Dense pyramidal Lucas-Kanade. Reduce to the existing 8x5 wire format.
struct Tensor {
 float xx,xy,yy,xt,yt;
 Tensor operator+(Tensor b)const{return {xx+b.xx,xy+b.xy,yy+b.yy,xt+b.xt,yt+b.yt};}
 Tensor operator-(Tensor b)const{return {xx-b.xx,xy-b.xy,yy-b.yy,xt-b.xt,yt-b.yt};}
};
extern "C" __declspec(dllexport) void trackDense(const unsigned char*a,const unsigned char*b,int W,int H,short*mv){
 vector<float> u,v;
 int pw=0,ph=0;
 for(int d=16;d;d/=2){
  int w=W/d,h=H/d,n=w*h;
  vector<float> A(n),B(n),U(n),V(n);
  for(int y=0;y<h;y++)for(int x=0;x<w;x++){
   int i=y*w+x;
   for(int r=0;r<d;r++)for(int c=0;c<d;c++){
    int j=3*((y*d+r)*W+x*d+c);
    A[i]+=a[j]+2*a[j+1]+a[j+2]; B[i]+=b[j]+2*b[j+1]+b[j+2];
   }
   A[i]/=4*d*d; B[i]/=4*d*d;
   if(pw){int j=min(ph-1,y/2)*pw+min(pw-1,x/2);U[i]=2*u[j];V[i]=2*v[j];}
  }
  vector<Tensor> t(n);
  for(int pass=0;pass<(d>2?3:1);pass++){
   for(int y=1;y<h-1;y++){
    Tensor row={};
    for(int x=1;x<w-1;x++){
     int i=y*w+x;
     float X=clamp(x+U[i],0.f,w-1.01f),Y=clamp(y+V[i],0.f,h-1.01f);
     int j=int(Y)*w+int(X);X-=int(X);Y-=int(Y);
     float e=A[i]-((1-Y)*((1-X)*B[j]+X*B[j+1])+Y*((1-X)*B[j+w]+X*B[j+w+1]));
     float gx=(A[i+1]-A[i-1])*.5f,gy=(A[i+w]-A[i-w])*.5f;
     row=row+Tensor{gx*gx,gx*gy,gy*gy,gx*e,gy*e}; t[i]=row+t[i-w];
    }
   }
   for(int y=1;y<h-1;y++)for(int x=1;x<w-1;x++){
    int l=max(0,x-5),r=min(w-2,x+4),top=max(0,y-5)*w,bot=min(h-2,y+4)*w,i=y*w+x;
    auto s=(t[bot+r]-t[bot+l])-(t[top+r]-t[top+l]);
    s.xx+=120;s.yy+=120;float det=s.xx*s.yy-s.xy*s.xy;
    if(det>100){
     U[i]+=clamp((s.yy*s.xt-s.xy*s.yt)/det,-1.5f,1.5f);
     V[i]+=clamp((s.xx*s.yt-s.xy*s.xt)/det,-1.5f,1.5f);
    }
   }
  }
  u.swap(U);v.swap(V);pw=w;ph=h;
 }
 for(int k=0;k<40;k++){
  int x0=k%8*W/8,y0=k/8*H/5;
  auto cost=[&](int dx,int dy){
   int e=0;
   for(int y=y0+2;y<y0+H/5;y+=4)for(int x=x0+2;x<x0+W/8;x+=4){
    if(x+dx<0||x+dx>=W||y+dy<0||y+dy>=H){e+=120;continue;}
    int i=3*(y*W+x),j=i+3*(dy*W+dx);
    for(int c=0;c<3;c++)e+=abs(a[i+c]-b[j+c]);
   }return e;
  };
  int best=cost(lround(mv[k*2]*W/1536.),lround(mv[k*2+1]*W/1536.));
  for(int r=1;r<=5;r++)for(int c=1;c<=5;c++){
   int i=(y0+H*r/30)*W+x0+W*c/48;
   int dx=clamp(int(round(u[i]*768/W)),-31,31),dy=clamp(int(round(v[i]*768/W)),-31,31);
   int e=cost(lround(dx*W/768.),lround(dy*W/768.));
   if(e+8<best){mv[2*k]=2*dx;mv[2*k+1]=2*dy;best=e;}
  }
 }
}
extern "C" __declspec(dllexport) void repairLocal(int keep,Rec*a,int n,int W,int H,const unsigned char*img,const unsigned char*locked){
 vector<unsigned char> mask(n,1),out(W*H*3);
 render(a,n,W,H,out.data());
 Fit z;z.W=W;z.H=H;
 for(int i=0;i<360;i++){float r=i*3.14159265f/180;z.co[i]=cosf(r);z.si[i]=sinf(r);if(abs(z.co[i])<1e-5)z.co[i]=1e-6;if(abs(z.si[i])<1e-5)z.si[i]=1e-6;}
 float sc=float(W)/a[0].w;
 for(int i=max(1,keep);i<n;i++){
  if(locked&&locked[i])continue;
  auto q=a[i];S s={coord(q.x*.25f)*sc*4,coord(q.y*.25f)*sc*4,q.w*sc,q.h*sc,q.a,q.t};
  if(s.w*s.h>W*H*.04f)continue;
  z.raster(s,[&](int y,float l,float r){
   for(int x=max(0,int(l+.5f));mask[i]&&x<min(W,int(r+.5f));x++){
    int j=3*(y*W+x);
    if(abs(out[j]-img[j])+abs(out[j+1]-img[j+1])+abs(out[j+2]-img[j+2])>54)mask[i]=0;
   }
  });
 }
 refineM(keep,a,n,W,H,img,1,mask.data());
}
