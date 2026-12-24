# FM27 VR Mod

Football Manager 27 in virtual reality. Matches happen around you while you stand in your technical area. Menus appear on a large floating screen. Everything can be operated with the VR controllers.

![Both teams walking out of the tunnel past the technical area](assets/screenshots/walkout.jpg)

Made for and played on a PICO 4 Ultra through PICO Connect and SteamVR. Other SteamVR headsets should work too, but have not been tried.

## Installing

### Before you start

You need Football Manager 27 from Steam on Windows, SteamVR, and a headset that connects to it.

You also need **BepInEx**, the mod loader that starts this mod. It is a separate download and is not in the zip. If your game folder already has a `BepInEx` folder and a `winhttp.dll` next to `fm.exe`, you have it. The mod was tested with [BepInEx 6, build 793](https://builds.bepinex.dev/projects/bepinex_be), the file named `BepInEx-Unity.IL2CPP-win-x64`. BepInEx 5 does not work with this game.

### What is in the zip

Only the mod, already in the right folders. There is no installer and nothing to run.

```
BepInEx
└── plugins
    └── FM27VR
        ├── FM27VR.dll               starts the mod
        ├── FM27VR.Core.dll          the mod itself
        ├── openxr_loader.dll        connects to SteamVR
        ├── LICENSE
        └── THIRD_PARTY_NOTICES.md
```

### Steps

1. Download **[FM27VR-1.1.0.zip](https://github.com/exhilaratedguy/FM27-VR-mod/releases/download/v1.1.0/FM27VR-1.1.0.zip)**. On the [release page](https://github.com/exhilaratedguy/FM27-VR-mod/releases/latest), do not take *Source code*: that is not the mod.
2. Extract the zip. Inside is one folder named `BepInEx`.
3. Close the game and open the game folder. In Steam, right-click Football Manager 27 and choose *Manage > Browse local files*.
4. Drag the `BepInEx` folder from the zip into the game folder. Windows adds the mod to the `BepInEx` folder you already have. Your other mods stay as they are.

To check, look for this file in the game folder: `BepInEx\plugins\FM27VR\FM27VR.dll`. If it is there, the mod is installed.

If BepInEx opens a console window next to the game, you can hide it: set `Enabled = false` under `[Logging.Console]` in `BepInEx\config\BepInEx.cfg`.

## Playing

1. Start **PICO Connect** on the PC and in the headset, and connect.
2. Start **SteamVR**.
3. Start **Football Manager 27** in Steam as usual.

The game appears in the headset a few seconds after its window opens. The order of 2 and 3 does not matter: VR starts as soon as SteamVR runs. Without SteamVR the game runs flat, as if the mod were not there.

Face the direction you want to be the front and **hold B or Y** to recentre. The game's screen comes along and is straight in front of you again. You can sit or stand.

### Controls

| | |
|---|---|
| Trigger | click what the pointer touches (either hand) |
| A / X, pointing at the screen | right click |
| Stick up / down, pointing at the screen | scroll |
| Hold grip, pointing at the screen | move the screen; stick up / down resizes it. The place is remembered until you recentre |
| B / Y, short | in a match: show or hide the match panel |
| B / Y, held | recentre, and bring the screen back in front of you |
| Right stick left / right | in a match: turn |
| Left stick, not pointing at the screen | in a match: walk in your technical area. The place is remembered |
| A / X, not pointing at the screen | in a match: show or hide the pitch-side monitor |
| Hold grip, pointing at the monitor | in a match: carry the monitor |
| Click right stick | keyboard, for save names and searches |
| Click left stick | controls card |

With a real keyboard: Ctrl+F9 recentre, Ctrl+F10 match panel, Ctrl+F11 controls card, Ctrl+F12 monitor. The mouse keeps working.

### In a match

| | | |
|---|---|---|
| ![The teams lined up before kick-off](assets/screenshots/line-up.jpg) | ![An attack on the far side of the pitch](assets/screenshots/far-side.jpg) | ![Play next to the technical area, with the dugout on the right](assets/screenshots/touchline.jpg) |

These pictures show the game window on the PC, which mirrors the headset. In the headset the match bar is a separate panel.

During play, the game's match bar floats low in front of you, so you look over it at the pitch. Pages that need the whole screen, such as tactics or the team talk, open on the big screen while the stadium stays around you. The same happens between highlights.

![The pitch-side monitor next to the touchline, showing the match camera](assets/screenshots/monitor.jpg)

**The pitch-side monitor** stands next to you and shows the match camera, replays included, like the screen the staff watch on the bench. Between highlights it keeps the last picture. Point at it and hold grip to carry it anywhere in your area. While you hold it, stick up / down moves it away or closer, and left / right makes it smaller or larger. The other stick still walks or turns, so you can take the monitor with you. The place is remembered. Which camera it shows is set in the match settings below.

Match settings (the gear next to the score) that suit VR:

- **Camera:** Broadcast or any other 3D camera. It does not change where you stand, only what the pitch-side monitor shows. With *2D Classic* the players around you are flat discs, the pitch is shown on the big screen, and the frame rate halves.
- **Highlights:** Comprehensive or Full Match, to be in the stadium for longer stretches.
- **Text Scaling:** Large, if the panels are hard to read.

### Good to know

- **Leave the PC monitor on.** When Windows switches it off, the game stutters. The mod keeps it awake while you wear the headset.
- An RTX 3080 with a Ryzen 5 5600X held 90 fps at 90 Hz during a match on the PICO 4 Ultra. Short pauses happen while the game loads. If yours cannot keep up, choose 72 Hz in PICO Connect.
- If Steam shows the game on a virtual cinema screen, open the game's Properties in Steam and switch off *Use Desktop Game Theatre while SteamVR is active*.
- No sound in the headset? Start SteamVR before the game, or pick the headset as the sound output in Windows.
- Save before you quit SteamVR. The game normally carries on flat on the monitor, and VR comes back when SteamVR does.

## Settings

`Football Manager 27\BepInEx\config\fm27vr.cfg`, a text file with an explanation for every value. Edit it while the game is closed. Deleting it restores the defaults. The most useful ones:

| Setting | Default | |
|---|---|---|
| `[Technical area] EyeHeight` | 1.72 | your eye height above the grass in metres |
| `[Performance] RenderScale` | 0.8 | sharpness. Lower is faster |
| `[Performance] MaxEyePixels` | 3300000 | upper limit for the sharpness, whatever SteamVR asks for |
| `[Performance] AutoQuality` | true | lowers sharpness and shadows in small steps when the graphics card cannot keep up |
| `[Controls] SnapTurn` | true | turn in steps. `false` turns smoothly |
| `[Controls] PointerTilt` | -45 | raises (+) or lowers (-) the pointer in degrees. The default suits the PICO 4 Ultra. With another headset, try 0 if it points too low |
| `[Picture] Brightness`, `Contrast`, `Saturation` | 0.85, 1.08, 1.06 | the colours of the stadium in the headset. 1 is the game's own look, which is made for its camera high above the pitch and looks pale from the touchline |
| `[Pitch-side monitor] Visible` | true | the monitor that shows the match camera |
| `[Pitch-side monitor] PicturesPerSecond` | 45 | how often its picture is refreshed while you can see it. It stays there; only a PC that is far too slow gets a third fewer. Lower is less work |
| `[Pitch-side monitor] Shadows` | false | shadows in its picture. They can make the headset stutter |
| `[Technical area] ShowOwnManager` | false | show your manager's figure next to you |
| `[General] Enabled` | true | `false` switches VR off without uninstalling |

## Updating and removing

- **Update:** close the game, drag the `BepInEx` folder from the new zip into the game folder and let Windows replace the files. Your settings are kept.
- **Remove:** delete the folder `BepInEx\plugins\FM27VR` and the file `BepInEx\config\fm27vr.cfg`.

No game file is changed, and saved games are not touched. The mod only uses the game's own Unity code on your PC. It leaves the copy protection alone.

After a **game update**, the first start takes a few minutes longer. If the update breaks the mod, set `Enabled = false` or remove it. If Steam's *Verify integrity* or a reinstall removes it, move the files in again.

## When something is wrong

- **Nothing in the headset:** check that SteamVR shows the headset as ready. The game must be started through the normal Steam shortcut on the same PC.
- **Something else:** [report it](https://github.com/exhilaratedguy/FM27-VR-mod/issues/new/choose) and attach the log, `Football Manager 27\BepInEx\plugins\FM27VR\logs\fm27vr.log`. `fm27vr.previous.log` is the session before.

## For developers

`build.ps1` compiles `src\` into `dist\`. It needs the .NET SDK and a game folder where BepInEx has run once. `package.ps1` packs the release zip into `release\`. `tools\simhmd` is a simulated headset for SteamVR that was used to develop and test the mod without a real one.

How it works, in short: the game contains no VR support, so the mod opens its own OpenXR session on the game's Direct3D 11 device. In a match, it adds two cameras with the match camera's settings at the positions of your eyes, and stops the game's own camera from drawing. The game window is copied into the headset as a separate layer, and the controllers move the Windows mouse.

## License

[MIT](LICENSE). Parts of the VR code are based on [Vibelight Valley](https://github.com/TheBacon00/vibelight-valley) (MIT). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). This is an unofficial fan project, not affiliated with Sports Interactive or SEGA.
