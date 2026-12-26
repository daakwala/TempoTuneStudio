# TempoTuneStudio for desktop: preview trial

A bare window that plays a video or audio file while you change its pitch and tempo. It is a trial
of the preview only: there is no export yet.

## Run it on a Mac

1. Open Terminal and go to this folder.
2. Run `./gradlew run`. The first time takes a few minutes, while it downloads what it needs.

It needs Java 17 or newer. Android Studio includes one; if Terminal says that it cannot find Java,
run this first, in the same window:

    export JAVA_HOME="/Applications/Android Studio.app/Contents/jbr/Contents/Home"

To open a file straight away: `./gradlew run --args="/path/to/video.mp4"`

## Run it on Windows 11

Download `TempoTuneStudio-trial-Windows` from the latest **Desktop CI** run on GitHub and install it.
It is not signed, so Windows shows a warning: choose **More info**, then **Run anyway**.

## How it works

- `MediaFile.kt` reads sound and pictures with FFmpeg.
- `SoundProcessor.kt` changes pitch and tempo with `Sonic.java`, the code the Android app uses.
- `PreviewPlayer.kt` plays the sound, and shows each picture when the sound reaches it.
- The pitch formula and the number formats are compiled from the Android app's own files.

`./gradlew test` checks these without using the speakers. See `THIRD_PARTY.md` for licences.

## Known limits

- HDR video looks washed out in the preview.
- Bluetooth headphones play late, and the pictures do not allow for it.
