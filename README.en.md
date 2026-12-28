# SnipasteRecorder

[简体中文](README.md) | **English**

**[Latest Windows x64 release](https://github.com/hansbill260/SnipasteRecorder/releases/latest)** · [Download the 1.7.0 portable ZIP](https://github.com/hansbill260/SnipasteRecorder/releases/download/v1.7.0/SnipasteRecorder-1.7.0-win-x64.zip)

Take screenshots, pin images above other windows, and record a desktop region with live annotations, system audio, or microphone narration. SnipasteRecorder is an independent, unofficial project built with C# and Windows Forms. It runs without Snipaste.

**The interface is currently in Simplified Chinese.** This guide includes the Chinese labels for key controls.

![Screenshot editor with a selected region, a polyline, numbered markers, an arrow and text on a simulated chart](docs/preview.png)

## Quick start

1. Download `SnipasteRecorder-1.7.0-win-x64.zip` from the release assets. Extract the whole archive and run `SnipasteRecorder.exe`. Version 1.7.0 requires Windows x64 and .NET Framework 4.8 and has been tested on Windows 11 x64.
2. **The portable ZIP includes a compact build of FFmpeg.** Keep `ffmpeg.exe` beside `SnipasteRecorder.exe` so recording works without a separate installation. Screenshots and pinned images work without FFmpeg.
3. Press **F1** for a screenshot, **Ctrl+Alt+R** to record, or **F3** to pin an image from the clipboard.

Every **F1** capture starts in **截图** (Screenshot) mode. To record instead, choose **录屏** (Record) at the top before selecting the area. You can confirm the audio settings and start recording without drawing the selection again.

![The F1 mode switch with Screenshot selected and Record beside it](docs/modes.png)

## Screenshots and pinned images

Press **F1** to freeze the desktop. Drag to select a region or press **F** to select the monitor under the pointer. Drag an edge or corner to resize the selection.

| Action | Shortcut |
| --- | --- |
| Copy the selection and close the editor | Double-click inside the selection, press **Enter**, or use **Ctrl+C** |
| Save as PNG or JPEG | **Ctrl+S** |
| Pin the current selection above other windows | **Ctrl+P** |
| Pin an image already on the clipboard | **F3** while the editor is closed |

Drag a pinned image to move it and scroll to zoom. **Shift+double-click** collapses it to a movable icon. Repeat to restore the previous zoom level. Right-click to copy, save, or restore the original size. Double-click or press **Esc** to close.

## Record a region

1. Press **Ctrl+Alt+R** or click **选择区域录制**. Drag to select at least 32 × 32 pixels. A single click or **F** selects the whole monitor. Use **R** to reselect or **S** to open the same area in the screenshot editor. Press **Esc** or right-click to cancel.
2. With the area selected, press **1** for **电脑声音** (system audio) and **2** for **麦克风** (microphone). Each key toggles its source. Both start off, and the app remembers confirmed choices.
3. Press **Enter** to start recording. The default countdown is three seconds. Click **标注** to draw while recording. Choose **收起** or **完成标注** to hide the tools and use the underlying app while your marks stay visible.
4. Click **停止** on the floating bar or press **Ctrl+Alt+R** again. This shortcut also cancels a countdown. Wait for the MP4 to finish saving.

Recordings default to the `Snipaste录屏` folder under Videos. Under **输出结果** (Output), use **更改** to choose a local folder, **播放** to play the latest recording, or **定位** to select it in File Explorer.

Under **录制设置** (Recording settings), toggle the cursor or countdown and choose 15, 25, or 30 fps. The default is 30 fps. If a 4K recording stutters, try 15 fps or select a smaller region.

## Annotate screenshots and recordings

![Annotation toolbars showing outline and fill styles, stroke width and font size](docs/toolbar.png)

Drag the dotted grip to move the toolbar. Keyboard shortcuts apply when the drawing canvas has focus.

| Tool | How to use it |
| --- | --- |
| **L** Line or polyline | Drag for a single segment. For a polyline, click the start, click each corner, then double-click the endpoint. **Enter** finishes at the last confirmed point. |
| Edit a polyline in progress | Right-click or press **Backspace** or **Ctrl+Z** to remove the last point. **Esc** cancels the polyline. In a screenshot, double-clicking finishes the line first. Double-click a blank spot again to copy. |
| **A** Arrow, **R** Rectangle, **O** Ellipse | Hold **Shift** to constrain lines and arrows or draw a square or circle. Choose **空心** (outline) or **实心** (filled) for rectangles and ellipses. |
| Freehand and markup | **P** Pen, **H** Highlighter, **N** Numbered markers, **E** Eraser. **M** Mosaic is available for screenshots only. |
| **T** Text | Click to type or edit existing text. Drag text to move it. **Enter** confirms, **Shift+Enter** inserts a line break, and **Esc** cancels the edit. |
| **V** Pointer | Move annotations in screenshots or pass clicks through to the underlying app during recording. |
| History | **Ctrl+Z** undoes, **Ctrl+Y** or **Ctrl+Shift+Z** redoes, and **Ctrl+Delete** clears all marks. |

**Hover and scroll** anywhere over **粗细** (stroke width) or **字号** (font size). No click is needed, even while typing. On the canvas, scroll while drawing or immediately afterward to resize the latest line, polyline, arrow, pen stroke, highlight, or outline. Do this before starting another mark or switching tools. One undo reverses a series of width adjustments. Filled shapes have no adjustable outline.

## Recording and privacy

- The app captures a **fixed screen region**. Other windows and notifications that cover it can appear in the video. The dim overlay and green border sit outside the region. Windows may omit protected content. Locking the session or changing the display configuration ends recording.
- Live annotations become part of the video. Undoing or clearing them affects future frames only. The app asks Windows to exclude the recording controls and annotation toolbar from capture.
- Windows WASAPI captures the default playback and recording devices selected at the start. System audio includes other apps and notifications. Restart recording after switching devices. Headphones help reduce microphone echo.
- FFmpeg runs locally and writes H.264 video to MP4. With audio enabled, it writes one 48 kHz stereo AAC track. If both sources are enabled, they are mixed equally. With both off, the file has no audio track.
- The screenshot editor holds the frozen desktop in memory and exports the selected region. The app does not upload captures. Settings are stored in `%LOCALAPPDATA%\SnipasteRecorder\settings.txt`.

## Tray, startup and shortcut conflicts

Closing the panel leaves the app running in the system tray. To switch versions or exit completely, right-click its tray icon and choose **退出录屏助手**. Only one instance runs at a time.

**随 Windows 启动** (Start with Windows) is off by default. Enabling it starts the app in the tray at sign-in without recording. Turn it off before moving the executable, then enable it again from the new location.

If another app already owns a shortcut, use the panel or tray menu. To give SnipasteRecorder **F1** and **F3**, exit the conflicting app and restart SnipasteRecorder.

## Build and test

Open PowerShell 5.1 or later in the repository root. The build uses the 64-bit C# compiler included with .NET Framework.

```powershell
.\build.ps1
.\bin\SnipasteRecorder.exe
```

GitHub's source archives omit the executables. To record from a local build, put `ffmpeg.exe` from the portable ZIP in `bin`, or supply a [Windows build of FFmpeg](https://ffmpeg.org/download.html#build-windows) with `gdigrab`, `libx264`, `aac`, and the MP4 `hybrid_fragmented` flag. The app checks its own directory first, then common installation folders and `PATH`.

To check the FFmpeg executable and recording shortcut, exit the running app first.

```powershell
(Start-Process .\bin\SnipasteRecorder.exe -ArgumentList '/check' -PassThru -Wait).ExitCode
```

Exit code `0` means both checks passed, `2` means FFmpeg was not found, and `4` means **Ctrl+Alt+R** was unavailable. This check skips encoding and **F1**/**F3** registration.

For media tests, put full builds of `ffmpeg.exe` and `ffprobe.exe` on `PATH`. The interactive tests briefly record a test window. Keep it unobstructed and leave the pointer outside it.

| PowerShell command | Coverage |
| --- | --- |
| `.\tests\InkSmoke.ps1 -CompileOnly` | Compile the live annotation test without opening a window or recording. |
| `.\tests\AudioSmoke.ps1` | Check all four audio combinations with synthetic video and audio. |
| `.\tests\smoke.ps1` | Record a changing color swatch and verify the encoded video. Add `-MockMix` for synthetic mixed audio. |
| `.\tests\InkSmoke.ps1` | Record annotations and test undo, redo and pointer mode. Add `-Overlap` to check toolbar exclusion and polyline editing. |

The [tests directory](tests/) also contains C# checks for the annotation model, recording controls, panel layout, screenshot editor, pinned images, and toolbar wheel targets. Compile each check with the files in `src` and select its test class as the entry point.

## License

SnipasteRecorder is available under the [MIT License](LICENSE). The bundled FFmpeg 9.1 executable includes libx264 and is licensed under the GNU GPL v2 or later. Download `FFmpeg-9.1-x264-source.zip` from the [same release](https://github.com/hansbill260/SnipasteRecorder/releases/tag/v1.7.0) for the corresponding source, patches and build instructions. Snipaste is a separate third-party application and is not included.
