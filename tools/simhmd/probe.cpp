#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cmath>
#define XR_USE_PLATFORM_WIN32
#define XR_USE_GRAPHICS_API_D3D11
#include "openxr.h"
#include "openxr_platform.h"

static XrInstance inst;
static XrSession session;
static XrSpace stage,head;
static ID3D11Device* device;
static ID3D11DeviceContext* context;
static const auto stereo=XR_VIEW_CONFIGURATION_TYPE_PRIMARY_STEREO;
static double seconds(){
    LARGE_INTEGER t,f;
    QueryPerformanceCounter(&t);QueryPerformanceFrequency(&f);
    return double(t.QuadPart)/f.QuadPart;
}
#define XR(call) do { XrResult result_=(call); if(XR_FAILED(result_)){fprintf(stderr,"%s failed %d\n",#call,result_);exit(1);} }while(0)
#define DX(call) do { HRESULT hr_=(call); if(FAILED(hr_)){fprintf(stderr,"%s failed %08lx\n",#call,hr_);exit(1);} }while(0)
static XrPath path(const char*s){XrPath p;XR(xrStringToPath(inst,s,&p));return p;}
static XrSpace reference(XrReferenceSpaceType type){
    XrReferenceSpaceCreateInfo ci{XR_TYPE_REFERENCE_SPACE_CREATE_INFO};
    ci.referenceSpaceType=type;
    ci.poseInReferenceSpace.orientation.w=1;
    XrSpace s;
    XR(xrCreateReferenceSpace(session,&ci,&s));
    return s;
}
static void printPose(const char* label,XrPosef p){
    printf(" %s=(%.3f,%.3f,%.3f) q=(%.3f,%.3f,%.3f,%.3f)",label,p.position.x,p.position.y,p.position.z,
        p.orientation.x,p.orientation.y,p.orientation.z,p.orientation.w);
}

enum Action{Grip,Aim,Trigger,Squeeze,Stick,Primary,Secondary,Thumb,Menu,Select,Count};
static XrActionSet actions;
static XrAction action[Count];
static XrSpace handSpace[2][2];
static const char* handName[]={"/user/hand/left","/user/hand/right"};
static XrPath hands[2];
static void suggest(const char* profile,bool simple=false){
    XrActionSuggestedBinding list[24];
    unsigned count=0;
    for(int h=0;h<2;h++){
        auto add=[&](Action a,const char* component){
            char full[160];
            snprintf(full,sizeof full,"%s/input/%s",handName[h],component);
            list[count++]={action[a],path(full)};
        };
        add(Grip,"grip/pose");add(Aim,"aim/pose");
        if(simple){add(Select,"select/click");add(Menu,"menu/click");}
        else {
            add(Trigger,"trigger/value");add(Squeeze,"squeeze/value");
            add(Stick,"thumbstick");add(Thumb,"thumbstick/click");
            add(Primary,h?"a/click":"x/click");add(Secondary,h?"b/click":"y/click");
            if(!h) add(Menu,"menu/click");
        }
    }
    XrInteractionProfileSuggestedBinding info{XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING};
    info.interactionProfile=path(profile);
    info.countSuggestedBindings=count;
    info.suggestedBindings=list;
    auto r=xrSuggestInteractionProfileBindings(inst,&info);
    char str[XR_MAX_RESULT_STRING_SIZE]={};
    xrResultToString(inst,r,str);
    printf("suggest %s %d %s\n",profile,r,str);
}
static void bind(bool simpleOnly){
    XrActionSetCreateInfo set{XR_TYPE_ACTION_SET_CREATE_INFO};
    strcpy(set.actionSetName,"probe"); strcpy(set.localizedActionSetName,"SimHMD probe");
    XR(xrCreateActionSet(inst,&set,&actions));
    hands[0]=path(handName[0]);hands[1]=path(handName[1]);
    const char* names[]={"grip","aim","trigger","squeeze","stick","primary","secondary","thumb","menu","select"};
    for(int i=0;i<Count;i++){
        XrActionCreateInfo info{XR_TYPE_ACTION_CREATE_INFO};
        strcpy(info.actionName,names[i]);strcpy(info.localizedActionName,names[i]);
        info.actionType=i<=Aim?XR_ACTION_TYPE_POSE_INPUT:i<=Squeeze?XR_ACTION_TYPE_FLOAT_INPUT:
            i==Stick?XR_ACTION_TYPE_VECTOR2F_INPUT:XR_ACTION_TYPE_BOOLEAN_INPUT;
        info.countSubactionPaths=2;info.subactionPaths=hands;
        XR(xrCreateAction(actions,&info,&action[i]));
    }
    if(!simpleOnly){
        suggest("/interaction_profiles/bytedance/pico4_controller");
        suggest("/interaction_profiles/bytedance/pico4s_controller");
        suggest("/interaction_profiles/bytedance/pico_ultra_controller_bd");
        suggest("/interaction_profiles/oculus/touch_controller");
    }
    suggest("/interaction_profiles/khr/simple_controller",true);
    XrSessionActionSetsAttachInfo attach{XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO};
    attach.countActionSets=1;attach.actionSets=&actions;
    XR(xrAttachSessionActionSets(session,&attach));
    for(int h=0;h<2;h++) for(int i=0;i<2;i++){
        XrActionSpaceCreateInfo ci{XR_TYPE_ACTION_SPACE_CREATE_INFO};
        ci.poseInActionSpace.orientation.w=1;
        ci.action=action[i];ci.subactionPath=hands[h];
        XR(xrCreateActionSpace(session,&ci,&handSpace[h][i]));
    }
}
static void inputs(XrTime time,bool log){
    XrActiveActionSet active{actions,XR_NULL_PATH};
    XrActionsSyncInfo sync{XR_TYPE_ACTIONS_SYNC_INFO};
    sync.countActiveActionSets=1;sync.activeActionSets=&active;
    XR(xrSyncActions(session,&sync));
    if(!log) return;
    for(int h=0;h<2;h++){
        char str[256]="none";
        XrInteractionProfileState p{XR_TYPE_INTERACTION_PROFILE_STATE};
        XR(xrGetCurrentInteractionProfile(session,hands[h],&p));
        uint32_t len;
        if(p.interactionProfile) XR(xrPathToString(inst,p.interactionProfile,sizeof str,&len,str));
        printf("%s %s",h?"right":"left",str);
        XrActionStateGetInfo query{XR_TYPE_ACTION_STATE_GET_INFO};
        query.subactionPath=hands[h];
        for(int i=0;i<2;i++){
            XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
            XR(xrLocateSpace(handSpace[h][i],stage,time,&loc));
            if((loc.locationFlags&3)==3) printPose(i?"aim":"grip",loc.pose);
            else printf(" %s=inactive",i?"aim":"grip");
        }
        for(int i=Trigger;i<=Squeeze;i++){
            query.action=action[i];
            XrActionStateFloat f{XR_TYPE_ACTION_STATE_FLOAT};
            XR(xrGetActionStateFloat(session,&query,&f));
            printf(" %s=%.3f%s",i==Trigger?"trigger":"squeeze",f.currentState,f.isActive?"":"*");
        }
        query.action=action[Stick];
        XrActionStateVector2f v{XR_TYPE_ACTION_STATE_VECTOR2F};
        XR(xrGetActionStateVector2f(session,&query,&v));
        printf(" stick=(%.3f,%.3f)%s %s=",v.currentState.x,v.currentState.y,v.isActive?"":"*",h?"AB":"XY");
        for(int i=Primary;i<Count;i++){
            query.action=action[i];
            XrActionStateBoolean b{XR_TYPE_ACTION_STATE_BOOLEAN};
            XR(xrGetActionStateBoolean(session,&query,&b));
            printf("%s%c",i==Thumb?" click=":i==Menu?" menu=":i==Select?" select=":"",b.isActive?'0'+b.currentState:'-');
        }
        puts("");
    }
}

// Immutable test cards copied to acquired images. The separate XR sign is a view-space quad.
struct Card {
    XrSwapchainSubImage sub{};
    XrSwapchainImageD3D11KHR images[16]={};
    ID3D11Texture2D* source=nullptr;
    bool fixed=false,submitted=false;
    void create(int which,int w,int h){
        XrSwapchainCreateInfo ci{XR_TYPE_SWAPCHAIN_CREATE_INFO};
        ci.usageFlags=XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT|XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT;
        fixed=which==2;
        if(fixed) ci.createFlags=XR_SWAPCHAIN_CREATE_STATIC_IMAGE_BIT;
        ci.width=w;ci.height=h;ci.format=DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
        ci.faceCount=ci.arraySize=ci.mipCount=ci.sampleCount=1;
        sub.imageRect.extent={w,h};
        XR(xrCreateSwapchain(session,&ci,&sub.swapchain));
        for(auto& image:images) image.type=XR_TYPE_SWAPCHAIN_IMAGE_D3D11_KHR;
        uint32_t count;
        XR(xrEnumerateSwapchainImages(sub.swapchain,16,&count,(XrSwapchainImageBaseHeader*)images));
        auto px=(uint32_t*)malloc(w*h*4);
        if(!px) exit(3);
        static const char* glyphs[]={"10000100001000010000100001000011111",
            "11110100011000111110101001001010001","10001100010101000100010101000110001"};
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int u=x*1000/w,v=y*1000/h;
            bool sign=which==2;
            uint32_t rgb=sign?0xffdf50:which?0x702d22:0x073f5b;
            if(!sign && (u%100<3||v%100<3)) rgb=which?0x994234:0x17607c;
            if(!sign && abs((u-500)*(u-500)+(v-500)*(v-500)-119000)<1900)
                rgb=which?0xff9770:0x61e5ff;
            int gx=sign?int(floor((u%500-110)/56.)):int(floor((u-400)/40.));
            int gy=sign?int(floor((v-150)/100.)):int(floor((v-300)/40.));
            int glyph=sign?(u<500?2:1):which;
            if(gx>=0&&gx<5&&gy>=0&&gy<7&&glyphs[glyph][gy*5+gx]=='1')rgb=sign?0x151b29:0xffffff;
            px[y*w+x]=0xff000000|(rgb>>16)|(rgb&0xff00)|((rgb&255)<<16);
        }
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=w;desc.Height=h;desc.ArraySize=desc.MipLevels=desc.SampleDesc.Count=1;
        desc.Format=(DXGI_FORMAT)ci.format;desc.Usage=D3D11_USAGE_IMMUTABLE;desc.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA data{px,(UINT)w*4,0};
        DX(device->CreateTexture2D(&desc,&data,&source));
        free(px);
    }
    void render(){
        if(fixed && submitted) return;
        submitted=true;
        uint32_t i;
        XrSwapchainImageAcquireInfo ac{XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO};
        XR(xrAcquireSwapchainImage(sub.swapchain,&ac,&i));
        XrSwapchainImageWaitInfo wait{XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO};
        wait.timeout=XR_INFINITE_DURATION;
        XR(xrWaitSwapchainImage(sub.swapchain,&wait));
        context->CopyResource(images[i].texture,source);
        XrSwapchainImageReleaseInfo rel{XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO};
        XR(xrReleaseSwapchainImage(sub.swapchain,&rel));
    }
} cards[3];

static void setup(bool simpleOnly){
    uint32_t n=0;
    XrExtensionProperties extensions[256]={};
    for(auto& e:extensions)e.type=XR_TYPE_EXTENSION_PROPERTIES;
    XR(xrEnumerateInstanceExtensionProperties(nullptr,256,&n,extensions));
    const char* enabled[3]={XR_KHR_D3D11_ENABLE_EXTENSION_NAME};
    unsigned count=1;
    for(const char* ext: {XR_BD_CONTROLLER_INTERACTION_EXTENSION_NAME,XR_BD_ULTRA_CONTROLLER_INTERACTION_EXTENSION_NAME}){
        bool supported=false;
        for(unsigned i=0;i<n;i++) if(!strcmp(extensions[i].extensionName,ext)) supported=true;
        printf("%s %s\n",ext,supported?"enabled":"absent");
        if(supported) enabled[count++]=ext;
    }
    XrInstanceCreateInfo ci{XR_TYPE_INSTANCE_CREATE_INFO};
    strcpy(ci.applicationInfo.applicationName,simpleOnly?"SimHMD Simple":"SimHMD Probe");
    ci.applicationInfo.apiVersion=XR_MAKE_VERSION(1,0,0);
    ci.enabledExtensionCount=count;ci.enabledExtensionNames=enabled;
    XR(xrCreateInstance(&ci,&inst));
    XrSystemGetInfo info{XR_TYPE_SYSTEM_GET_INFO};
    info.formFactor=XR_FORM_FACTOR_HEAD_MOUNTED_DISPLAY;
    XrSystemId sys;
    XR(xrGetSystem(inst,&info,&sys));
    XrSystemProperties props{XR_TYPE_SYSTEM_PROPERTIES};
    XR(xrGetSystemProperties(inst,sys,&props));
    printf("system %s\n",props.systemName);
    PFN_xrGetD3D11GraphicsRequirementsKHR get;
    XR(xrGetInstanceProcAddr(inst,"xrGetD3D11GraphicsRequirementsKHR",(PFN_xrVoidFunction*)&get));
    XrGraphicsRequirementsD3D11KHR req{XR_TYPE_GRAPHICS_REQUIREMENTS_D3D11_KHR};
    XR(get(inst,sys,&req));
    IDXGIFactory1* factory;
    DX(CreateDXGIFactory1(__uuidof(IDXGIFactory1),(void**)&factory));
    IDXGIAdapter* adapter;
    for(unsigned i=0;;i++){
        DX(factory->EnumAdapters(i,&adapter));
        DXGI_ADAPTER_DESC desc;
        DX(adapter->GetDesc(&desc));
        if(!memcmp(&desc.AdapterLuid,&req.adapterLuid,sizeof(LUID))) break;
        adapter->Release();
    }
    DX(D3D11CreateDevice(adapter,D3D_DRIVER_TYPE_UNKNOWN,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context));
    adapter->Release();factory->Release();
    XrGraphicsBindingD3D11KHR graphics{XR_TYPE_GRAPHICS_BINDING_D3D11_KHR};
    graphics.device=device;
    XrSessionCreateInfo sessionInfo{XR_TYPE_SESSION_CREATE_INFO,&graphics};
    sessionInfo.systemId=sys;
    XR(xrCreateSession(inst,&sessionInfo,&session));
    stage=reference(XR_REFERENCE_SPACE_TYPE_STAGE);head=reference(XR_REFERENCE_SPACE_TYPE_VIEW);
    bind(simpleOnly);
    XrViewConfigurationView views[2]={{XR_TYPE_VIEW_CONFIGURATION_VIEW},{XR_TYPE_VIEW_CONFIGURATION_VIEW}};
    XR(xrEnumerateViewConfigurationViews(inst,sys,stereo,2,&n,views));
    printf("recommended %ux%u\n",views[0].recommendedImageRectWidth,views[0].recommendedImageRectHeight);
    for(int h=0;h<2;h++) cards[h].create(h,views[h].recommendedImageRectWidth,views[h].recommendedImageRectHeight);
    cards[2].create(2,512,192);
}
int main(int argc,char**argv){
    setvbuf(stdout,nullptr,_IOFBF,8192);
    if(!getenv("VR_PATHREG_OVERRIDE")||!getenv("XR_RUNTIME_JSON")){
        fprintf(stderr,"Dot-source env.ps1 first\n");return 2;
    }
    int duration=argc>1?atoi(argv[1]):12;
    setup(argc>2&&!strcmp(argv[2],"simple"));
    bool running=false,done=false,exiting=false;
    double start=seconds(),prev=0,logAt=0,total=0,blocked=0,longest=0;
    int frames=0,samples=0,steady=0;
    double steadyTime=0,steadyMax=0;
    while(!done){
        XrEventDataBuffer event{XR_TYPE_EVENT_DATA_BUFFER};
        while(xrPollEvent(inst,&event)==XR_SUCCESS){
            if(event.type==XR_TYPE_EVENT_DATA_SESSION_STATE_CHANGED){
                auto state=((XrEventDataSessionStateChanged*)&event)->state;
                printf("session state %d\n",state);
                if(state==XR_SESSION_STATE_READY){
                    XrSessionBeginInfo begin{XR_TYPE_SESSION_BEGIN_INFO};
                    begin.primaryViewConfigurationType=stereo;
                    XR(xrBeginSession(session,&begin));running=true;start=seconds();
                }
                if(state==XR_SESSION_STATE_STOPPING){XR(xrEndSession(session));running=false;done=true;}
                if(state==XR_SESSION_STATE_EXITING||state==XR_SESSION_STATE_LOSS_PENDING) done=true;
            }
            event={XR_TYPE_EVENT_DATA_BUFFER};
        }
        if(done||seconds()-start>duration+8) break;
        if(!running){Sleep(10);continue;}
        if(!exiting&&seconds()-start>duration){XR(xrRequestExitSession(session));exiting=true;}
        XrFrameState fs{XR_TYPE_FRAME_STATE};
        XrFrameWaitInfo wait{XR_TYPE_FRAME_WAIT_INFO};
        double before=seconds();
        XR(xrWaitFrame(session,&wait,&fs));
        double t=seconds();
        if(frames++>45 && !exiting){
            total+=t-prev;blocked+=t-before;longest=fmax(longest,t-prev);samples++;
            if(prev-start>=10){steady++;steadyTime+=t-prev;steadyMax=fmax(steadyMax,t-prev);}
        }
        prev=t;
        XrFrameBeginInfo begin{XR_TYPE_FRAME_BEGIN_INFO};
        XR(xrBeginFrame(session,&begin));
        XrViewLocateInfo loc{XR_TYPE_VIEW_LOCATE_INFO};
        loc.viewConfigurationType=stereo;loc.displayTime=fs.predictedDisplayTime;loc.space=stage;
        XrViewState state{XR_TYPE_VIEW_STATE};
        XrView views[2]={{XR_TYPE_VIEW},{XR_TYPE_VIEW}};
        uint32_t n;
        XR(xrLocateViews(session,&loc,&state,2,&n,views));
        bool log=t>=logAt;
        if(log){
            logAt=t+.4;
            auto f=views[0].fov;
            printf("%.2fs period=%.3fms render=%d fovL=(%.3f,%.3f,%.3f,%.3f)",t-start,fs.predictedDisplayPeriod/1e6,fs.shouldRender,f.angleLeft,f.angleRight,f.angleUp,f.angleDown);
            printPose("L",views[0].pose);printPose("R",views[1].pose);puts("");
        }
        double located=seconds();
        inputs(loc.displayTime,log);
        if(log) fflush(stdout);
        double synced=seconds();
        XrCompositionLayerProjectionView eyes[2]={};
        XrCompositionLayerProjection projection{XR_TYPE_COMPOSITION_LAYER_PROJECTION};
        projection.space=stage;projection.viewCount=2;projection.views=eyes;
        XrCompositionLayerQuad quad{XR_TYPE_COMPOSITION_LAYER_QUAD};
        quad.space=head;quad.eyeVisibility=XR_EYE_VISIBILITY_BOTH;
        quad.pose={{0,0,0,1},{0,-.43f,-1}};quad.size={.48f,.18f};quad.subImage=cards[2].sub;
        const XrCompositionLayerBaseHeader* layers[]={(XrCompositionLayerBaseHeader*)&projection,(XrCompositionLayerBaseHeader*)&quad};
        if(fs.shouldRender){
            for(auto& c:cards)c.render();
            for(int i=0;i<2;i++){
                eyes[i].type=XR_TYPE_COMPOSITION_LAYER_PROJECTION_VIEW;
                eyes[i].pose=views[i].pose;eyes[i].fov=views[i].fov;eyes[i].subImage=cards[i].sub;
            }
        }
        XrFrameEndInfo end{XR_TYPE_FRAME_END_INFO};
        end.displayTime=loc.displayTime;end.environmentBlendMode=XR_ENVIRONMENT_BLEND_MODE_OPAQUE;
        end.layerCount=fs.shouldRender?(getenv("SIMHMD_NO_QUAD")?1:2):0;end.layers=layers;
        double rendered=seconds();
        XR(xrEndFrame(session,&end));
        double finished=seconds();
        if(finished-before>.040)
            printf("slow frame %d wait=%.2f locate=%.2f input=%.2f draw=%.2f end=%.2f ms\n",frames,(t-before)*1e3,(located-t)*1e3,(synced-located)*1e3,(rendered-synced)*1e3,(finished-rendered)*1e3);
    }
    if(samples) printf("xrWaitFrame samples=%d mean interval=%.3fms rate=%.2fHz mean blocked=%.3fms max interval=%.3fms\n",
        samples,total*1000/samples,samples/total,blocked*1000/samples,longest*1000);
    if(steady) printf("after 10s samples=%d mean interval=%.3fms rate=%.2fHz max interval=%.3fms\n",
        steady,steadyTime*1000/steady,steady/steadyTime,steadyMax*1000);
    for(auto& c:cards){xrDestroySwapchain(c.sub.swapchain);c.source->Release();}
    xrDestroySession(session);xrDestroyInstance(inst);
    context->Release();device->Release();
    return samples?0:1;
}
