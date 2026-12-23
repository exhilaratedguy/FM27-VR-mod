const fs = require("node:fs"), path = require("node:path");
const {VR_OVERRIDE:runtime,VR_CONFIG_PATH:config,VR_LOG_PATH:log,VR_PATHREG_OVERRIDE:reg}=process.env;
for (const [actual,expected] of [[config,'config'],[log,'logs'],[reg,'openvrpaths.vrpath']]) {
  if(actual!==path.join(__dirname,'state',expected)) throw Error('Invalid isolated path');
}
for (const dir of [config,log]) fs.mkdirSync(dir,{recursive:true});
function write(file,obj) { fs.writeFileSync(file,JSON.stringify(obj,null,2)); }
write(reg,{jsonid:'vrpathreg',version:1,runtime:[runtime],config:[config],log:[log],
  external_drivers:[path.join(__dirname,'simhmd')]});
const settings = {
  direct_mode:{count:0,enable:false},
  steamvr:{
    forcedDriver:'simhmd',activateMultipleDrivers:false,requireHmd:true,
    enableHomeApp:false,setInitialDefaultHomeApp:false,showLegacyMirrorView:false,mirrorView:0,
    startMonitorFromAppLaunch:false,startCompositorFromAppLaunch:true,
    startDashboardFromAppLaunch:false,startOverlayAppsFromDashboard:false,
    enableSafeMode:false,neverKillProcesses:true,showFloor:false,ipd:.064,ipdHUD:false,
    motionSmoothing:false,supersampleManualOverride:true,supersampleScale:1,
    preferredRefreshRate:Number(process.env.SIMHMD_HZ),allowTrackingScreenRecording:false,
    sendSystemButtonToAllApps:true
  },
  driver_simhmd:{enable:true,blocked_by_safe_mode:false},
  dashboard:{enableDashboard:false,allowSteamOverlays:false,allowVRGamepadUI:false,
    autoShowGameTheater:false,webUI:false,enableWindowView:false},
  notifications:{DoNotDisturb:true},
  userinterface:{screenshots:false,HidePopupsWhenStatusMinimized:true,vrmCheckForSteam:false},
  power:{overrideWindowsPowerScheme:false,autoLaunchSteamVROnButtonPress:false,
    pauseCompositorOnStandby:false,powerOffOnExit:false,turnOffScreensTimeout:86400},
  collisionBounds:{CollisionBoundsColorGammaA:0,enableDriverBoundsImport:false}
};
for(const name of fs.readdirSync(path.join(runtime,'drivers'))) settings['driver_'+name]={enable:false};
write(path.join(config,'steamvr.vrsettings'),settings);
const floor=[[-4,0,-4],[-4,0,4],[4,0,4],[4,0,-4]];
const origin={translation:[0,0,0],yaw:0};
write(path.join(config,'chaperone_info.vrchap'),{jsonid:'chaperone_info',version:5,
  universes:[{universeID:'28777',standing:origin,seated:origin,play_area:[6,6],time:"",
    collision_bounds:floor.map((a,i)=>{
      const b=floor[(i+1)%4], up=p=>[p[0],2.5,p[2]];
      return [a,up(a),up(b),b];
    })}]});
