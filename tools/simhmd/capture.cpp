#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <cstdio>
#include <cmath>
#include "openvr.h"
#define STB_IMAGE_WRITE_IMPLEMENTATION

#include "stb_image_write.h"
using namespace vr;
#define CHECK(call) do { HRESULT hr=(call); if(FAILED(hr)){fprintf(stderr,"%s: %08lx\n",#call,hr);return false;} }while(0)

static unsigned char srgb(unsigned short half){
    if(half&0x8000) return 0;
    int e=half>>10;
    float f=ldexpf((half&1023)+(e?1024:0),(e?e:1)-25);
    return (unsigned char)(255*fminf(1,f<.0031308f?12.92f*f:1.055f*powf(f,1/2.4f)-.055f)+.5f);
}
static bool stage(ID3D11Device*d,ID3D11DeviceContext*c,ID3D11ShaderResourceView*view,ID3D11Texture2D*&staging){
    ID3D11Resource*r;
    view->GetResource(&r);
    D3D11_TEXTURE2D_DESC desc;
    static_cast<ID3D11Texture2D*>(r)->GetDesc(&desc);

    desc.BindFlags=desc.MiscFlags=0;
    desc.Usage=D3D11_USAGE_STAGING;
    desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;

    CHECK(d->CreateTexture2D(&desc,nullptr,&staging));
    c->CopyResource(staging,r);
    r->Release();
    return true;
}
static bool save(ID3D11DeviceContext*c,ID3D11Texture2D*staging,const char*path){
    D3D11_TEXTURE2D_DESC desc;
    staging->GetDesc(&desc);
    printf("%s %ux%u DXGI %d\n",path,desc.Width,desc.Height,desc.Format);
    D3D11_MAPPED_SUBRESOURCE map;
    CHECK(c->Map(staging,0,D3D11_MAP_READ,0,&map));
    int w=desc.Width,h=desc.Height;
    unsigned char* pixels=(unsigned char*)malloc(w*h*3);
    if(!pixels) return false;
    for(int y=0;y<h;y++){
        auto src=(unsigned char*)map.pData+y*map.RowPitch;
        auto dst=pixels+y*w*3;
        for(int x=0;x<w;x++){
            switch(desc.Format){
                case DXGI_FORMAT_R16G16B16A16_FLOAT:
                case DXGI_FORMAT_R16G16B16A16_TYPELESS:
                    for(int i=0;i<3;i++) *dst++=srgb(((unsigned short*)src)[4*x+i]);
                    break;
                case DXGI_FORMAT_B8G8R8A8_UNORM:
                case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
                case DXGI_FORMAT_B8G8R8A8_TYPELESS:
                    for(int i=2;i>=0;i--) *dst++=src[4*x+i];
                    break;
                case DXGI_FORMAT_R8G8B8A8_UNORM:
                case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
                case DXGI_FORMAT_R8G8B8A8_TYPELESS:
                    for(int i=0;i<3;i++) *dst++=src[4*x+i];
                    break;
                default: fprintf(stderr,"Unsupported mirror format\n");return false;
            }
        }
    }
    c->Unmap(staging,0);

    int ok=stbi_write_png(path,w,h,3,pixels,w*3);
    free(pixels);
    return ok;
}
static bool capture(IVRSystem*sys,char**argv){
    int32_t idx=-1;
    sys->GetDXGIOutputInfo(&idx);
    IDXGIFactory1* factory;
    CHECK(CreateDXGIFactory1(__uuidof(IDXGIFactory1),(void**)&factory));
    IDXGIAdapter* adapter;
    CHECK(factory->EnumAdapters(idx<0?0:idx,&adapter));
    ID3D11Device*d;
    ID3D11DeviceContext*c;
    CHECK(D3D11CreateDevice(adapter,D3D_DRIVER_TYPE_UNKNOWN,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&d,nullptr,&c));
    adapter->Release();factory->Release();
    ID3D11ShaderResourceView* v[2]={};
    auto comp=VRCompositor();
    bool ok=true;
    for(int i=0;i<2;i++){
        auto err=comp->GetMirrorTextureD3D11((EVREye)i,d,(void**)&v[i]);
        if(err||!v[i]){fprintf(stderr,"Mirror eye %d error %d\n",i,err);ok=false;break;}
    }
    Sleep(120);
    // Queue both GPU reads before spending time compressing either eye.
    ID3D11Texture2D* pair[2]={};
    for(int i=0;ok && i<2;i++) ok=stage(d,c,v[i],pair[i]);
    c->Flush();
    for(int i=0;i<2;i++){
        if(ok) ok=save(c,pair[i],argv[i+1]);
        if(pair[i]) pair[i]->Release();
        if(v[i]) comp->ReleaseMirrorTextureD3D11(v[i]);
    }
    c->Release(); d->Release();
    return ok;
}
int main(int argc,char**argv){
    bool hold=argc==3&&!strcmp(argv[1],"--hold");
    bool check=argc==2&&!strcmp(argv[1],"--ready");
    if(!check && argc!=3){fprintf(stderr,"capture.exe left.png right.png\n");return 2;}
    if(!getenv("VR_PATHREG_OVERRIDE")){fprintf(stderr,"Dot-source env.ps1 first\n");return 2;}
    EVRInitError err;
    auto sys=VR_Init(&err,hold?VRApplication_Overlay:VRApplication_Background);
    if(!sys){fprintf(stderr,"OpenVR init: %s\n",VR_GetVRInitErrorAsEnglishDescription(err));return 1;}
    char serial[128]={};
    sys->GetStringTrackedDeviceProperty(0,Prop_SerialNumber_String,serial,sizeof serial);
    TrackedDevicePose_t poses[3]={};
    sys->GetDeviceToAbsoluteTrackingPose(TrackingUniverseStanding,0,poses,3);
    bool ok=!strcmp(serial,"SIMHMD-01") && poses[0].bPoseIsValid && VRCompositor();
    if(check){
        uint32_t w,h;
        sys->GetRecommendedRenderTargetSize(&w,&h);
        printf("%s %ux%u %.1f Hz standing Y=%.3f universe=%llu calibration=%d controllers=%d,%d\n",
            serial,w,h,sys->GetFloatTrackedDeviceProperty(0,Prop_DisplayFrequency_Float),
            poses[0].mDeviceToAbsoluteTracking.m[1][3],sys->GetUint64TrackedDeviceProperty(0,Prop_CurrentUniverseId_Uint64),
            VRChaperone()->GetCalibrationState(),poses[1].bPoseIsValid,poses[2].bPoseIsValid);
        ok=ok&&poses[1].bPoseIsValid&&poses[2].bPoseIsValid&&
           VRChaperone()->GetCalibrationState()==ChaperoneCalibrationState_OK;
        printf("activity=%d proximitySensor=%d\n",sys->GetTrackedDeviceActivityLevel(0),
            sys->GetBoolTrackedDeviceProperty(0,Prop_ContainsProximitySensor_Bool));
    } else if(hold){
        char key[96];
        snprintf(key,sizeof key,"Local\\SimHMD-stop-%lu",strtoul(argv[2],nullptr,10));
        HANDLE ev=OpenEventA(SYNCHRONIZE,FALSE,key);
        if(!ev||strcmp(serial,"SIMHMD-01")) return 3;
        VREvent_t event;
        bool done=false;
        while(!done && WaitForSingleObject(ev,100)==WAIT_TIMEOUT){
            while(sys->PollNextEvent(&event,sizeof event)){
                if(event.eventType==VREvent_Quit){sys->AcknowledgeQuit_Exiting();done=true;}
            }
        }
        CloseHandle(ev);
    } else if(ok) ok=capture(sys,argv);
    VR_Shutdown();
    return ok?0:1;
}

