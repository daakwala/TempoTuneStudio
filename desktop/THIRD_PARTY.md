# Third-party software

The desktop app includes the following software.

- **FFmpeg 8.1.2**, licensed under the GNU Lesser General Public License, version 3 or later.
  This software uses libraries from the FFmpeg project (https://ffmpeg.org). They are used
  unchanged, as separate files in the `ffmpeg` folder that you may replace.
  Source: https://ffmpeg.org/download.html, with the build scripts at
  https://github.com/bytedeco/javacpp-presets/tree/1.5.14/ffmpeg.
  Licence: https://www.gnu.org/licenses/lgpl-3.0.html
- **Sonic**, Copyright 2010 Bill Cox, and **AndroidX Media3**, Copyright 2017 The Android Open
  Source Project, licensed under the Apache License 2.0
  (https://www.apache.org/licenses/LICENSE-2.0). `Sonic.cs` is a translation, as its header says.
- **SDL 3**, Copyright Sam Lantinga and contributors, licensed under the zlib License
  (https://www.libsdl.org/license.php).
- **Avalonia**, **FFmpeg.AutoGen**, **SDL3-CS**, **SkiaSharp**, **HarfBuzzSharp** and **.NET**,
  licensed under the MIT License (https://opensource.org/license/mit). Skia, inside SkiaSharp, is
  under the BSD 3-Clause License.
- **libdrm** and **libva**, only in the Linux version, licensed under the MIT License.
- **Archivo**, Copyright 2020 The Archivo Project Authors
  (https://github.com/Omnibus-Type/Archivo), licensed under the SIL Open Font License 1.1, which is
  in `Archivo-OFL.txt`.

Only use the standard FFmpeg builds. The ones whose names end in `-gpl` would put the whole app
under the GPL.
