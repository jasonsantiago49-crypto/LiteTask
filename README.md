# LiteTask

A lightweight look-alike of the Windows 11 Task Manager that doesn't eat your PC.

## Why we made it

We run long local AI jobs: image and video generation, model runs and renders that go for hours on our own GPUs. We wanted to keep an eye on the machine the whole time, but the Windows Task Manager kept getting in the way. Left open for hours, it stalls and freezes and holds on to CPU, memory and even GPU time, which are the exact resources the AI job needs.

So we built one specifically to watch the system without competing with the work. It looks and acts like the Task Manager you already know, but uses roughly a tenth of the CPU and doesn't touch the graphics card to draw itself.

| | Windows Task Manager | LiteTask |
|---|---|---|
| CPU (one core, Performance page open) | ~21% | ~2% |
| Memory | ~250 MB | ~100 MB |
| Uses the GPU to draw | yes | no |

*Measured on one Windows 11 PC with two NVIDIA cards. Your numbers will vary.*

## Download

Grab **`LiteTask.exe`** from the [latest release](../../releases/latest) and run it. Nothing to install, and it works on any 64-bit Windows 10 or 11 PC.

- `LiteTask.exe` (about 48 MB) runs on its own.
- `LiteTask-small.exe` (about 0.3 MB) needs the free [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) installed first.

Windows SmartScreen may warn you the first time because the file isn't code-signed. Click **More info → Run anyway**, or build it yourself from source (below).

## What's in it

- **Processes**: Apps, Background processes and Windows processes, grouped by program, with the same yellow-to-orange heat colours. Search by name, publisher or PID.
- **Performance**: CPU, Memory, every disk, one combined Network entry you can expand to see each adapter, and every NVIDIA GPU.
  - Each view has a **Top 5** box showing which programs use the most of it.
  - **Drag and drop** the items on the left to put the ones you care about at the top. The order is remembered.
  - The list shrinks to fit the window and only scrolls when it can't fit.
- **App history**, **Startup apps** (turn them on or off), **Users**, **Details** and **Services** (start, stop, restart).
- Right-click menus: End task, End process tree, Efficiency mode, priority, suspend/resume, open file location, and more.
- Light and dark themes that follow Windows, update speed, always on top, and restart as administrator.

### Look exactly like Task Manager

Under **Settings → Window management**, tick **Look like Windows Task Manager**. The title bar then says "Task Manager" and uses the icon from your own copy of Windows.

## Why it's lighter

- It reads every process in one system call each tick, rather than many separate queries.
- It draws with plain GDI, not Direct3D, so it never wakes the graphics card.
- GPU numbers come straight from the NVIDIA driver (NVML).
- Nothing is measured while the window is minimised.

## Limits

- GPU stats need an NVIDIA card and driver. AMD and Intel graphics don't show yet.
- The per-app Network column shows 0 for now. The overall network graphs are real.
- App history only covers the time since LiteTask was opened.
- Ctrl+Shift+Esc still opens the Windows Task Manager.
- Some actions (services, other users' processes) need **Settings → Restart as administrator**.

## Settings file

Settings are saved in `settings.json` next to the exe. If that folder isn't writable (for example Program Files), they go to `%LOCALAPPDATA%\LiteTask\settings.json` instead.

## Build from source

You'll need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
```

## License

[MIT](LICENSE). Free for anyone to use, change and share.

LiteTask isn't made by or affiliated with Microsoft. Windows and Task Manager are Microsoft trademarks.
