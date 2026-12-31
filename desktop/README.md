# TempoTuneStudio for desktop

Plays a video or audio file while you change its pitch and tempo, estimates the key of the song, and
exports the result as a video or as sound only. A video can fill the screen. Files can be chosen, opened
from other apps with "Open with", or downloaded from a link that leads straight to a media file. It is written in C# with Avalonia, and runs on
Windows 10 and 11, macOS 14 or newer and Ubuntu 22.04 or newer. No Java is involved.

## Run it from the source

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. In a terminal, go to this folder and run `dotnet run --project App`.

To open a file straight away: `dotnet run --project App -- "/path/to/video.mp4"`

## Run it without installing anything else

Download the app for your computer from the latest **Desktop CI** run on GitHub. It is not signed,
so the system asks first:

- **Mac:** open the disk image, drag the app to Applications and open it. When macOS refuses, go to
  System Settings > Privacy & Security and choose **Open Anyway**.
- **Windows:** extract the archive and start `TempoTuneStudio-Setup.exe`. When Windows warns, choose
  **More info**, then **Run anyway**. No administrator is needed, and the app can be removed in
  Settings > Apps. `installer.iss` makes this file with Inno Setup.
- **Ubuntu** (Intel or AMD processor): extract the archive, open a terminal in that folder and run
  `sudo apt install ./TempoTuneStudio-Ubuntu.deb`. To remove it: `sudo apt remove tempotunestudio`.
  `package-linux.sh` makes this file.

## How it works

- `MediaFile.cs` reads sound and pictures with FFmpeg, which `FFmpeg.targets` downloads.
- `SoundProcessor.cs` changes pitch and tempo with `Sonic.cs`, a translation of the code that the
  Android app uses. The tests check that its results are identical.
- `SoundOutput.cs` plays the sound with SDL.
- `PreviewPlayer.cs` shows each picture when the sound reaches it.
- `FullScreen.cs` lets the video fill the screen, with the timeline over it until the mouse rests.
- `Exporter.cs` saves the result. Pictures are copied unchanged and only shown at another pace. They
  are compressed again if that would give more than 60 a second, or if MP4 players may not know them.
- `KeyEstimator.cs` compares the notes that are heard with the usual mix of notes in each key.
- `Links.cs` downloads files from links to a temporary folder, which is emptied afterwards.
- `TunePad.cs` and `Waveform.cs` draw the pad for pitch and tempo and the timeline. Colours are in
  `DesktopApp.axaml` and shapes in `Styles.axaml`. Orange always means pitch and blue means tempo.
- `Rules.cs` holds the pitch formula, presets and number formats, and must match the Android app.

`dotnet test Tests` checks these without using the speakers. See `THIRD_PARTY.md` for licences.

## Known limits

- The key is an estimate for the song as a whole. Songs that change key, and closely related keys
  such as C major and A minor, are the hardest.
- HDR video looks washed out in the preview.
- Bluetooth headphones play late, and the pictures do not allow for it.
