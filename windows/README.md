# Windows desktop build

This source adds a Windows WPF build that reads names and shell icons from the current user's Desktop and the Public Desktop. When play starts, icon sprites animate from their Explorer positions into a centered brick wall along the top of the screen. The desktop items themselves are not moved. The toolbar can switch the game window between connected displays; each play session covers one display's work area. The app manifest enables Per-Monitor V2 DPI awareness.

The setup panel lets the player choose a random or specific desktop icon for the round ball, choose cxk, 大肥鱼, or 奶娃 for the catcher, pick 1 to 5 balls, and select Easy, Normal, Hard, or Extreme difficulty. When a round starts, the desktop icons fly up into the brick wall and the ball then rests in the catcher's hands: the player can move the character freely to pick the launch position, and the ball only leaves the hand on a left click or Space. The same hold applies after a ball is lost. All balls of the round are launched together; a life is only lost when every ball has fallen off the screen. 奶娃 also plays a laugh clip whenever it catches the ball. The characters animate in idle, movement, and catch states. During a round, opening settings lets the player replace the catcher and ball icon while preserving the current stage, score, and lives; difficulty changes apply to the next round. Each stage picks a new brick layout from eight visually distinct arrangements (grid, staggered wall, deep V, wide wave, diamond, double arch, diagonal staircase, and scattered rows), without repeating the previous stage's layout. Each game has five stages, with ball speed and brick hit points increasing as stages advance. During play, a left click on the game area or Space activates a 2× ball speed boost for 1.5 seconds. Repeated clicks or key presses refresh the timer without stacking additional speed. Pressing the 开挂 toolbar button, pressing the right mouse button, or pressing `F1` during play triggers a five-second assist: every ball is caught no matter where the catcher stands, and each ball is steered toward the nearest live brick. The assist then goes on a 15-second cooldown; the toolbar shows a live countdown for both the active window and the cooldown. `F1` is used instead of a letter key because Chinese IMEs swallow letter keys at the system level, so the window never receives them (`Z` is still accepted when no IME is active). The ball-icon setting remains independent from character selection.

## Build and run

Requirements: Windows 10/11 and the .NET 8 SDK with the Windows Desktop workload (WPF and Windows Forms screen enumeration are both used).

## App icon

`IconBreaker/Assets/app.ico` holds seven sizes (16/24/32/48/64/128/256) as BMP frames, so Explorer, the taskbar and WPF all render it correctly. The project embeds it as the executable icon (`<ApplicationIcon>`) and uses it for the window (`Icon="Assets/app.ico"`). `icon-256.png` is the flat PNG used by the web preview favicon.

## Check for updates

The setup panel ends with a line showing the current version plus a 检查更新 button. Clicking it calls the GitHub Releases API for the configured repository:

- newer release → asks for confirmation, downloads `IconBreaker-win-x64.zip`, extracts it, then a temporary PowerShell script waits for the app to exit, mirrors the new files over the install folder with `robocopy` and relaunches the game;
- same version → "已是最新版本";
- failure → the reason is shown in the panel and the game keeps running.

Six seconds after startup the app also checks silently and only leaves a hint in the panel, so play is never interrupted. Only public release metadata is fetched; nothing is uploaded.

Update source lives in `IconBreaker/UpdateService.cs` (`DefaultOwner`, `DefaultRepo`). A fork can skip recompiling by placing an `update.json` next to the executable — see `update.example.json` in the repo root.

Release conventions the updater depends on: tags look like `v1.2.3`, the asset is named `IconBreaker-win-x64.zip`, `IconBreaker.exe` sits at the archive root, and `<Version>` in the csproj matches the tag.

From PowerShell in this directory:

```powershell
dotnet run --project .\IconBreaker\IconBreaker.csproj
```

`dotnet run` may leave a console window behind; the app attempts to minimize the attached console when it starts. For the cleanest launch, build the windowed executable, then open it from File Explorer so no terminal remains behind the transparent game layer:

```powershell
dotnet build .\IconBreaker\IconBreaker.csproj
```

Then double-click `IconBreaker\bin\Debug\net8.0-windows\IconBreaker.exe` in File Explorer.

To publish a self-contained x64 folder:

```powershell
dotnet publish .\IconBreaker\IconBreaker.csproj -c Release -r win-x64 --self-contained true
```

The published files are under `IconBreaker\bin\Release\net8.0-windows\win-x64\publish`.

## Safety and behavior

- The app reads desktop file and shortcut names and obtains their shell icons locally.
- It does not open, move, rename, delete, or upload those items.
- Starting a game presents a window over the selected display's work area; closing it reveals the original desktop. The taskbar remains outside the game window.
- A per-pixel transparent game window reveals the current desktop composition, including Wallpaper Engine, instead of loading the static wallpaper path from the registry.
- The app attempts to minimize its attached `dotnet` console; launching the built windowed executable from File Explorer avoids keeping a terminal behind the transparent layer.
- At game start, Explorer's desktop icon list is temporarily hidden so the animated game sprites do not appear duplicated. Closing/restarting the game restores the icon list. The actual files and saved icon positions are not changed.
- Up to 48 file-backed desktop entries are matched to Explorer's UI Automation names and positions; one is selected as the ball and the rest become bricks. Shell-only items such as Recycle Bin may not match a file path. If Explorer UI Automation is unavailable, the app falls back to a generated grid.
- The ball is rendered from a locally retrieved Windows Shell icon. The catcher is a character sprite selected independently. During a round, the Settings button opens an apply-and-continue overlay; character and ball icon changes take effect immediately and preserve the round. The serve overlays after losing a ball or clearing a stage also apply the selected character and ball icon when continuing. Difficulty changes apply when starting the next round.
- Character frames are packaged under `IconBreaker\Assets\characters`. The `cxk-ball` folder includes the original project's MIT license and attribution; the `deepseek-whale` folder contains transparent idle, move, and catch sprites generated from the user's supplied front, side, and back character images; `naiwa-chatpet` ships project-authored renders normalized onto a 420×560 canvas, with a 16-frame catch animation sampled from a 64-frame source.
- The `naiwa-chatpet` frames were matted, cropped and ground-aligned from the author's own renders, so no upstream art is redistributed. `IconBreaker\Assets\characters\naiwa-chatpet\ASSET-NOTICE.md` lists the source files and the processing steps.
- Brick layouts are selected randomly from eight visually distinct arrangements. Consecutive stages avoid repeating the same arrangement.
- Multiple displays are selected one at a time with the toolbar button. Mixed-DPI placement depends on Windows reporting physical icon bounds correctly; verify it on each target display.

## Verify on Windows

This source builds clean (0 warnings, 0 errors) with the .NET SDK on Windows 10/11 and has been run on a single monitor. Manually verified: start animation, wallpaper passthrough, ball-icon and catcher selection, the 1–5 ball count, the 开挂 button, F1 and right-click assist paths with its cooldown, the four difficulties, five-stage progression, boost input, and that closing/restarting restores the untouched desktop and icons. Still worth checking on other machines: mixed-DPI and multi-monitor placement, keyboard focus after display switching, and behavior when Explorer UI Automation is unavailable. No automated tests are included in this prototype.

## Troubleshooting

- `dotnet` is not recognized: install the .NET 8 SDK (or newer) and reopen the terminal, or call `dotnet` by full path (`C:\Program Files\dotnet\dotnet.exe`).
- The exe reports a missing .NET runtime: install the .NET 8 Desktop Runtime, or keep the `RollForward` property in the csproj so a newer runtime is accepted.
- If the game is force-killed, Explorer's icon list may stay hidden; press F5 on the desktop or restart `explorer.exe` to bring the icons back.
- If `Assets` is missing next to the exe, rebuild so the `Content` item copies the character frames into the output folder.
