# Android

The client builds and runs on Android as a test build. It is not released: there is no APK to download, and the one you
build holds no game files. It was tried on an emulator (x86_64, Android 15) and not yet on a real phone, so read the
numbers here as a guide.

What works: login, character select, towns and fields, windows, touch controls ([touch-controls.md](touch-controls.md)), the
phone's own keyboard, a real keyboard and a game pad. What does not yet: some windows are still the desktop's own, small for a
finger (a tap is a mouse click there).

## What the phone needs

- Android 8 or newer, 64-bit ARM, Vulkan 1.1 or newer.
- About 16 GB free: 14 GB of game data, the app (120 to 135 MB) and 0.7 GB of caches made at the first start. A phone
  whose GPU cannot read desktop textures keeps converted ones too, up to 1 GB (see below).
- 6 GB of memory or more is advised.
- No keyboard: the phone's own opens for every text field. With a Bluetooth or USB keyboard connected it stays closed. A pad
  if you like one better than the touch controls.

## Build it

1. **The tools**: the Android SDK (platform 36, build-tools, NDK 29, platform-tools), a JDK 17, Python 3 with scons, and
   what `engine/build.sh` asks for.
2. **The engine source and editor**: `engine/build.sh <work> all` fetches Godot, applies `engine/patches` and builds the
   Linux editor and its GodotSharp folder.
3. **The Android templates**, in `<work>/godot`, once for each `arch` (`arm64`, `x86_64`; the second is for emulators)
   and each `target` (`template_debug`, `template_release`):

   ```sh
   export ANDROID_HOME=<sdk> JAVA_HOME=<jdk 17> GODOT_VERSION_STATUS=stable
   python3 misc/scripts/install_swappy_android.py     # once: the frame pacing library, without it scons stops
   scons platform=android arch=arm64 target=template_debug production=yes module_mono_enabled=yes etcpak_export_templates=yes
   cd platform/android/java && ./gradlew generateGodotMonoTemplates
   ```

   `etcpak_export_templates=yes` keeps the converter for the textures ([Textures](#textures)) in the app. For the debug
   symbols of a release library add `debug_symbols=yes` and keep the `.so` in `platform/android/java/lib/libs` before
   gradle packs it. The object files and the packing take about 17 GB; the templates are what is needed later.
4. **The engine folder** for the export: the editor (`godot.linuxbsd.editor.x86_64.mono`), its `GodotSharp/`, the two
   templates from `<work>/godot/bin` (`android_monoDebug.apk` as `android_debug.apk`, `android_monoRelease.apk` as
   `android_release.apk`), and an empty file `._sc_` (it keeps the editor's settings in this folder). In
   `editor_data/editor_settings-4.8.tres` set `export/android/android_sdk_path`, `export/android/java_sdk_path` and
   `export/android/debug_keystore`.
5. **The export**:

   ```sh
   tools/release/export.sh android <engine folder> <out folder>
   ```

   gives `<out folder>/MS2Godot.apk`, signed with the debug keystore. `MS2_ANDROID_MODE=release` makes the release build and
   reads the keystore from `GODOT_ANDROID_KEYSTORE_RELEASE_PATH`, `_USER` and `_PASSWORD`. A keystore or its password never
   goes into the repository.

## Put it on the phone with your own game data

Turn on USB debugging on the phone, connect it, and:

```sh
F=/sdcard/Android/data/org.ms2godot.client/files
adb install -r MS2Godot.apk
adb shell am start -n org.ms2godot.client/com.godot.game.GodotAppLauncher   # the first start makes the app's folder
adb shell am force-stop org.ms2godot.client
adb shell mkdir -p $F/Data $F/nifxml
adb push <your client>/Data/. $F/Data/              # 14 GB
adb push external/nifxml/nif.xml $F/nifxml/nif.xml
```

If the game says it finds no data although the push went through, make the files readable for it:
`adb shell chmod -R a+rX $F/Data $F/nifxml`.

`GfxDebug.m2d` and `.m2h` are not needed. Uninstalling the app deletes this folder, the game data included.

## Start it

Start it from the app list. The first start prepares the game once and takes long (about 10 minutes on the emulator): keep the
phone on power and the screen on. Later starts take under a minute.

Servers are added on the first page (Add). For a server on the PC the phone is connected to, run
`adb reverse tcp:<port> tcp:<port>` for the login port and each game port, and use 127.0.0.1.

For a pad, turn on the game pad in the game's options.

## Send a log

The app writes no log file; Android keeps the log:

```sh
adb logcat -G 16M; adb logcat -c                    # then start the game and do what goes wrong
adb logcat -d > ms2godot-log.txt                    # after it went wrong, or after the app closed
adb shell dumpsys meminfo org.ms2godot.client > ms2godot-memory.txt     # while it runs
adb exec-out screencap -p > ms2godot-screen.png
```

Name the phone, its Android version and its GPU with it. The log holds messages of other apps as well: read it through
before you post it, or keep only the game's own lines with `adb logcat -d -s godot:V DOTNET:V DEBUG:V AndroidRuntime:E`.

`wrong maximal instruction length of instruction ...` in it means a method too large for the phone's compiler: see
[stack-frames.md](stack-frames.md).

## Textures

The game's textures are BC1 to BC3 (DXT), which nearly every desktop GPU reads and most phone GPUs do not. The client asks
the GPU. If it reads them, nothing changes. If not, each texture is converted to ETC2, which every Vulkan phone reads,
the first time it is used: same size in memory as the original. The result is kept in the app's private folder
(`textures/`, up to 1 GiB, the longest unused go first; one town takes about 40 MB), so later loads only read it. User
interface pictures are not affected: they are uncompressed on every system.

To see this path on a desktop, set `MS2_NO_BC=1` in a build with the test hooks. Desktop GPUs seldom read ETC2, so the
engine expands it there: the picture is the phone's, the memory is not.

## Settings a phone starts with

Where nothing is stored yet, a phone or a tablet starts with these. All are ordinary settings; what you choose wins, and
Reset in the options goes back to these values.

| Setting | On a phone |
|---|---|
| Graphic quality | the second lowest at most: simple shadows, the fewest effect particles |
| Resolution scale | FSR quality up to 1200 lines, FSR performance above, so the 3D scene is drawn at 700 to 800 lines |
| Frame rate limit | 60 |
| Shadows of the night lamps | off |
| Ray tracing | never available |

`MS2_PHONE=1` gives a desktop build with the test hooks the same start values. If a phone is still too slow, check
that the HDR option (the bloom) is off, then set the resolution scale one step lower.

## Forward+ or Mobile

The app uses the engine's Forward+ renderer, the same as on a desktop. The engine's Mobile renderer costs less on a phone's
GPU, and leaves this out:

| Effect | On Mobile |
|---|---|
| Bloom (the HDR option) | missing: it is computed on the picture, which Mobile keeps where a compute pass cannot write |
| Glow of selected and quest objects | missing, same reason |
| Outline of the target | missing, same reason |
| Heat shimmer | missing, same reason |
| Depth of field | missing, same reason |
| Colour conversion | drawn, by another way: the picture is as bright as on Forward+ |
| Many additive effects over each other | can come out brighter: the engine patch that limits each layer as the original did is for Forward+ |
| FSR | the scale works, the FSR filter does not: plain bilinear, so softer |
| Lights | at most 8 point and 8 spot lights on one mesh |
| Water, ground marks of skills, screen brightness | their shaders build for Mobile; not compared by eye |

All of the game's shaders build for Mobile. To try it, set `renderer/rendering_method.mobile="mobile"` in
`game/project.godot` before the export. On a desktop, add `--rendering-method mobile`.

Forward+ stays the choice until a real phone has been measured. Try the settings above first: they cost less of the look.

## Memory

Measured on the emulator, not on a phone (`dumpsys meminfo`, TOTAL PSS, in MiB):

| Where | Before | Now |
|---|---|---|
| A town, offline | 2214 | 1396 to 1420 |
| A town on a server, just entered | 2892 | 1710 |
| The same after a fight | | 1723 |
| The same 10 minutes later | | 1716 |

Changing maps adds to it. Two big towns on a server with all their npcs, 30 seconds after each change of map, two runs of
the build of 2026-12-25: 2244 and 2266 in the first town, 2164 and 2282 in the second, 2361 and 2464 back in the first.

The largest cut is engine patch 0047: the engine kept a parsed copy of every shader, about 770 MiB, and now parses a
shader when a pipeline first needs it. What is left in a town is about half native memory (Mono, the caches of the
graphics driver, fonts, shader sources) and half the managed heap (game tables, packs, models, the Flash runtime).
The emulator's graphics driver takes part of this for itself; a phone's driver will take another amount.
