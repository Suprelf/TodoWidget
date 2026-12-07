# DeskTodo

A to-do list that sits on the Windows 11 desktop, in the top right corner, as a pane of
transparent glass. It stays above the wallpaper and icons and below every other window. It has
no taskbar button and does not show up in Alt+Tab.

## Run it

Double-click `DeskTodo.exe`. Nothing needs to be installed.

The file is not signed, so the first time Windows may show "Windows protected your PC".
Choose **More info → Run anyway**.

To close it: the **⋯** menu on the widget → **Exit**, or right-click the tray icon → **Exit**.

## Use it

| What | How |
| --- | --- |
| Add a task | **+** at the top, or the small **+** at the end of a section line (pre-fills that date) |
| Save the form | **Enter**. **Ctrl+Enter** saves and opens a fresh form, for adding several in a row. **Esc** cancels |
| Tick a task | Click its checkbox. It stays in the list, crossed out, until you hide it |
| Hide ticked tasks | **Hide completed** under the list (or in the **⋯** menu) moves all ticked tasks to history. **−** on a ticked task hides just that one |
| Add a subtask | Hover a task → **+**. Subtasks can have their own subtasks |
| Edit | Hover a task → pencil, or right-click the task |
| Remove | **−** at the end of the row of an open task. Removed tasks also go to history, so nothing is lost by a mis-click |
| Link | Fill "Link" in the form, or just paste an address into the task text. Clicking the task text opens it in your browser |
| History | Clock button at the top. Each entry can be restored or deleted for good |
| Settings | **⋯** menu → Settings: size (scales text, icons, buttons and width together) and background (None or Glass) |
| Start with Windows | **⋯** menu → Start with Windows |
| Bring to front briefly | Click the tray icon (useful when other windows cover the widget) |

Sections are made automatically from deadlines: **Long term tasks** (no date) on top, then
**Overdue**, **Today**, **Tomorrow**, then one section per later date.

Ticking the last open subtask ticks its parent. Ticking a parent ticks everything under it.

## Data and settings

Everything is in one file: `%AppData%\DeskTodo\tasks.json` (**⋯** → Open data folder).
A copy of the previous save is kept next to it as `tasks.json.bak`.

Size and background are set in **⋯ → Settings**. The rest of the look is in the `settings` block
at the top of that file: change it in a text editor, then choose **⋯ → Reload settings and glass**.

| Setting | Default | Meaning |
| --- | --- | --- |
| `width` | 360 | Width of the widget at normal size; it grows with `fontSize` |
| `marginRight`, `marginTop` | 16 | Distance from the screen edges |
| `cornerRadius` | 18 | Roundness of the corners |
| `fontSize` | 15 | Size of text; icons, buttons and spacing scale with it (10 to 24) |
| `background` | `"none"` | `"none"`: text with a shadow straight on the wallpaper. `"glass"`: blurred glass pane |
| `blurRadius` | 10 | Glass mode: how much the wallpaper is blurred behind the glass. 0 = clear glass |
| `extraDim` | 0 | Glass mode: extra darkening of the glass, 0 to 1. Raise it (for example 0.15) if text is hard to read |
| `alwaysOnTop` | false | `true` makes the widget float above all windows (needs a restart of the app) |

In glass mode the glass is made from your current wallpaper: the app reads the image Windows is showing, cuts
out the part behind the widget and blurs it. It notices when the wallpaper changes. It darkens
itself automatically on bright wallpapers so the white text stays readable.

If something goes wrong, details are written to `%AppData%\DeskTodo\error.log`.

## Build from source

Requires the .NET 10 SDK. Open `src/DeskTodo/DeskTodo.csproj` in Rider and run, or:

```
dotnet run --project src/DeskTodo
```

To produce the single-file .exe:

```
dotnet publish src/DeskTodo -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The .exe is deliberately not compressed: a compressed single file is about half the size on disk
but unpacks itself into memory at every start, which costs more RAM while it runs.

Tests for the task rules, storage and blur (plain console program):

```
dotnet run --project tests/CoreTests
```

## Source layout

| File | What it does |
| --- | --- |
| `Core/Models.cs` | Task, settings, store |
| `Core/TaskLogic.cs` | Sections, ticking rules, history, links |
| `Core/Storage.cs` | Reading and writing `tasks.json` |
| `Core/Blur.cs` | Blur and brightness maths |
| `Glass.cs` | Reads the wallpaper and builds the blurred background |
| `DesktopPin.cs` | Keeps the window on the desktop layer, handles Win+D |
| `MainWindow.xaml` / `.cs` | The widget itself |
| `App.xaml.cs` | Start-up, single instance, tray icon |
