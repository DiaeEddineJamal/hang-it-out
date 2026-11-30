# Hang It Out — build plan

A Windows 11 port of [tendedero](https://github.com/alejandrobujan/tendedero) (MIT).
Screenshots, copied text, links and images hang on a line just above the top
edge of the screen. Rest the pointer at the top centre and the line glides down.

A read-only copy of the original lives in `reference/tendedero` (git-ignored).

## Stack

| Piece | Choice |
|---|---|
| Language / runtime | C# 14, .NET 10 (LTS); published self-contained as Native AOT (ReadyToRun + partial trim where the C++ tools are missing) |
| UI | WinUI 3 (Windows App SDK 2.x), Fluent, Mica / Acrylic |
| Animation | `Microsoft.UI.Composition` visual layer: springs and keyframes run on the compositor thread |
| Packaging | Unpackaged (per-user registry for the Explorer item and sign-in); MSIX later for the Windows 11 first-level menu |
| Settings | JSON in %LOCALAPPDATA%\HangItOut (source-generated, AOT-safe) |
| Strings | English in code, 14 JSON translation tables embedded in the app |

## Coming down and the hand (after Milestone 5)

- The line's window stays in place while put away, with an empty region:
  nothing drawn, every click passes through, and coming down is only an
  animation. A full-screen app hides it entirely (Windows' appbar
  full-screen notification, no polling).
- The edge rest is timed on the mouse hook's own thread (a thread-pool timer
  was late by up to a second).
- All springs are exact damped-spring keyframes (`Motion.Spring`/`Physical`):
  the system's natural-motion springs stopped short of their target, which
  left the line 24 px too high and the window region cut the rope's ends off.
- Lowered like a real line: it dips past its place and comes back, the rope's
  sag deepens as it takes the weight (one "Sag" value drives the rope's curve
  and how far each photo rides with it, linked only for 1.7 s), and the photos
  swing out and back from the middle to both ends.
- Hover: the photo comes forward (×1.06), straightens, leans towards the
  pointer in perspective, and light follows the pointer across the glass;
  its neighbours lean aside. Perspective and sheen exist only while hovered.
- The hand: sweeping past photos swings them the way it went; crossing the
  rope quickly plucks it.
- Measured (Native AOT): card visible ~140 ms after Ctrl+Alt+T, ~390 ms after
  reaching the edge (250 ms of it the rest); ~4–6% of one core for the few
  seconds the photos settle, 0 when still; 27 MB working set with the line down.

## MSIX package

`tools\make-msix.ps1` lays out the published app, adds the File Explorer
command (`src\HangItOut.Shell`), copies `HangItOut.pri` as `resources.pri`
(what WinUI reads when packaged), draws the tile images from `art\icon.png`,
fills in `packaging\AppxManifest.xml`, packs with makeappx and signs.

- File Explorer: `HangItOut.Shell.dll` is a hand-written, Native AOT
  IExplorerCommand COM server (no .NET runtime loaded into Explorer's helper),
  registered as a surrogate COM class plus `windows.fileExplorerContextMenus`
  for pictures and text files. On this Windows 11 build (26300) third-party
  commands appear under "App extensions" in the new menu (with Customize menu
  to pin them). Tested: the item shows with the app's icon and hands the file
  to the app ("hung by hand").
- Opening at sign-in is the `HangItOutStartup` startup task when packaged
  (tested on and off from the tray menu); the HKCU Run key otherwise.
- Packaged, the app writes no registry verb (the manifest has it).
- Data: the packaged app uses `%LOCALAPPDATA%\HangItOut` like the unpackaged
  one when that folder already exists (Windows does not redirect existing
  folders), so both share one line.
- Signing: a self-signed test certificate (CN=Luziv) is made when none is
  given; a public release needs a trusted certificate (or the Microsoft
  Store, which signs it), with the manifest's Publisher equal to its subject.

## Measured (Native AOT, the default published build)

Same machine, same 6-item line, both builds measured back to back:

| | Native AOT | ReadyToRun |
|---|---|---|
| Ready after launch (message window up) | 140 ms | 404 ms |
| Tucked away, idle | 0 ms CPU per 10 s; 1–3 MB working set, 94 MB private | 0 ms; 7 MB, 100 MB private |
| Line down, 20 s with the breeze | 0.5% of one core; 37 MB working set | 11.8% (JIT on first use); 53 MB |
| Card visible after Ctrl+Alt+T | by 450 ms | by 700 ms |
| On disk | ~128 MB, 51 DLLs (no symbols) | ~156 MB, 107 DLLs |

Visual Studio 18's `vcvarsall.bat` calls `vswhere.exe` from the PATH; the
project adds the Installer folder to the build's PATH so the AOT link works
from any terminal.

## Measured (Milestone 5, ReadyToRun build)

| | |
|---|---|
| Ready after launch | ~0.5–1.1 s |
| Tucked away, idle | 0 ms CPU per 10 s; 4–9 MB working set (unused memory handed back to Windows after 4 s), ~100 MB private (reserved, mostly WinUI's engine) |
| Line down | ~43 MB working set; ~4% of one core while the breeze sways, ~0 when still |
| First frame after coming down | 6–24 ms, rested or not |
| On disk | ~156 MB (self-contained: .NET runtime and Windows App SDK included) |


## Measured (Milestone 1, Release build, JIT)

| State | CPU | Memory |
|---|---|---|
| Tucked away | ~0% (0–30 ms per 10 s) | 143 MB working set, 108 MB private |
| Line down, still | ~0.3% | same |
| Line down, breeze swinging | ~1.8% | same |

A blank WinUI 3 window already costs ~125 MB here, so the runtime, not the
app, is most of the memory. Native AOT (needs the VS C++ build tools) is the
next lever; not measured yet.

Lessons: a layered click-through window made every animation frame several
times dearer, so clicks pass through via a window region instead. Expression
animations run every frame; size shadows directly. Animating over a
full-screen game costs ~19% CPU, so the line stays away from full-screen apps.

## Performance budget

- Idle RAM ≤ 50 MB with 20 photos on the line (thumbnails decoded at 2× card size, never full size).
- Idle CPU 0%: no polling. File watcher, clipboard listener, hotkeys and a low-level mouse hook only.
- The breeze gust timer (every 7–16 s) runs only while the line is shown.
- Cold start < 300 ms to tray icon.

## Architecture

```
src/HangItOut/
  App.xaml(.cs)              single instance, tray icon, startup
  Model/
    Line.cs                  what hangs, order, pins, capacity, undo stack   (Line.swift)
    Pegged.cs                one item: file, kind, pinned, held, tilt        (Line.swift)
    Settings.cs              all user settings                               (UserDefaults)
  Watchers/
    ScreenshotWatcher.cs     Pictures\Screenshots, Videos\Screen Recordings, extra folders
    ClipboardWatcher.cs      AddClipboardFormatListener; honours ExcludeClipboardContentFromMonitorProcessing
    Inbox.cs                 our own capture folder, moves captures out of Pictures
    FullScreen.cs            SHQueryUserNotificationState
  Input/
    EdgeReveal.cs            pointer rests at top-centre of a monitor → reveal there
    HotKeys.cs               RegisterHotKey, rebindable
  Shell/
    LineWindow.cs            borderless, transparent, topmost strip per monitor; click-through outside cards
    CaptureFlight.cs         capture flies up to the line, morphing into the card
    Clothespin / GlassFrame  composition-drawn visuals
    NoteSheet.cs             copied text drawn as a note (Markdown, RTF, code)
    HeldWindow.cs            item held in front of you, Actual Size
    ZoomWindow.cs            larger copy on hover
    PreviewWindow.cs         Quick Look equivalent (Space)
    SearchBar.cs             search field under the line
    TrayMenu.cs              all settings
  Services/
    Ocr.cs                   Windows.Media.Ocr, on device
    Share.cs                 DataTransferManager share sheet
    Markup.cs                open in Snipping Tool editor, re-hang the result
    Trim.cs                  Windows.Media.Editing trim for recordings
    Sounds.cs
  Strings/<lang>/Resources.resw
```

## Feature parity checklist

### Milestone 1 — the line
- [x] Transparent topmost strip on each monitor, hidden above the top edge
- [x] Cotton rope, wooden clothespins (maple; walnut when pinned), glass frames, light and dark
- [x] Rest pointer at top-centre → line glides down on that monitor; leave → tucks away
- [x] Items drop on with a spring and swing (stiffness 46, damping 2.6)
- [x] Breeze: random gust every 7–16 s, each card nudged 1.6–3.4° after 0–0.35 s
- [x] Fall when removed (the 3° copied nudge comes with click-to-copy, Milestone 3)
- [ ] Sizes Small / Medium / Large (0.8 / 1 / 1.35; card 150 pt, photo max 104 pt) — layout done, menu in Milestone 4
- [x] Empty state: "Take a screenshot and it will hang here"

### Milestone 2 — what hangs
- [x] Screenshots folder watcher, hang once the file is whole
- [x] Handle screenshots: new captures move into our inbox (no Windows settings changed, nothing to restore)
- [x] Line saved and restored across launches
- [x] Copy each screenshot to the clipboard as it hangs (image + file, marked as ours)
- [x] Screen recordings with a play button, first frame as thumbnail
- [x] Extra watched folders
- [x] Hang what you copy: images, text (note), links (site + path), each toggleable
- [x] Never keep private clipboard data; never re-hang what we copied ourselves
- [x] Keep on line: as many as fit / 25 / 50 / 100, mouse wheel scrolls — scrolling untested
- [x] Capture flight animation
- [x] Swings never clipped: region covers the whole strip while anything sways
- [x] Swings are exact damped-spring keyframes that end once invisible (compositor rests between gusts)

### Milestone 3 — gestures
- [x] Click copies (notes copy styled text); "Copied" badge
- [x] Double click opens (links open in browser) — not run in tests (launches apps)
- [x] Press and hold: mark up in Paint (photos), trim window (recordings), edit (notes) — trim render untested
- [x] Space: preview (arrows move along the line). Del: let go. Corner ✕ / hide / unpin
- [x] Drag to an app = copy; drag to a folder = moves there and leaves the line; drag to Recycle Bin = let go
- [x] Shift-click multi-select; Ctrl+C, Del, drag act on all; Esc clears
- [x] Ctrl+Z undo (let go, pin, save to Desktop, whole selections); discarded files wait in "Taken down" until the step expires, then go to the Recycle Bin
- [x] Context menu (Fluent): Copy, Copy path(s), Open, Open link, Preview, Hold, Mark up, Trim, Show in File Explorer, Share…, Pin/Unpin, Save to Desktop, Discard / Take down / Move to Recycle Bin, Take down everything left/right — Share sheet and Save to Desktop not run in tests
- [x] Pin: left of the knot on a space-grey clip, never pushed off
- [x] Hold: floating Acrylic window, selectable text for notes, Actual size, Hang back (flies home), Hang everything back
- [x] Zoom on hover (grows in below the card, follows the pointer)

### Milestone 4 — search, shell, settings
- [x] Windows text recognition (on this PC) reads every screenshot as it hangs, one at a time, cached on disk; notes and links searched by their words
- [x] Ctrl+Alt+F search field (Acrylic) under the line; non-matches rise off the line; Return copies the newest match; "%d of %d"
- [x] Ctrl+Alt+T show/hide; both shortcuts changeable from the tray menu — the change dialog was not run in tests
- [x] Explorer right-click "Hang on Hang It Out" (HKCU verb, under "Show more options" until packaged); a second launch hands files to the running app; hung by hand = pinned; text files copied in as notes — verb registration not run in tests (it writes the real registry)
- [x] Fluent tray menu (WinUI MenuFlyout with icons, submenus, check marks): every setting, take everything down / put back, size, sounds, shortcuts, open at sign-in, quit
- [x] First-run prompts (Mica dialogs): handle screenshots, hang what you copy, open at sign-in
- [x] Hide while a full-screen app runs (unless enabled)
- [x] 15 languages: English plus 14 translation tables (82 strings each), following Windows' display language
- [x] Sounds: a tink on hang and a pop on letting go, synthesised in code

### Milestone 5 — ship
- [x] Own icon (art/icon-source.png, built into .ico and PNG by tools/make-icon.ps1): tray, exe, every window; banner in art/
- [x] Published build: self-contained, ReadyToRun, partially trimmed; includes the app's XAML resources (EnableMsixTooling)
- [x] Rests when tucked: hands unused memory back to Windows (4–9 MB in RAM), no slower to come down
- [x] Native AOT build, the default publish: tested end to end (text recognition, hand-off, folder watching, clipboard notes, search, Fluent and translated menus, first-run dialog)
- [x] Search and held windows: no caption buttons drawn over the content (title bar height collapsed)
- [x] MSIX package (tools/make-msix.ps1): Windows 11 menu command, startup task, terminal alias; tested installed
- [x] Microsoft Store ready: `-Store` builds (identity from Partner Center, unsigned; the Store signs), PRIVACY.md, store/listing.md, store/screenshots
- [ ] Publish on the Microsoft Store: needs the owner's Partner Center account and reserved name
- [x] MIT licence (LICENSE); THIRD-PARTY-NOTICES.md keeps the original MIT notice; README

## Licence notes

Hang It Out is MIT (LICENSE). The original code is MIT too: Alejandro
Buján's copyright notice stays in THIRD-PARTY-NOTICES.md, shipped with the
app. The name "Tendedero", its icon and its README art are not licensed;
Hang It Out uses its own.
