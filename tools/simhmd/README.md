# SimHMD for SteamVR on Windows x64

This machine has a built, windowless OpenVR driver and two native D3D11 tools. No driver installation or registration is needed. The simulated display is a 4320 × 2160 virtual panel. Each eye has a 2160 × 2160 viewport, 52° outer, 45° inner, 50° up and down, identity distortion and a 64 mm IPD. The default head height is 1.70 m. Proximity stays asserted while connected.

## Run

Use a fresh Windows PowerShell window. If script execution is restricted, open one with `powershell.exe -NoProfile -ExecutionPolicy Bypass`. This applies only to that process. Leave Steam running. The simulator requires exclusive use of the SteamVR IPC session and refuses to start over an existing server.

```powershell
Set-Location tools\simhmd
.\start-sim.ps1
. .\env.ps1
.\capture.exe --ready
$test = Start-Process .\probe.exe -ArgumentList '30' -PassThru -RedirectStandardOutput "$PWD\state\live.txt" -WindowStyle Hidden
Start-Sleep -Seconds 4
.\send.ps1 '{"head":{"pos":[0.2,1.8,-0.1],"ypr":[30,-10,0]},"left":{"trigger":0.75,"stick":[0.6,-0.4],"buttons":["x","menu"]},"right":{"buttons":["a","b"]},"over_ms":500}'
Start-Sleep -Seconds 1
.\capture.exe out_left.png out_right.png
Get-Content .\state\live.txt -Tail 6
$test.WaitForExit()
.\stop-sim.ps1
```

Use `.\start-sim.ps1 -Hz 72 -Size 2304` for another rate and square recommended target. Choices are 72 or 90 Hz and 512 through 8192 pixels per eye, subject to SteamVR and GPU limits. The physical viewport remains fixed. For an exit code from a separate process use `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\start-sim.ps1`. Success is 0. Startup checks the serial, calibrated chaperone, both controllers, valid head pose and compositor connection. Run `.\verify.ps1` with SteamVR stopped for the automated 22-second test including startup, pose and action assertions, both PNGs and shutdown.

For another OpenXR scene app, skip the probe and launch the app as a child of the shell where you dot-sourced env.ps1. An existing process cannot inherit the new environment. Launching via a running Steam client can also lose it. Use one scene app at a time. Close it before stopping. The hidden capture.exe --hold client owns an OpenVR overlay session with no visible overlay. Stop checks the recorded server executable, PID, creation time and driver event before releasing that session. An active scene can keep SteamVR alive after this. Stop does not kill other clients.

## Process environment

Dot-source `. .\env.ps1` in every client shell and close that shell when done. With ROOT equal to this directory and RUNTIME equal to C:\Program Files (x86)\Steam\steamapps\common\SteamVR, the five values are

```text
VR_PATHREG_OVERRIDE=ROOT\state\openvrpaths.vrpath
VR_CONFIG_PATH=ROOT\state\config
VR_LOG_PATH=ROOT\state\logs
VR_OVERRIDE=RUNTIME
XR_RUNTIME_JSON=RUNTIME\steamxr_win64.json
```

Valve's [path registry implementation](https://github.com/ValveSoftware/openvr/blob/89a78f2224fae83a99334ee87609be92daed17f1/src/vrcore/vrpathregistry_public.cpp) reads the override file, including its external_drivers list. The runtime, config and log [environment names](https://github.com/ValveSoftware/openvr/blob/89a78f2224fae83a99334ee87609be92daed17f1/src/vrcore/vrpathregistry_public.h) take precedence over corresponding directory entries. The path registry points only to the local driver. No vrpathreg adddriver or system OpenXR runtime change is used. SIMHMD_ACTIVE, SIMHMD_SIZE and SIMHMD_HZ are for startup only.

Startup regenerates the local settings and standing universe 28777 with a 6 m square play area. Home, desktop monitor launch, dashboard launch, Steam overlays, theater auto-show, notifications, screenshot shortcuts, mirror window and Windows power-scheme override are disabled. Direct launch of vrserver bypasses the normal startup/update, tutorial and setup UI. No monitor, dashboard or setup window was observed. Steam's background client and SteamVR web helpers can still connect. IPC, Steam and OS caches are shared. These overrides isolate SteamVR paths, not the entire OS. No registry or power settings are edited by these scripts.

## UDP control

Send one UTF-8 JSON object per datagram to 127.0.0.1 port 28777, up to 4096 bytes. No acknowledgements. Other local processes can also send commands. Omitted fields keep their values. A supplied buttons array replaces that hand's pressed set. Use [] to release all buttons. Pose units are metres and degrees in a right-handed standing space with +Y up, -Z forward. Yaw, pitch and roll apply around Y, X and Z in that order. Positive yaw turns left. The driver interpolates position, shortest angular changes per axis and analog values with smoothstep over 0–60000 ms. Buttons and connection state change immediately. Sway adds small head offsets without overwriting the base pose.

```powershell
.\send.ps1 '{"left":{"pos":[-0.4,1.4,-0.6],"ypr":[15,5,0],"connected":true,"trigger":0.75,"grip":0.6,"stick":[0.6,-0.4],"buttons":["x","y","menu","stick"]},"right":{"trigger":0.85,"grip":0.55,"stick":[-0.5,0.7],"buttons":["a","b","stick"]}}'
.\send.ps1 '{"sway":true}'
.\send.ps1 '{"left":{"connected":false}}'
.\send.ps1 '{"sway":false,"head":{"pos":[0,1.7,0],"ypr":[0,0,0]},"left":{"connected":true,"buttons":[],"trigger":0,"grip":0,"stick":[0,0]},"right":{"buttons":[],"trigger":0,"grip":0,"stick":[0,0]},"over_ms":500}'
```

Triggers and grip range from 0 to 1. Each stick axis ranges from -1 to 1. Touch follows presses and analog motion. Haptics and skeleton components are registered, with no physical feedback or articulated finger simulation. No lens aberration, streaming, latency, tracking noise or velocity prediction is simulated.

## Verified on 2026-12-23 with SteamVR 2.19.7

The executable uses Khronos OpenXR.Loader 1.0.10.2 x64, OpenXR 1.0, D3D11 on the runtime-selected adapter, STAGE space, two projection views and a separate VIEW-space quad. The default run suggests all profiles below and enables ByteDance extensions only if advertised.

| Suggested interaction profile | Observed result |
| --- | --- |
| /interaction_profiles/bytedance/pico4_controller | -22 XR_ERROR_PATH_UNSUPPORTED |
| /interaction_profiles/bytedance/pico4s_controller | -22 XR_ERROR_PATH_UNSUPPORTED, speculative path |
| /interaction_profiles/bytedance/pico_ultra_controller_bd | -22 XR_ERROR_PATH_UNSUPPORTED |
| /interaction_profiles/oculus/touch_controller | XR_SUCCESS, current on both hands |
| /interaction_profiles/khr/simple_controller | XR_SUCCESS, current on both hands when suggested alone |

Neither XR_BD_controller_interaction nor XR_BD_ultra_controller_interaction was advertised. The [Khronos registry](https://github.com/KhronosGroup/OpenXR-SDK/blob/24a1f2b92d212501a2b1b8d30ffd53abf55fcfa8/specification/registry/xr.xml) lists pico_ultra_controller_bd for Ultra. The driver reports Pico, PICO 4S, pico_hmd and pico_controller. The tracking driver name is simhmd. Local PICO 4S resources include the supplied remappings and left/right render models. Resource references are redirected locally. The one added input is left /input/menu/click. The stock profile provides /input/system/click instead, which SteamVR consumed and which could trigger a screenshot with the trigger held. The simulator keeps the system component unpressed. Do not rely on menu support on the physical headset. Physical PICO equivalence was not tested.

For Touch, prefix each suffix with /user/hand/left or /user/hand/right as applicable.

| Hand | Exact suffix | UDP field |
| --- | --- | --- |
| Both | /input/grip/pose and /input/aim/pose | pos and ypr, with profile-dependent offsets |
| Both | /input/trigger/value | trigger |
| Both | /input/squeeze/value | grip |
| Both | /input/thumbstick | stick vector |
| Both | /input/thumbstick/click | buttons includes stick |
| Left | /input/x/click and /input/y/click | x and y |
| Left | /input/menu/click | menu, simulator addition |
| Right | /input/a/click and /input/b/click | a and b |

`.\probe.exe 8 simple` suggests only Simple. Both hands supplied /input/grip/pose, /input/aim/pose, /input/select/click via trigger and /input/menu/click via X on left and A on right. Grip and aim offsets differ from Touch. An asterisk or dash in the probe means an inactive action.

Selected output from state\probe.txt and the readiness check follows. The initial eyes were at X ±0.032, Y 1.700 and Z 0. The final midpoint matches the UDP target (0.2, 1.8, -0.1).

```text
SIMHMD-01 2160x2160 90.0 Hz standing Y=1.700 universe=28777 calibration=1 controllers=1,1
activity=1 proximitySensor=1
21.65s period=11.111ms render=1 fovL=(-0.908,0.785,0.873,-0.873) L=(0.172,1.800,-0.084) q=(-0.084,0.258,0.023,0.962) R=(0.228,1.800,-0.116) q=(-0.084,0.258,0.023,0.962)
left /interaction_profiles/oculus/touch_controller grip=(-0.375,1.395,-0.506) q=(0.087,0.130,-0.011,0.988) aim=(-0.400,1.400,-0.600) q=(0.043,0.130,-0.006,0.991) trigger=0.750 squeeze=0.600 stick=(0.600,-0.400) XY=11 click=1 menu=1 select=-
right /interaction_profiles/oculus/touch_controller grip=(0.500,1.303,-0.603) q=(0.044,0.000,0.000,0.999) aim=(0.500,1.300,-0.700) q=(0.000,0.000,0.000,1.000) trigger=0.850 squeeze=0.550 stick=(-0.500,0.700) AB=11 click=1 menu=- select=-
xrWaitFrame samples=1588 mean interval=13.450ms rate=74.35Hz mean blocked=1.058ms max interval=459.114ms
after 10s samples=1030 mean interval=11.640ms rate=85.91Hz max interval=311.117ms
```

The 90 Hz target is **not a stable 90 Hz delivery guarantee**. The first summary measures successive xrWaitFrame returns after skipping the initial 46 frames. Long stalls were in xrEndFrame, also seen without the quad. At 72 Hz and 2304 × 2304 the runtime reported 13.889 ms, with 56.16 Hz measured over the short Simple test in state\simple72.txt. Sway changed Y to 1.797 and 1.796, then back to 1.800 when disabled. Disconnect/reconnect changed valid controller poses from 1,1 to 0,1 and back.

IVRCompositor::GetMirrorTextureD3D11 supplied 3240 × 3240 RGBA8 typeless mirror textures on this PC. Both reads are queued before PNG encoding. They are separate calls and are not guaranteed frame-atomic. state\left.png shows the blue L, state\right.png the rust R, and both contain the yellow XR quad. The mirror resolution is independent of the application render target. The test did not launch or attach to the game.

## Rebuild and audit

```powershell
.\bootstrap.ps1
.\build.ps1
.\verify.ps1
.\hash.ps1 after
```

Bootstrap downloads portable Zig 0.14.1, OpenVR headers and client library, OpenXR SDK headers, the official NuGet loader, cJSON and stb_image_write into .toolchain. It reads PICO Connect's installed resources. Generated assets, local builds, logs and toolchain are ignored by Git. Run build with no simulator running. Zig's MinGW C++ ABI passes large return objects differently from MSVC. The build generates a local header with explicit result pointers for GetPose and ComputeDistortion. An early unadapted driver crashed the isolated server. The corrected build passed repeated starts and graceful exits. If SteamVR blocks the driver following a crash, inspect state\logs\vrserver.txt before retrying.

Before the first run, `.\hash.ps1 before` enumerated all files in Steam\config, %LOCALAPPDATA%\openvr and C:\Program Files\PICO Connect. After shutdown the two sorted manifests state\before.sha256 and state\after.sha256 matched for all 729 files. Both manifest SHA-256 values were 8139064C0CE4E10799846AE86C84A9F84C9EF871746AD5798A7FA21E00DB70EC. The check covers file contents and paths. It does not instrument third-party registry activity. An independent future Steam or PICO update can change that baseline. Archive the baseline before taking a fresh one.
