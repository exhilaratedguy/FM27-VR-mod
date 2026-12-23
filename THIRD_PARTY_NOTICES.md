# Third-party components

| Component | Used how | License |
|---|---|---|
| [Vibelight Valley](https://github.com/TheBacon00/vibelight-valley) | The OpenXR session, the frame loop and the eye camera rig in `src/Core` are based on its code | MIT, text below |
| [Khronos OpenXR loader](https://github.com/KhronosGroup/OpenXR-SDK) 1.1.65 | `dist/openxr_loader.dll`, unmodified. Contains [JsonCpp](https://github.com/open-source-parsers/jsoncpp) | Used under MIT, text below |
| [BepInEx](https://github.com/BepInEx/BepInEx) 6.0.0-be.793 for Unity IL2CPP | Mod loader that runs the mod. Not included, you install it yourself | LGPL-2.1 |
| [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop) | Part of the BepInEx package (`winhttp.dll`) | LGPL-2.1 |
| [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop), [HarmonyX](https://github.com/BepInEx/HarmonyX) | Part of the BepInEx package | LGPL-3.0, MIT |
| [OpenVR SDK](https://github.com/ValveSoftware/openvr), [cJSON](https://github.com/DaveGamble/cJSON), [stb](https://github.com/nothings/stb), [Zig](https://ziglang.org) | Only for `tools/simhmd`; `bootstrap.ps1` downloads them | BSD-3-Clause, MIT, MIT or public domain, MIT |

This repository contains no code or data of Football Manager 27. The mod is compiled against libraries that BepInEx generates on your PC from your own copy of the game.

Football Manager is a trademark of its owners. This is an unofficial fan project, not affiliated with Sports Interactive or SEGA.

## Vibelight Valley

MIT License

Copyright (c) 2026 Vibelight Valley contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Khronos OpenXR loader

MIT License

Copyright (c) 2017-2026 The Khronos Group Inc.
Copyright (c) 2017-2019 Valve Corporation
Copyright (c) 2017-2019 LunarG, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## JsonCpp

MIT License

Copyright (c) 2007-2010 Baptiste Lepilleur and The JsonCpp Authors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
