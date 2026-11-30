<p align="center">
  <img src="art/icon.png" width="128" height="128" alt="Hang It Out icon">
</p>

<h1 align="center">Hang It Out</h1>

<p align="center">
  <b>Every screenshot you take, and anything you copy, hangs on a line just above your screen.</b><br>
  Rest the pointer at the top of the screen and the line glides down. Move away and it's gone.
</p>

<p align="center">
  <a href="https://github.com/DiaeEddineJamal/hang-it-out/releases/latest"><img alt="Download for Windows" src="https://img.shields.io/badge/Download-Windows%2011%20x64-5B8DEF?style=for-the-badge&logo=windows11&logoColor=white"></a>
</p>

<p align="center">
  <img alt="Latest release" src="https://img.shields.io/github/v/release/DiaeEddineJamal/hang-it-out?style=flat-square&color=8E7CF0">
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?style=flat-square">
  <img alt=".NET 10 Native AOT" src="https://img.shields.io/badge/.NET%2010-Native%20AOT-512BD4?style=flat-square">
  <img alt="WinUI 3" src="https://img.shields.io/badge/UI-WinUI%203-6E6EF0?style=flat-square">
  <img alt="MIT License" src="https://img.shields.io/badge/License-MIT-3DA639?style=flat-square">
</p>

<p align="center">
  <img src="art/banner.png" width="820" alt="A photo, a note and a link hanging from wooden clothespins on a cotton line against a blue sky">
</p>

---

## How it works

1. **Take a screenshot** (Win+PrtScn, Snipping Tool) **or copy something.** It flies up and hangs on the line.
2. **Rest the pointer at the middle of the top edge.** The line is lowered into view, the rope taking the weight and every photo swaying.
3. **Use it.** Click to copy, drag it into any app or folder, or let it go with the ✕. Move away and the line tucks itself back up.

## Highlights

<table>
<tr>
<td width="50%" valign="top">

**🖼️ Your Screenshots folder, finally clear**<br>
Turn on *Handle screenshots* and each new capture moves into Hang It Out's own folder the moment it is written. Your Screenshots folder only gets what you drag out. Screen recordings hang too, with a play button.

</td>
<td width="50%" valign="top">

**📋 Copied text, links and images**<br>
Text hangs as a note with its first line as the title; Markdown shows formatted and code keeps its lines. A web address hangs as a link with its site. Nothing is ever kept from a password manager.

</td>
</tr>
<tr>
<td valign="top">

**🔍 Find anything**<br>
Ctrl+Alt+F and type. Only what matches stays on the line: words *inside* screenshots, read on your PC by Windows' own text recognition, and the words of every note and link. Return copies the newest match.

</td>
<td valign="top">

**✨ Feels like a real line**<br>
Photos come forward and lean towards your pointer as you hover, with light moving across the glass. Sweep past and they swing; cross the rope quickly and it springs. A gentle breeze sways them now and then.

</td>
</tr>
<tr>
<td valign="top">

**🔒 Private by design**<br>
No account, no network, no analytics. Everything stays on your PC. ([Privacy policy](PRIVACY.md))

</td>
<td valign="top">

**🪶 Light on your PC**<br>
Native code and the Windows compositor: ready in about 0.15 s, 0% CPU and a few MB of memory while the line is away. It stays out of the way of full-screen games and videos.

</td>
</tr>
</table>

## A gesture for everything

| Do this | And it… |
|:--|:--|
| **Click** | Copies it. A note copies its text. |
| **Double click** | Opens it. A link opens in your browser. |
| **Press and hold** | Opens it to mark up in Paint. A note opens to edit; a recording opens to trim. |
| **Space**, pointer on it | Previews it. Left and Right move along the line. |
| **Drag into an app** | Sends a copy. It stays on the line. |
| **Drag into a folder** | Keeps it there. It leaves the line. |
| **Recycle Bin, Delete, or the corner ✕** | Lets it go. |
| **Shift-click** | Selects several. Their menu, Ctrl+C, Delete and a drag act on them all. Escape clears it. |
| **Ctrl+Z**, pointer on the line | Undoes what you just did. |
| **Right click** | Copy path, Show in File Explorer, Share, Pin, Hold, Save to Desktop, and more. |
| **Pin** | Hangs it left of the knot on a walnut pin, and nothing pushes it off. |
| **Hold** | Keeps it in front of you in its own glass window while you work. |
| **Right click a picture or text file** in File Explorer | *Hang on Hang It Out.* |
| **Ctrl+Alt+T** | Shows or hides the line. |
| **Ctrl+Alt+F** | Searches the line. |

Every setting is in the tray icon's menu: sizes, sounds, what to hang, how many to keep, shortcuts and opening at sign-in.

## Install

1. Download **`HangItOut-<version>-win-x64.zip`** from the [latest release](https://github.com/DiaeEddineJamal/hang-it-out/releases/latest).
2. Extract it anywhere, for example `Documents\Hang It Out`.
3. Run **`HangItOut.exe`**. It lives in the system tray; take a screenshot to see it work.

> [!NOTE]
> The app isn't code-signed yet, so Windows SmartScreen may say it "protected your PC". Choose **More info → Run anyway**. Everything the app does is in this repository.

**Requirements:** Windows 11, 64-bit Intel or AMD. Nothing else to install: the runtime is included.
To remove it, choose *Quit* in its tray menu and delete the folder; its data is in `%LOCALAPPDATA%\HangItOut`.

## Languages

English, Spanish, Galician, French, Portuguese (Brazil), Italian, Japanese, Korean, Chinese (Simplified), Turkish, Azerbaijani, Hindi, Vietnamese, Greek and Russian, following Windows' display language.

## Build from source

Requires Windows 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish src\HangItOut\HangItOut.csproj -c Release -r win-x64 -o publish
```

With the Visual Studio Build Tools and their C++ workload installed, this is a Native AOT build. Without them, or with `-p:PublishAot=false`, it is precompiled (ReadyToRun) instead.

### MSIX package

```powershell
powershell -NoProfile -File tools\make-msix.ps1
```

builds `artifacts\msix\HangItOut-<version>-x64.msix`. Installed from the package, "Hang on Hang It Out" joins Windows 11's own right-click menu (a small native command in `src\HangItOut.Shell`), opening at sign-in becomes a startup task you can also switch in Settings › Apps › Startup, and `hangitout` works in any terminal. Pass `-Pfx` and `-PfxPassword` (or `-Thumbprint`) to sign with your certificate; without one, the script signs with a self-signed test certificate, which installs only where that certificate is trusted. `-Register` installs the unpacked build for testing when Developer Mode is on. For the Microsoft Store, `-Store` with the identity from Partner Center builds the unsigned package the Store signs; [store/listing.md](store/listing.md) has the steps, the listing text and the screenshots.

The artwork lives in `art\`; `tools\make-icon.ps1` turns it into the app's icon. [PLAN.md](PLAN.md) explains how the app is put together and what was measured.

## Credits

Hang It Out is a Windows port of [Tendedero](https://github.com/alejandrobujan/tendedero) by Alejandro Buján (MIT); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The Tendedero name and icon are not used.

Hang It Out is released under the [MIT License](LICENSE).
