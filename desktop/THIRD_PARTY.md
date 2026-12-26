# Third-party software

The desktop app includes the following software.

- **FFmpeg 8.1.2**, licensed under the GNU Lesser General Public License, version 3 or later.
  This software uses libraries from the FFmpeg project (https://ffmpeg.org). It is used unchanged,
  as separate library files that you may replace. Source: https://ffmpeg.org/download.html, with the
  build scripts at https://github.com/bytedeco/javacpp-presets/tree/1.5.14/ffmpeg.
  Licence: https://www.gnu.org/licenses/lgpl-3.0.html
- **JavaCPP 1.5.14**, Copyright Samuel Audet, licensed under the Apache License 2.0.
- **Sonic**, Copyright 2010 Bill Cox, and **AndroidX Media3**, Copyright 2017 The Android Open
  Source Project, licensed under the Apache License 2.0. `Sonic.java` was changed as its header says.
- **Compose Multiplatform**, **Kotlin** and **Skia**, licensed under the Apache License 2.0 and,
  for Skia, the BSD 3-Clause License.

Apache License 2.0: https://www.apache.org/licenses/LICENSE-2.0

Only use the standard FFmpeg builds. The ones whose names end in `-gpl` would put the whole app
under the GPL.
