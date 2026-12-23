#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <winsock2.h>
#include <windows.h>
#include <cmath>
#include <cstring>
#include <cstdio>
#include "driver_abi.h"
#include "cJSON.h"
using namespace vr;

static double now() {
    LARGE_INTEGER t,f;
    QueryPerformanceCounter(&t);
    QueryPerformanceFrequency(&f);
    return double(t.QuadPart)/f.QuadPart;
}
static int setting(const char* key,int fallback,int lo,int hi) {
    char buf[32]={};
    DWORD n=GetEnvironmentVariableA(key,buf,sizeof buf);
    int v=n && n<sizeof buf ? atoi(buf):0;
    return v>=lo && v<=hi ? v : fallback;
}

// A timing-only virtual panel. No HWND or physical output is needed.
struct Display final : IVRDisplayComponent, IVRVirtualDisplay {
    int hz=90, size=2160;
    HANDLE timer=nullptr;
    double epoch=0;
    void GetWindowBounds(int32_t*x,int32_t*y,uint32_t*w,uint32_t*h) override {
        *x=*y=-12000; *w=4320; *h=2160;
    }
    bool IsDisplayOnDesktop() override {return false;}
    bool IsDisplayRealDisplay() override {return false;}
    void GetRecommendedRenderTargetSize(uint32_t*w,uint32_t*h) override {*w=*h=size;}
    void GetEyeOutputViewport(EVREye eye,uint32_t*x,uint32_t*y,uint32_t*w,uint32_t*h) override {
        *x=eye==Eye_Left?0:2160; *y=0; *w=*h=2160;
    }
    void GetProjectionRaw(EVREye eye,float*l,float*r,float*t,float*b) override {
        *l=eye==Eye_Left?-1.279942f:-1.f;
        *r=eye==Eye_Left?1.f:1.279942f;
        *t=-1.191754f; *b=1.191754f;
    }
    DistortionCoordinates_t* ComputeDistortion(DistortionCoordinates_t*out,EVREye,float u,float v) override {
        *out={{u,v},{u,v},{u,v}};
        return out;
    }
    bool ComputeInverseDistortion(HmdVector2_t*out,EVREye,uint32_t,float u,float v) override {
        *out={{u,v}}; return true;
    }
    void Present(const PresentInfo_t*,uint32_t) override {}
    void WaitForPresent() override {
        double frames=(now()-epoch)*hz;
        LARGE_INTEGER due;
        due.QuadPart=-1-(LONGLONG)((floor(frames)+1-frames)*1e7/hz);
        if(timer && SetWaitableTimer(timer,&due,0,nullptr,nullptr,FALSE))
            WaitForSingleObject(timer,30);
        else Sleep(1);
    }
    bool GetTimeSinceLastVsync(float*s,uint64_t*n) override {
        double frames=(now()-epoch)*hz;
        *n=(uint64_t)frames;
        *s=float((frames-*n)/hz);
        return true;
    }
} display;

static bool sway;
static auto field=cJSON_GetObjectItemCaseSensitive;
struct Ramp {
    double start=0,target=0,t0=0,duration=0;
    double get(double time) const {
        if(duration<=0 || time>=t0+duration) return target;
        double u=fmax(0,(time-t0)/duration);
        return start+(target-start)*u*u*(3-2*u);
    }
    void set(cJSON* val,double time,double seconds,double low,double high,bool angle=false) {
        if(!cJSON_IsNumber(val)||!std::isfinite(val->valuedouble)) return;
        start=get(time);
        target=fmax(low,fmin(high,val->valuedouble));
        if(angle) target=start+remainder(target-start,360.);
        t0=time;
        duration=seconds;
    }
};
static const char* names[]={"head","left","right"};
static const char* serials[]={"SIMHMD-01","SIMHMD-L","SIMHMD-R"};
struct Device final : ITrackedDeviceServerDriver {
    int side;
    TrackedDeviceIndex_t id=k_unTrackedDeviceIndexInvalid;
    Ramp pos[3],ypr[3],analog[4];
    bool connected=true,buttons[4]={};
    VRInputComponentHandle_t click[4]={},touch[5]={},axis[4]={},prox=0;
    Device(int s):side(s){
        pos[0].target=s==1?-.3:s==2?.3:0;
        pos[1].target=s?1.25:1.7;
        pos[2].target=s?-.45:0;
    }
    void update(cJSON* obj,double t,double d) {
        if(!cJSON_IsObject(obj)) return;
        auto at=[&](const char*key,int i){return cJSON_GetArrayItem(field(obj,key),i);};
        for(int i=0;i<3;i++) {
            pos[i].set(at("pos",i),t,d,-100,100);
            ypr[i].set(at("ypr",i),t,d,-36000,36000,true);
        }
        auto c=field(obj,"connected");
        if(cJSON_IsBool(c)) connected=cJSON_IsTrue(c);
        analog[0].set(field(obj,"trigger"),t,d,0,1);
        analog[1].set(field(obj,"grip"),t,d,0,1);
        for(int i=0;i<2;i++) analog[i+2].set(at("stick",i),t,d,-1,1);
        auto list=field(obj,"buttons");
        if(cJSON_IsArray(list)) {
            const char* keys[]={side==1?"x":"a",side==1?"y":"b","stick","menu"};
            memset(buttons,0,sizeof buttons);
            cJSON* item;
            cJSON_ArrayForEach(item,list) if(cJSON_IsString(item))
                for(int i=0;i<4;i++) buttons[i]|=!strcmp(item->valuestring,keys[i]);
        }
    }
    DriverPose_t* GetPose(DriverPose_t*out) override {
        *out=pose();
        return out;
    }
    DriverPose_t pose() {
        double t=now();
        DriverPose_t p={};
        p.qWorldFromDriverRotation.w=p.qDriverFromHeadRotation.w=1;
        p.poseIsValid=p.deviceIsConnected=connected;
        p.result=connected?TrackingResult_Running_OK:TrackingResult_Uninitialized;
        double a[3];
        for(int i=0;i<3;i++){p.vecPosition[i]=pos[i].get(t); a[i]=ypr[i].get(t);}
        if(!side && sway){
            p.vecPosition[0]+=.009*sin(1.37*t);
            p.vecPosition[1]+=.004*sin(1.8*t);
            p.vecPosition[2]+=.006*sin(.95*t);
            a[0]+=1.3*sin(.82*t); a[1]+=.7*sin(1.45*t); a[2]+=.4*sin(.93*t);
        }
        // Intrinsic Y-X-Z rotations, right handed, -Z forward.
        double k=3.141592653589793/360, cy=cos(k*a[0]),sy=sin(k*a[0]),
            cx=cos(k*a[1]),sx=sin(k*a[1]),cz=cos(k*a[2]),sz=sin(k*a[2]);
        p.qRotation={cy*cx*cz+sy*sx*sz,cy*sx*cz+sy*cx*sz,
                     sy*cx*cz-cy*sx*sz,cy*cx*sz-sy*sx*cz};
        return p;
    }
    EVRInitError Activate(uint32_t index) override {
        auto pr=VRProperties();
        auto h=pr->TrackedDeviceToPropertyContainer(index);
        auto in=VRDriverInput();
        pr->SetStringProperty(h,Prop_ManufacturerName_String,"Pico");
        pr->SetStringProperty(h,Prop_ModelNumber_String,side?"PICO 4S Controller":"PICO 4S");
        pr->SetStringProperty(h,Prop_SerialNumber_String,serials[side]);
        pr->SetStringProperty(h,Prop_ControllerType_String,side?"pico_controller":"pico_hmd");
        pr->SetStringProperty(h,Prop_InputProfilePath_String,side?
            "{simhmd}/input/pico_4s_controller_profile.json":"{simhmd}/input/pico_hmd_profile.json");
        if(!side){
            pr->SetBoolProperty(h,Prop_HasDisplayComponent_Bool,true);
            pr->SetBoolProperty(h,Prop_HasVirtualDisplayComponent_Bool,true);
            pr->SetBoolProperty(h,Prop_IsOnDesktop_Bool,false);
            pr->SetBoolProperty(h,Prop_ReportsTimeSinceVSync_Bool,true);
            pr->SetFloatProperty(h,Prop_UserIpdMeters_Float,.064f);
            pr->SetFloatProperty(h,Prop_DisplayFrequency_Float,(float)display.hz);
            pr->SetFloatProperty(h,Prop_SecondsFromVsyncToPhotons_Float,.005f);
            pr->SetUint64Property(h,Prop_CurrentUniverseId_Uint64,28777);
            pr->SetBoolProperty(h,Prop_ContainsProximitySensor_Bool,true);
            pr->SetStringProperty(h,Prop_ExpectedControllerType_String,"pico_controller");
            in->CreateBooleanComponent(h,"/proximity",&prox);
            in->CreateBooleanComponent(h,"/input/system/click",&click[3]);
            HmdMatrix34_t eye={{{1,0,0,-.032f},{0,1,0,0},{0,0,1,0}}}, right=eye;
            right.m[0][3]=.032f;
            VRServerDriverHost()->SetDisplayEyeToHead(index,eye,right);
        } else {
            bool left=side==1;
            pr->SetInt32Property(h,Prop_ControllerRoleHint_Int32,left?TrackedControllerRole_LeftHand:TrackedControllerRole_RightHand);
            pr->SetStringProperty(h,Prop_RenderModelName_String,left?
                "{simhmd}pico_4s_leftcontroller":"{simhmd}pico_4s_rightcontroller");
            const char* ctrl[]={left?"x":"a",left?"y":"b","joystick","trigger","grip"};
            for(int i=0;i<5;i++){
                char path[80];
                snprintf(path,sizeof path,"/input/%s/touch",ctrl[i]);
                in->CreateBooleanComponent(h,path,&touch[i]);
                if(i<3){
                    snprintf(path,sizeof path,"/input/%s/click",ctrl[i]);
                    in->CreateBooleanComponent(h,path,&click[i]);
                }
            }
            // Preserve the PICO system component, but avoid SteamVR's global
            // screenshot/dashboard shortcuts when testing an app's menu action.
            if(left) {
                VRInputComponentHandle_t system;
                in->CreateBooleanComponent(h,"/input/system/click",&system);
                in->CreateBooleanComponent(h,"/input/menu/click",&click[3]);
            }
            const char* paths[]={"/input/trigger/value","/input/grip/value","/input/joystick/x","/input/joystick/y"};
            for(int i=0;i<4;i++) in->CreateScalarComponent(h,paths[i],&axis[i],VRScalarType_Absolute,
                i<2?VRScalarUnits_NormalizedOneSided:VRScalarUnits_NormalizedTwoSided);
            VRInputComponentHandle_t dummy;
            in->CreateHapticComponent(h,"/output/haptic",&dummy);
            in->CreateSkeletonComponent(h,left?"/input/skeleton/left":"/input/skeleton/right",
                left?"/skeleton/hand/left":"/skeleton/hand/right","/pose/raw",VRSkeletalTracking_Estimated,nullptr,0,&dummy);
        }
        id=index;
        return VRInitError_None;
    }
    void tick(){
        if(id==k_unTrackedDeviceIndexInvalid) return;
        auto p=pose();
        VRServerDriverHost()->TrackedDevicePoseUpdated(id,p,sizeof p);
        auto in=VRDriverInput();
        if(!side){in->UpdateBooleanComponent(prox,connected,0);return;}
        double t=now();
        for(int i=0;i<4;i++){
            in->UpdateScalarComponent(axis[i],connected?(float)analog[i].get(t):0,0);
            if(click[i]) in->UpdateBooleanComponent(click[i],connected&&buttons[i],0);
        }
        for(int i=0;i<5;i++){
            bool on=i<3?buttons[i]:analog[i-3].get(t)>.01;
            if(i==2) on|=fabs(analog[2].get(t))+fabs(analog[3].get(t))>.01;
            in->UpdateBooleanComponent(touch[i],connected&&on,0);
        }
    }
    void* GetComponent(const char* name) override {
        if(!side && !strcmp(name,IVRDisplayComponent_Version)) return (IVRDisplayComponent*)&display;
        if(!side && !strcmp(name,IVRVirtualDisplay_Version)) return (IVRVirtualDisplay*)&display;
        return nullptr;
    }
    void Deactivate() override {id=k_unTrackedDeviceIndexInvalid;}
    void EnterStandby() override {}
    void DebugRequest(const char*,char*out,uint32_t n) override {if(n) *out=0;}
} devices[]={0,1,2};

struct Provider final : IServerTrackedDeviceProvider {
    SOCKET sock=INVALID_SOCKET;
    HANDLE stop=nullptr;
    EVRInitError Init(IVRDriverContext* ctx) override {
        VR_INIT_SERVER_DRIVER_CONTEXT(ctx);
        // Never present devices to a server launched outside the isolated scripts.
        if(!setting("SIMHMD_ACTIVE",0,1,1)) return VRInitError_Driver_Failed;
        WSADATA data;
        if(WSAStartup(MAKEWORD(2,2),&data)) return VRInitError_Driver_Failed;
        sock=socket(AF_INET,SOCK_DGRAM,IPPROTO_UDP);
        sockaddr_in a={};
        a.sin_family=AF_INET; a.sin_port=htons(28777); a.sin_addr.s_addr=htonl(INADDR_LOOPBACK);
        u_long nb=1;
        if(bind(sock,(sockaddr*)&a,sizeof a)||ioctlsocket(sock,FIONBIO,&nb)){
            VRDriverLog()->Log("simhmd cannot bind 127.0.0.1:28777");
            return VRInitError_Driver_Failed;
        }
        char key[96];
        snprintf(key,sizeof key,"Local\\SimHMD-stop-%lu",GetCurrentProcessId());
        stop=CreateEventA(nullptr,FALSE,FALSE,key);
        display.epoch=now();
        display.hz=setting("SIMHMD_HZ",90,60,144);
        display.size=setting("SIMHMD_SIZE",2160,512,8192);
        display.timer=CreateWaitableTimerExW(nullptr,nullptr,2,TIMER_ALL_ACCESS);
        if(!stop||!display.timer) return VRInitError_Driver_Failed;
        for(int i=0;i<3;i++)
            if(!VRServerDriverHost()->TrackedDeviceAdded(serials[i],i?TrackedDeviceClass_Controller:TrackedDeviceClass_HMD,&devices[i]))
                return VRInitError_Driver_Failed;
        return VRInitError_None;
    }
    void Cleanup() override {
        closesocket(sock); WSACleanup();
        if(stop) CloseHandle(stop);
        if(display.timer) CloseHandle(display.timer);
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
    }
    const char*const* GetInterfaceVersions() override {return k_InterfaceVersions;}
    void RunFrame() override {
        // The lifetime client waits on stop and releases its OpenVR session.
        for(int n=0;n<32;n++){
            char buf[4097];
            int len=recv(sock,buf,sizeof buf-1,0);
            if(len<0) break;
            buf[len]=0;
            auto root=cJSON_ParseWithOpts(buf,nullptr,1);
            if(!root) continue;
            auto s=field(root,"sway");
            if(cJSON_IsBool(s)) sway=cJSON_IsTrue(s);
            if(cJSON_IsTrue(field(root,"quit"))){
                // The same request the SteamVR window sends when the user closes SteamVR.
                VREvent_Data_t none={};
                VRServerDriverHost()->VendorSpecificEvent(0,VREvent_DriverRequestedQuit,none,0);
            }
            auto ms=field(root,"over_ms");
            double d=cJSON_IsNumber(ms)?fmin(60,fmax(0,ms->valuedouble/1000)):0,t=now();
            for(int i=0;i<3;i++) devices[i].update(field(root,names[i]),t,d);
            cJSON_Delete(root);
        }
        for(auto& dev:devices) dev.tick();
        VREvent_t event;
        while(VRServerDriverHost()->PollNextEvent(&event,sizeof event)) {}
    }
    bool ShouldBlockStandbyMode() override {return true;}
    void EnterStandby() override {}
    void LeaveStandby() override {}
} provider;
extern "C" __declspec(dllexport) void* HmdDriverFactory(const char*name,int*error){
    if(!strcmp(name,IServerTrackedDeviceProvider_Version)) return &provider;
    if(error) *error=VRInitError_Init_InterfaceNotFound;
    return nullptr;
}
