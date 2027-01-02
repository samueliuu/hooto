# <img src="./assets/brand/hooto-animated-64.webp" width="36" height="36" alt=""> hooto

[简体中文](./README.md) · **English** · [Quick start](#start) · [Build from source](#build) · [MIT license](./LICENSE)

**[Download the latest release · Windows x64](https://hooto.icu/download)** · [Alternative download on GitHub](https://github.com/samueliuu/hooto/releases/latest)　Download `hooto-setup-…-win-x64.exe` and double-click to install and open hooto.

**Tap Right Ctrl once and keep dictating.** Click where you want the text to go, speak, then pause. Your dictation app inserts the text and hooto starts listening for the next sentence, even if you switch windows.

hooto supports Universal mode and a separate Hex mode on Windows x64. You can also control dictation with the middle mouse button or a side button.

<table>
  <tr>
    <th>Dictation</th>
    <th>General</th>
  </tr>
  <tr>
    <td valign="top" width="50%"><a href="./assets/screenshots/dictation-en.png"><img src="./assets/screenshots/dictation-en.png" width="388" alt="Dictation settings with shortcuts, pause duration, mode and automatic Enter"></a></td>
    <td valign="top" width="50%"><a href="./assets/screenshots/general-en.png"><img src="./assets/screenshots/general-en.png" width="388" alt="General settings with usage, sound effects, listening glow and startup options"></a></td>
  </tr>
</table>

<a id="start"></a>

## Quick start

1. **Set up your dictation app.** Start the app and leave it idle. Universal mode looks for a separate floating window that appears when listening starts and hides when processing ends. Use an app that toggles dictation with one shortcut, cancels with Esc, and inserts text automatically.
2. **Install and run hooto.** Double-click `hooto-setup-v<version>-win-x64.exe`. It needs no administrator rights, installs into `%LOCALAPPDATA%\Programs\hooto\current` and opens hooto automatically, with Launch with Windows turned on by default on first install. The .NET runtime and VC++ runtime libraries are bundled, so nothing else needs to be installed. If you have the source code instead, [build from source](#build).
3. **Choose a mode.** Right-click the face in the Windows system tray and open **Settings → Dictation → Mode**. Choose **Hex** for Hex or **Universal** for an app that works as described above. Match the dictation shortcut to your app. The default is **Right Alt**, and key combinations also work. If the interface is in Chinese, open **设置** and select **English** from the language menu at the bottom left.

> **Check the Enter key setting before dictating into a chat.** In Universal mode, **YOLO** is on by default. It presses Enter automatically, which can send a message. Turn it off to insert text only. hooto doesn't check whether new text appeared. In Hex mode, Hex controls Enter.

**Try two sentences in a blank Notepad window.** Click in the document, tap **Right Ctrl** and speak after the start sound. By default, a **5-second pause** ends the first sentence. Once your dictation app is listening again, say the next sentence. There's no second start sound. Wait for the last words to appear, then tap **Right Ctrl** to stop.

## Dictation controls

| Action | What happens |
| --- | --- |
| Tap Right Ctrl or click the tray icon | Toggle dictation. A red face means hooto is active. A black face means it's on standby. |
| Double-tap Right Ctrl while speaking | Discard the current sentence. Start again after the sound. Text already inserted stays in place. |
| Hold Right Ctrl while dictating | Pauses won't end the sentence. If you're still silent when you release the key, the full pause timer starts over. |

**Prefer the mouse?** Under **Dictation → hooto control key**, choose the middle button or a side button. Click, double-click and hold work just like the keyboard gestures above. You can still use the keyboard. The binding replaces middle-click or Back/Forward, but scrolling still works. Choose **Not set** to restore the button.

**Want to decide when a sentence ends?** Enable **End a sentence manually** (off by default). While hooto is listening, tap **Right Alt** once to keep the sentence open through pauses. Tap it again to end the sentence. The next sentence ends automatically as usual. Your Enter setting stays the same.

<details>
<summary>Shortcuts, timing and appearance</summary>

- **Shortcuts.** Stop dictation, then choose **Custom** on the **Dictation** tab. The two shortcuts must be different. **Dictation app shortcut** must match the shortcut in your dictation app. Only Right Ctrl and the assigned mouse button support the hold gesture.
- **Timing.** Set **End sentence on pause** to 3–10 seconds. The timer only applies after you've spoken. **Stop when idle** turns off dictation after 10 minutes without speech, typing or mouse activity. You can set it to 1–60 minutes. For either timer, choose **Custom** and scroll, click the plus or minus button, or type a value.
- **Listening glow.** On the **General** tab, choose **Top Pulse** to let the glow settle at the top of the screen or **Full Edge** to keep it moving around the edges. Both respond to your voice. Hover over an icon to see its name. Click the color swatch to pick a color. Turning the glow off preserves your choices.
- **Sound and startup.** In **General**, configure **Sound effects**, **Launch with Windows** and **Listen on launch** independently. Launch with Windows is on by default on first launch of the installed app; once you turn it off, restarts and updates leave it off. Use the bottom-left menus to change the language or theme. The theme follows Windows by default.
- **Updates.** **Auto-update** in **General** is on by default and can be turned off there. hooto checks 5 minutes after launch and every 6 hours while running, retrying silently after 15 minutes on check failure. New versions download in the background and are verified with ECDSA signature and SHA-256. When dictation is idle, you have not touched the keyboard or mouse for 30 seconds, and no voice was heard in the last 30 seconds, hooto plays the close sound, closes cleanly, installs silently, and reopens itself (restoring dictation with the ready sound if it was listening). A tray balloon says "Updated to vX.X" on success; failures stay silent and the same version is not retried automatically. Click the version number at the bottom right to check manually. To uninstall, remove hooto from Windows **Settings → Apps**: it deletes the install folder itself, `%LOCALAPPDATA%\hooto` (settings and logs), shortcuts, the startup entry and the uninstall entry.

</details>

<details>
<summary>Tray status, usage and the dictation overlay</summary>

- If a yellow exclamation mark appears, hover over it. hooto tries to recover once. If the error persists, check that your dictation app is running and the microphone works, then tap the control key to retry.
- Right-click the tray icon to see how long hooto has been active or on standby. Starting the next sentence automatically keeps the timer running. Totals and the daily chart in **General** exclude time when the PC is asleep or hooto is closed.
- Universal mode tries to hide the recording bubble. It may appear briefly the first time hooto detects it or when the app recreates it. When you take manual control of a sentence, the bubble returns and the glow disappears until the next sentence. Hex keeps its own interface.
- Stopping or redoing a sentence cancels the current recording and any pending Enter keypress from hooto. hooto can't recall audio already submitted to Hex or cancel an Enter keypress that Hex has scheduled.

</details>

## Data and privacy

hooto uses your microphone to detect speech and pauses locally. It doesn't save recordings or read the text in the input field. It stores preferences and usage times in `settings.json` and `usage.json` under `%LOCALAPPDATA%\hooto\`. Your dictation app transcribes speech and inserts text. Check its privacy policy for how it handles audio and text.

Update checks contact hooto.icu first and fall back to GitHub if the connection fails. The request includes your current version. It sends no audio, text you enter, settings or usage statistics.

<a id="build"></a>

## Build from source

Install the .NET 10 SDK on Windows x64. If you run the installed user version day to day, run `./dev.ps1` from PowerShell at the repository root. It pauses the installed app, builds and runs a development copy that uses its own settings folder (`%LOCALAPPDATA%\hooto-dev\`), its own mutex, no real startup registry writes and no background auto-update, then restarts the installed app when the development copy exits.

To run the commands manually instead, quit any running copy of hooto first so global hotkeys do not collide, then run:

```powershell
dotnet restore hooto.slnx --locked-mode
dotnet test hooto.slnx -c Release --no-restore
dotnet run --project src/hooto/hooto.csproj -c Release --no-restore
```

Follow the [quick start](#start) to select your mode. The [manual test guide](./tests/README.md) (in Chinese) covers checks with a microphone and a running dictation app.

<a id="release"></a>

## Packaging a release

Versions follow `0.1.N`. Increment the last number in `Version` in [hooto.csproj](./src/hooto/hooto.csproj) by one for each release, whether it contains features or fixes. For example, `0.1.100` follows `0.1.99`.

After restoring dependencies, run `./publish.ps1` to create the single installer `dist/hooto-setup-v<version>-win-x64.exe` plus its SHA-256 checksum (`.sha256`) and ECDSA signature over the installer hash (`.sig`, used by auto-update verification). No ZIP is produced. The script checks mainline Git history and local installers to prevent skipped versions and overwrites, and uses a pinned Inno Setup compiler verified by SHA-256. If packaging fails, fix the issue and retry with the same version.

Write release notes in Chinese first, then English, separated by a line containing only `---`. Lead with any settings changes or migration steps users need to take. Group user-facing changes under **New Features**, **Improvements**, and **Bug Fixes**, omitting empty sections. Attach only three files: `hooto-setup-v<version>-win-x64.exe`, `.exe.sha256` and `.exe.sig`. Unsigned builds cannot be published for auto-update. The website release service syncs these installer files after publication.

Project notes in Chinese · [Overview](./POSITIONING.md) · [Product design](./PRODUCT.md) · [Architecture and testing](./ARCHITECTURE.md) · [Brand assets](./assets/brand/README.md)

[MIT license](./LICENSE) · [Third-party notices](./THIRD_PARTY.md)
