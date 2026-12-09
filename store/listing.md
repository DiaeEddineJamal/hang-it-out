# Microsoft Store listing

## Publishing, step by step

1. **Developer account.** Sign up at <https://storedeveloper.microsoft.com> as an individual (free) and verify your identity.
2. **Reserve the name.** In [Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview): *Apps and games › New product › MSIX or PWA app*, and reserve **Hang It Out** (or the nearest free name).
3. **Read the identity.** *Product management › Product identity* lists three values: `Package/Identity/Name`, `Package/Identity/Publisher` and `Package/Properties/PublisherDisplayName`.
4. **Build the Store package** with them:

   ```powershell
   powershell -NoProfile -File tools\make-msix.ps1 -Store -IdentityName "<Package/Identity/Name>" -Publisher "<Package/Identity/Publisher>" -PublisherName "<Package/Properties/PublisherDisplayName>"
   ```

   This makes `artifacts\msix\HangItOut-<version>-x64-store.msix`, unsigned: the Store signs it.

   Hang It Out's own identity, reserved on 30 November 2026:

   ```powershell
   powershell -NoProfile -File tools\make-msix.ps1 -Store -IdentityName "Luziv.HangItOut" -Publisher "CN=6F4D02D4-36A7-43FE-BD8E-D6AF88CD84CD" -PublisherName "Luziv"
   ```
5. **Create a submission** and fill in each page from the sections below: *Pricing and availability*, *Properties*, *Age ratings*, *Packages* (upload the `.msix`), *Store listings* (English), *Submission options* (the `runFullTrust` justification).
6. **Submit.** Certification usually takes one to three business days. For an update, raise `<Version>` in `src/HangItOut/HangItOut.csproj`, rebuild with step 4 and create a new submission.

Everything Partner Center asks for, in the order it asks. Copy each block into its field.

## Product name

Hang It Out

## Category

Productivity (subcategory: none). Alternative: Utilities & tools.

## Description

```
Every screenshot you take, and anything you copy, hangs on a line just above your screen. Rest the pointer at the middle of the top edge and the line glides down. Move away and it's gone.

Take a screenshot with Win+PrtScn or the Snipping Tool and it flies up onto the line. Click it to copy it, drag it into any app or folder, or let it go with the corner button. No more digging through the Screenshots folder, no more desktop full of captures.

A GESTURE FOR EVERYTHING
• Click to copy. Double click to open.
• Press and hold to mark it up in Paint, edit a note, or trim a recording.
• Drag into an app to send a copy, or into a folder to keep it there.
• Space to preview, Shift-click to select several, Ctrl+Z to undo.
• Pin what you want to keep close, or Hold it in front of you in its own glass window.
• Right click a picture in File Explorer and choose "Hang on Hang It Out".

YOUR SCREENSHOTS FOLDER, FINALLY CLEAR
Turn on Handle screenshots and each new capture moves into Hang It Out's own folder the moment it's taken. Screen recordings hang too, with a play button.

COPIED TEXT, LINKS AND IMAGES
Text hangs as a note, with Markdown shown formatted and code kept as it is. A web address hangs as a link with its site. Nothing a password manager copies is ever kept.

FIND ANYTHING
Press Ctrl+Alt+F and type. Hang It Out searches the words inside your screenshots, read on your PC by Windows' own text recognition, and the words of every note and link.

FEELS LIKE A REAL LINE
The line is lowered with weight, photos sway in a gentle breeze, lean towards your pointer when you hover, and swing when you brush past them.

PRIVATE AND LIGHT
No account, no internet connection, no analytics: everything stays on your PC. Built natively for Windows 11, it starts in a fraction of a second and uses no CPU while the line is away.

Available in English, Spanish, Galician, French, Portuguese (Brazil), Italian, Japanese, Korean, Chinese (Simplified), Turkish, Azerbaijani, Hindi, Vietnamese, Greek and Russian.
```

## What's new in this version

```
The first release of Hang It Out.
```

## Product features (one per field)

```
Screenshots and screen recordings hang on a line at the top of your screen
Rest the pointer at the top edge and the line glides down
Click to copy, drag into any app or folder, press and hold to mark up
Copied text, links and images hang too, as notes, links and photos
Search the words inside your screenshots with Ctrl+Alt+F
Keeps your Screenshots folder clear
Pin, Hold in a glass window, Share, Save to Desktop
Hang on Hang It Out in File Explorer's right-click menu
No account, no internet connection, everything stays on your PC
15 languages
```

## Short description

```
Screenshots and copies hang on a line at the top of your screen: rest the pointer there and it glides down.
```

## Search terms (up to 7)

```
screenshot
clipboard
screenshot manager
clipboard history
screen capture
productivity
shelf
```

## Screenshots

`store/screenshots/*.png`, 1920 × 1080, in their numbered order. Captions:

1. Your screenshots and copies hang on a line above your screen
2. Hover a photo and it comes forward to meet your pointer
3. Search the words inside your screenshots
4. Every setting in the tray menu

## Store logos

Partner Center takes them from the package. Optional extras: `art/icon.png` (1:1 box art), `art/banner.png` (hero image).

## Copyright and trademark info

```
Copyright (c) 2026 Luziv
```

## Additional license terms

```
Hang It Out's source code is available under the MIT License: https://github.com/DiaeEddineJamal/hang-it-out/blob/master/LICENSE
```

## Privacy policy URL

```
https://github.com/DiaeEddineJamal/hang-it-out/blob/master/PRIVACY.md
```

## Website

```
https://github.com/DiaeEddineJamal/hang-it-out
```

## Support contact info

```
https://github.com/DiaeEddineJamal/hang-it-out/issues
```

## Pricing and availability

Free, no trial, all 240 markets (switched from USD 5.99 because a paid app needs a tax and payout profile first). Windows 11 desktop only; "Let Microsoft decide" for future device families is off. Submitted for certification on 30 November 2026; failed only on policy 10.1.3 (the keyword "snipping tool" names a Microsoft product), keyword replaced with "screen capture" and resubmitted on 9 December 2026. Keywords must not name other publishers' products.

## Age ratings questionnaire

Category: Utility / productivity. Answer **No** to every content question (violence, sexual content, gambling, user-generated content shared with others, location, purchases, personal data shared with third parties). Expected rating: 3+ / Everyone.

## Submission options: restricted capability

Partner Center asks why the package declares `runFullTrust`. Paste:

```
Hang It Out is a desktop app (WinUI 3 / Windows App SDK) that needs full trust to: watch the user's Screenshots and Screen Recordings folders and move new captures into its own folder; listen for clipboard changes with AddClipboardFormatListener; draw a topmost, click-through strip along the top of the screen; detect the pointer resting at the top edge with a low-level mouse hook; and register global keyboard shortcuts. None of this is possible from the app container. The app makes no network connections and collects no data.
```

## Notes for certification

```
To try it: take a screenshot (Win+PrtScn or Win+Shift+S) and it appears on a line at the top of the screen, or press Ctrl+Alt+T to show the line. Rest the pointer at the middle of the top edge of the screen to bring the line down; move away and it tucks back up. All settings are in the tray icon's menu. No account or sign-in is needed.
```
