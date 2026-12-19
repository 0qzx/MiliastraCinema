// Media Foundation H.264 MP4 writer for the preview video. Windows 10/11 ship the encoder;
// Windows N editions may not, in which case writerOpen fails and the tool falls back to a PNG sequence.
#define NOMINMAX
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mferror.h>
#include <wrl/client.h>
#include <cstring>
using Microsoft::WRL::ComPtr;
#define TRY(x) do{HRESULT hr_=(x); if(FAILED(hr_))return hr_;}while(0)
#define API extern "C" __declspec(dllexport)

struct Writer {
 ComPtr<IMFSinkWriter> sink;
 DWORD stream = 0;
 LONGLONG time = 0, step = 0;
 int w = 0, h = 0;
 bool co = false, mf = false;
 ~Writer() { sink.Reset(); if (mf) MFShutdown(); if (co) CoUninitialize(); }
 HRESULT open(const wchar_t* path, int W, int H, int fps, int kbps) {
  auto hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
  co = SUCCEEDED(hr); if (!co && hr != RPC_E_CHANGED_MODE) return hr;
  TRY(MFStartup(MF_VERSION)); mf = true;
  w = W; h = H; step = 10000000LL / fps;
  TRY(MFCreateSinkWriterFromURL(path, nullptr, nullptr, &sink));
  ComPtr<IMFMediaType> out, in;
  TRY(MFCreateMediaType(&out));
  TRY(out->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
  TRY(out->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264));
  TRY(out->SetUINT32(MF_MT_AVG_BITRATE, UINT32(kbps) * 1000));
  TRY(out->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive));
  TRY(MFSetAttributeSize(out.Get(), MF_MT_FRAME_SIZE, W, H));
  TRY(MFSetAttributeRatio(out.Get(), MF_MT_FRAME_RATE, fps, 1));
  TRY(MFSetAttributeRatio(out.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
  TRY(sink->AddStream(out.Get(), &stream));
  TRY(MFCreateMediaType(&in));
  TRY(in->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video));
  TRY(in->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32));
  TRY(in->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive));
  TRY(MFSetAttributeSize(in.Get(), MF_MT_FRAME_SIZE, W, H));
  TRY(MFSetAttributeRatio(in.Get(), MF_MT_FRAME_RATE, fps, 1));
  TRY(MFSetAttributeRatio(in.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1));
  TRY(in->SetUINT32(MF_MT_DEFAULT_STRIDE, UINT32(W * 4)));   // positive stride: rows are top-down
  TRY(sink->SetInputMediaType(stream, in.Get(), nullptr));
  return sink->BeginWriting();
 }
 // bgra: top-down rows, 4 bytes per pixel
 HRESULT frame(const unsigned char* bgra) {
  DWORD size = DWORD(w) * h * 4;
  ComPtr<IMFMediaBuffer> buf; ComPtr<IMFSample> sample;
  TRY(MFCreateMemoryBuffer(size, &buf));
  BYTE* dst = nullptr;
  TRY(buf->Lock(&dst, nullptr, nullptr));
  memcpy(dst, bgra, size);
  buf->Unlock();
  TRY(buf->SetCurrentLength(size));
  TRY(MFCreateSample(&sample));
  TRY(sample->AddBuffer(buf.Get()));
  TRY(sample->SetSampleTime(time));
  TRY(sample->SetSampleDuration(step));
  TRY(sink->WriteSample(stream, sample.Get()));
  time += step;
  return S_OK;
 }
};

API int writerOpen(const wchar_t* path, int w, int h, int fps, int kbps, Writer** out) {
 *out = nullptr;
 if (w <= 0 || h <= 0 || (w & 1) || (h & 1) || fps < 1 || fps > 60) return E_INVALIDARG;
 auto x = new Writer;
 HRESULT hr = x->open(path, w, h, fps, kbps);
 if (FAILED(hr)) { delete x; return hr; }
 *out = x; return S_OK;
}
API int writerFrame(Writer* x, const unsigned char* bgra) { return x ? x->frame(bgra) : E_POINTER; }
API int writerClose(Writer* x, int finish) {
 if (!x) return S_OK;
 HRESULT hr = finish ? x->sink->Finalize() : S_OK;
 delete x;
 return hr;
}
