// Media Foundation decoder. One reader belongs to one importing thread.
#define NOMINMAX
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mferror.h>
#include <wrl/client.h>
#include <algorithm>
#include <cmath>
#include <vector>
#include <cstdint>
#include <cstring>
using Microsoft::WRL::ComPtr;
using namespace std;
#define TRY(x) do{HRESULT hr_=(x); if(FAILED(hr_))return hr_;}while(0)
#define API extern "C" __declspec(dllexport)
constexpr DWORD V=MF_SOURCE_READER_FIRST_VIDEO_STREAM;
struct Movie {
 ComPtr<IMFSourceReader> rd;
 int w=0,h=0,rot=0;
 LONG stride=0;
 double last=-1, prior=-1,fps=30;
 int lastCrop=-1,OW=704,OH=396;   // 输出尺寸，换尺寸时重新解码
 bool end=false,co=false,mf=false;
 vector<BYTE> now,before;
 ~Movie(){rd.Reset(); if(mf)MFShutdown();if(co)CoUninitialize();}
 HRESULT open(const wchar_t* path,double* info){
  auto hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
  co=SUCCEEDED(hr); if(!co&&hr!=RPC_E_CHANGED_MODE)return hr;
  TRY(MFStartup(MF_VERSION));mf=true;
  ComPtr<IMFAttributes> a;
  TRY(MFCreateAttributes(&a,2)); TRY(a->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING,TRUE));
  TRY(a->SetUINT32(MF_READWRITE_DISABLE_CONVERTERS,FALSE));
  TRY(MFCreateSourceReaderFromURL(path,a.Get(),&rd));
  TRY(rd->SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS,FALSE));TRY(rd->SetStreamSelection(V,TRUE));
  ComPtr<IMFMediaType> n,t,c;
  TRY(rd->GetNativeMediaType(V,0,&n));
  UINT32 r=0,p=0,q=0; n->GetUINT32(MF_MT_VIDEO_ROTATION,&r);rot=r;
  MFGetAttributeRatio(n.Get(),MF_MT_FRAME_RATE,&p,&q);if(p&&q)fps=double(p)/q;
  TRY(MFCreateMediaType(&t)); TRY(t->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));TRY(t->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_RGB32));
  TRY(rd->SetCurrentMediaType(V,nullptr,t.Get()));TRY(rd->GetCurrentMediaType(V,&c));
  UINT32 x=0,y=0;TRY(MFGetAttributeSize(c.Get(),MF_MT_FRAME_SIZE,&x,&y));
  if(!x||!y||uint64_t(x)*y>36000000)return E_INVALIDARG;
  w=x;h=y;stride=(LONG)MFGetAttributeUINT32(c.Get(),MF_MT_DEFAULT_STRIDE,(UINT32)(w*4));
  PROPVARIANT d;PropVariantInit(&d);TRY(rd->GetPresentationAttribute(MF_SOURCE_READER_MEDIASOURCE,MF_PD_DURATION,&d));
  info[0]=d.uhVal.QuadPart/1e7;PropVariantClear(&d);
  info[1]=rot%180?h:w;info[2]=rot%180?w:h;info[3]=fps;
  return S_OK;
 }
 HRESULT sample(double time, BYTE* out, int crop,int ow=704,int oh=396){
  bool resized=ow!=OW||oh!=OH;if(resized){OW=ow;OH=oh;}
  if(resized||(lastCrop!=-1&&crop!=lastCrop)||time<prior||time>last+1.5){
   PROPVARIANT v;PropVariantInit(&v);v.vt=VT_I8;v.hVal.QuadPart=LONGLONG(max(0.,time-.15)*1e7);
   TRY(rd->SetCurrentPosition(GUID_NULL,v));last=prior=-1;end=false;
  }
  lastCrop=crop;
  ComPtr<IMFSample> pending;
  LONGLONG pendingStamp=0;
  auto convert=[&](IMFSample* frame,LONGLONG stamp)->HRESULT {
   ComPtr<IMFMediaBuffer> buf;TRY(frame->ConvertToContiguousBuffer(&buf));
   before.swap(now);now.resize(size_t(OW)*OH*3);
   ComPtr<IMF2DBuffer> flat;BYTE* data=nullptr;LONG pitch=stride;
   if(SUCCEEDED(buf.As(&flat))){TRY(flat->Lock2D(&data,&pitch));}
   else{DWORD length=0;TRY(buf->Lock(&data,nullptr,&length));
    if(length<size_t(abs(pitch))*(h-1)+size_t(w)*4){buf->Unlock();return E_FAIL;}
    if(pitch<0)data+=abs(pitch)*(h-1);
   }
   const int W=rot%180?h:w,H=rot%180?w:h;
   double scale=crop?min(W/double(OW),H/double(OH)):max(W/double(OW),H/double(OH));
   for(int j=0;j<OH;j++)for(int i=0;i<OW;i++){
    double u=(i-(OW-1)*.5)*scale+W*.5,v=(j-(OH-1)*.5)*scale+H*.5;
    BYTE* dst=now.data()+(size_t(j)*OW+i)*3;
    if(u<0||v<0||u>=W||v>=H){dst[0]=dst[1]=dst[2]=0;continue;}
    double x=rot==90?v:rot==180?w-u:rot==270?w-v:u;
    double y=rot==90?h-u:rot==180?h-v:rot==270?u:v;
    x=max(0.,x-.5);y=max(0.,y-.5);
    int a=int(x),b=int(y),c=min(a+1,w-1),d=min(b+1,h-1);
    float f=float(x-a),g=float(y-b);
    const BYTE *l=data+b*pitch,*m=data+d*pitch;
    for(int k=0;k<3;k++)dst[k]=BYTE((l[4*a+k]*(1-f)+l[4*c+k]*f)*(1-g)+(m[4*a+k]*(1-f)+m[4*c+k]*f)*g+.5f);
   }
   if(flat)flat->Unlock2D();else buf->Unlock();
   prior=last;last=stamp/1e7;
   return S_OK;
  };
  for(int count=0;!end&&last<time-0.00005;++count){
   if(count>20000)return E_FAIL;
   DWORD flags=0;LONGLONG stamp=0;ComPtr<IMFSample> frame;
   TRY(rd->ReadSample(V,0,nullptr,&flags,&stamp,&frame));
   if(flags&MF_SOURCE_READERF_ERROR)return E_FAIL;
   if(flags&MF_SOURCE_READERF_ENDOFSTREAM)end=true;
   if(flags&MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED){
    if(pending){TRY(convert(pending.Get(),pendingStamp));pending.Reset();}
    ComPtr<IMFMediaType> type;TRY(rd->GetCurrentMediaType(V,&type));
    UINT32 x,y;GUID fmt;TRY(type->GetGUID(MF_MT_SUBTYPE,&fmt));TRY(MFGetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,&x,&y));
    if(!x||!y||uint64_t(x)*y>36000000||fmt!=MFVideoFormat_RGB32)return MF_E_INVALIDMEDIATYPE;
    if(x<w||x>w+32)w=x;if(y<h||y>h+32)h=y;
    stride=(LONG)MFGetAttributeUINT32(type.Get(),MF_MT_DEFAULT_STRIDE,(UINT32)(x*4));
   }
   if(!frame)continue;
   if(stamp/1e7<time-0.00005){pending=frame;pendingStamp=stamp;continue;}
   if(pending){TRY(convert(pending.Get(),pendingStamp));pending.Reset();}
   TRY(convert(frame.Get(),stamp));
  }
  if(pending){TRY(convert(pending.Get(),pendingStamp));}
  if(last<0 || (end&&time>last+max(.25,2/fps)))return E_FAIL;
  auto& chosen=(prior>=0&&abs(time-prior)<abs(last-time))?before:now;
  memcpy(out,chosen.data(),chosen.size());return S_OK;
 }
};
API HRESULT movieOpen(const wchar_t* path, Movie** value,double* info){
 Movie* m=new Movie;HRESULT hr=m->open(path,info);if(FAILED(hr)){delete m;return hr;}*value=m;return S_OK;
}
API HRESULT movieRead(Movie* m,double time,BYTE* out,int crop){return m->sample(time,out,crop);}
API HRESULT movieReadSized(Movie* m,double time,BYTE* out,int crop,int w,int h){
 if(w<16||h<16||w>1920||h>1080)return E_INVALIDARG;
 return m->sample(time,out,crop,w,h);
}
API void movieClose(Movie* m){delete m;}