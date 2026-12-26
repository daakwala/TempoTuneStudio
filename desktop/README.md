# TempoTuneStudio for desktop: preview trial

A bare window that plays a video or audio file while you change its pitch and tempo. It is a trial
of the preview only: there is no export yet. It is written in C# with Avalonia, and runs on
Windows 11 and on macOS 14 or newer. No Java is involved.

## Run it from the source

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. In a terminal, go to this folder and run `dotnet run --project App`.

To open a file straight away: `dotnet run --project App -- "/path/to/video.mp4"`

## Run it without installing anything else

Download the app for your computer from the latest **Desktop CI** run on GitHub. It is not signed,
so the system asks first:

- **Mac:** open the disk image, drag the app to Applications and open it. When macOS refuses, go to
  System Settings > Privacy & Security and choose **Open Anyway**.
- **Windows:** extract the whole archive and start `TempoTuneStudio.exe`. When Windows warns, choose
  **More info**, then **Run anyway**.

## How it works

- `MediaFile.cs` reads sound and pictures with FFmpeg, which `FFmpeg.targets` downloads.
- `SoundProcessor.cs` changes pitch and tempo with `Sonic.cs`, a translation of the code that the
  Android app uses. The tests check that its results are identical.
- `SoundOutput.cs` plays the sound with SDL.
- `PreviewPlayer.cs` shows each picture when the sound reaches it.
- `Rules.cs` holds the pitch formula and number formats, and must match the Android app's
  `PitchMath.kt` and `EditorFormat.kt`.

`dotnet test Tests` checks these without using the speakers. See `THIRD_PARTY.md` for licences.

## Known limits

- HDR video looks washed out in the preview.
- Bluetooth headphones play late, and the pictures do not allow for it.
