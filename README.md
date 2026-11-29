<p align="center"><img src="src/HangItOut/Assets/HangItOut.png" width="96" height="96" alt=""></p>

<h1 align="center">Hang It Out</h1>

<p align="center">Every screenshot you take, and anything you copy, hangs on a line just above your screen.<br>
Rest the pointer in the middle of the top edge and it glides down. Move away and it's gone.</p>

<p align="center">For Windows 11. Built with C#, WinUI 3 and the Windows compositor.</p>

<p align="center"><img src="art/banner.png" alt="A photo, a note and a link hanging from wooden clothespins on a cotton line against a blue sky"></p>

## A gesture for everything

| | |
|:--|:--|
| Click | Copy it. A note copies its text. |
| Double click | Open it. A link opens in your browser. |
| Press and hold | Mark it up in Paint. A note opens to edit; a recording opens to trim. |
| Space, with the pointer on it | Preview it. Left and Right move along the line. |
| Drag into an app | Send a copy. It stays on the line. |
| Drag into a folder | Keep it there. It leaves the line. |
| Drag to the Recycle Bin, Delete, or the corner ✕ | Let it go. |
| Shift-click | Select several. Their menu, Ctrl+C, Delete and a drag act on them all. Escape clears it. |
| Ctrl+Z, with the pointer on the line | Undo what you just did. |
| Right click | Copy path, Show in File Explorer, Share, Pin, Hold, Save to Desktop, and more. |
| Pin | It hangs left of the knot on a space-grey clip, and nothing pushes it off. |
| Hold | Keep it in front of you in its own glass window while you work. |
| In File Explorer, right click a picture or a text file | Hang on Hang It Out. |
| Ctrl+Alt+T | Show or hide the line. |
| Ctrl+Alt+F | Search the line, words in screenshots included. |

## Your Screenshots folder, finally clear

Turn on **Handle screenshots** and each new capture from Win+PrtScn or
Snipping Tool moves into Hang It Out's own folder the moment it is written.
Your Screenshots folder only gets what you drag out. Nothing in Windows'
settings changes. Screen recordings hang too, with a play button.

## Copied text, links and images too

Turn them on one by one under **Hang what you copy**. Text hangs as a note
with its first line as the title; Markdown shows formatted and code keeps
its lines. A web address hangs as a link with its site and path. Nothing is
ever kept from a password manager.

## Find anything on the line

Ctrl+Alt+F and type. Only what matches stays on the line: the words in a
screenshot, read on your PC by Windows' own text recognition, and the words
of every note and link. Return copies the newest match.

## Private by design

No account. No network. No analytics. Everything stays on your PC.

## Light on your PC

The line draws with the Windows compositor: the swing, the breeze and every
transition run off the app's thread, and when nothing moves nothing is
drawn. Hidden, it uses no CPU at all. It stays away from full-screen games
and videos unless you ask it not to.

## Languages

English, Spanish, Galician, French, Portuguese (Brazil), Italian, Japanese,
Korean, Chinese (Simplified), Turkish, Azerbaijani, Hindi, Vietnamese, Greek
and Russian, following Windows' display language.

## Build from source

Requires Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build src\HangItOut\HangItOut.csproj -c Release
.\src\HangItOut\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\HangItOut.exe
```

To make a self-contained build to run anywhere:

```powershell
dotnet publish src\HangItOut\HangItOut.csproj -c Release -r win-x64 -o publish
```

With the Visual Studio Build Tools and their C++ workload installed, this is
a Native AOT build: compiled to native code, ready in about 0.15 s and about
3 MB in memory while the line is put away. Without them, or with
`-p:PublishAot=false`, it is precompiled (ReadyToRun) and partially trimmed
instead.

The artwork is in `art\` (`icon-source.png`, `banner.png`, `banner-alt.png`);
`tools\make-icon.ps1` turns the icon into the app's `.ico` and PNG. See [PLAN.md](PLAN.md)
for how the app is put together and what was measured.

## Credits

Hang It Out is a Windows port of [Tendedero](https://github.com/alejandrobujan/tendedero)
by Alejandro Buján (MIT). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
The Tendedero name and icon are not used.

Licence for Hang It Out itself: not chosen yet.
