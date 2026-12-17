# TS Dispatch

An AI truck dispatcher for American Truck Simulator and Euro Truck Simulator 2. It follows your job, calls you on a simulated radio when things happen on the road ("Mark, dispatch. You're running tight on that Phoenix load..."), and answers when you hold a button on your MOZA wheel and talk to it.

![The TS Dispatch window](docs/dispatch-window.png)

The dispatcher's words are written by Claude (Anthropic) from the facts of your actual job, never invented. Your voice is turned into text on your own PC with Whisper. It reads the game through the **TruckSim GPS Telemetry Server**, the same source the [ETS2-ATS GPS](https://github.com/johnevansau320/ETS2-ATS-GPS-Win) apps use, and does not touch the game, its files, mods or saves.

## What you need

* Windows 10 or 11 (64-bit). The program carries the .NET runtime it needs.
* American Truck Simulator or Euro Truck Simulator 2, with the **TruckSim GPS Telemetry Server** running on the game PC (default `127.0.0.1:31377`).
* A microphone, and a MOZA wheel with a spare button for push to talk.
* Optionally the Voicebox app for nicer dispatcher voices. Without it Windows voices are used.
* **API access to Claude.** This is separate from a Claude chat subscription:
  * You need a **Claude Console** account (console.anthropic.com) with prepaid API credit, and an **API key** created there.
  * A Claude Pro or Max subscription does **not** include API access.
  * Set a **monthly spend limit** in the Console so a mistake can never cost more than you intend.

### What it costs

Each call or answer is a short request. The app shows a running estimate of today's spend at the bottom of the window.

* **Claude Haiku 5.5** (the default): about a few cents for an evening of driving on Normal.
* **Claude Opus 5.5** (a setting): sounds more natural, costs more, roughly 50 cents for an evening.

If the AI is slow or down, dispatch still calls, using a short built-in line, and the window says so. Nothing is retried in a loop.

## Install

Download from the Releases page:

* **`TSDispatchSetup-<version>.exe`**: the setup program. Installs for your user only (no administrator rights), adds a Start Menu shortcut and can add a desktop shortcut.
* **`TSDispatch-portable-<version>.zip`**: unpack anywhere and run `TSDispatch.exe`. Nothing is installed.

> **About security warnings.** The program is new and not signed with a paid code-signing certificate, so Windows SmartScreen or an antivirus may warn about it the first time. The checksums of the published files are on the release page (in PowerShell: `Get-FileHash .\TSDispatchSetup-1.0.0.exe`). If your security program flags the file you can report it to the vendor as a false positive. Please do not switch your antivirus off.

Uninstalling keeps your settings, radio log and speech model in `%APPDATA%\TS-Dispatch`. Delete that folder to remove them.

## First-time setup

1. Install and start **TS Dispatch**, then open **Settings**.
2. Enter your **driver name**. Dispatch calls you by it.
3. Set the **push-to-talk button**: choose to set it, then press the wheel button. Any MOZA button number works, including those above 32. Pick one that neither the game nor the GPS app uses.
4. Choose your **microphone**.
5. Paste your **Anthropic API key**. It is stored encrypted for your Windows user and never shown again. **Remove key** deletes it; dispatch then uses its built-in lines.
6. Press **Download speech model** in Settings (English, about 148 MB). It is stored in `%APPDATA%\TS-Dispatch`. Until it is there, the window says that speech to text is not ready.
7. Start the telemetry server and the game. The top of the window shows "Connected to ATS" or "Connected to ETS2".

You can set a dispatcher for each game: name, region, manner (friendly, gruff, by-the-book) and voice. Units follow the game (miles in ATS, km in ETS2) or can be set to metric or imperial.

## Using it

### Talking to dispatch

Hold the push-to-talk button, speak, let go. Dispatch answers on the radio. Nothing is heard unless the button is held, and a press shorter than half a second is ignored. If no words were understood, dispatch asks you to say again. If dispatch is talking when you press, it stops, as on a real radio. You can call at any chat level.

Dispatch remembers the conversation and your recent jobs, so you do not have to repeat yourself.

### Chat level

Quiet, **Normal** (the default) or Busy, in Settings.

| Event | Quiet | Normal | Busy |
|---|---|---|---|
| Job taken | yes | yes | yes |
| Trailer hooked or loaded, rolling | yes | yes | yes |
| Running late (ETA beyond the deadline, or under 30 minutes margin) | yes | yes | yes |
| New trailer or cargo damage (wear up 2 points or more) | yes | yes | yes |
| Low fuel (15 % or less, once per tank) | yes | yes | yes |
| Close to delivery (about 15 km / 10 mi left) | yes | yes | yes |
| Delivered (with revenue and damage) or cancelled (with penalty) | yes | yes | yes |
| Fined (amount, offence) | - | yes | yes |
| Refuelled, ferry or train taken | - | yes | yes |
| Stopped a long time on a job (20 real minutes) | - | yes | yes |
| Progress check-in (every 60 to 90 real minutes of driving on a job) | - | yes | yes |
| Rest needed soon (under 1 game hour) | - | yes | yes |
| Background chatter with fictional fleet drivers (every 10 to 20 minutes) | - | - | yes |

Calls are held while the game is paused, and queued while you or the GPS are talking. The chatter never says anything about your own job.

## CB radio

Other truckers chatting on the CB now and then, so the road feels alive. In ATS it is classic American CB talk (bears, chicken coops, alligators, hammer down); in ETS2 it is lorry drivers from all over Europe chatting in English (tolls, ferries, lorry parks, weekend bans).

* **Join in** on the same push-to-talk button as dispatch: start with **"Radio..."** or **"Breaker..."** ("Radio, anybody got a twenty on the scales?"). The drivers answer and keep talking with you while you reply, then drift back to their own chatter. Anything that does not start with "Radio" or "Breaker" goes to dispatch as usual.
* Now and then a driver calls out to you by your truck ("Driver in that Volvo...").
* **Who talks first:** the GPS, then dispatch, then the CB. Dispatch or pressing push to talk cuts the CB off at once; it never talks over either.
* The light under the radio picture on the left of the window (and on the tablet) is green while CB chatter is on.
* **Settings > CB radio:** on/off, Quiet / **Normal** / Busy (about every 8-15, 3-6 or 1.5-3 minutes of driving), and its own volume (default 70 %). No chatter while paused or after 2 minutes parked.
* **Cost:** each burst is one small request, about 2 cents for a four-hour haul on Haiku.
* **Offline:** every burst is saved on this PC (%APPDATA%\TS-Dispatch\cb). Without an API key, or when the AI is down, saved chatter (plus a built-in starter set) is replayed instead, and a CB call to you gets a short "come again" answer.
* CB drivers are made up, and nothing they say is real traffic or police information.

## Works with the ETS2-ATS GPS app

Dispatch and the GPS take turns speaking through a shared Windows signal: each waits for the other to finish its sentence. If one keeps talking for a very long time, the other speaks anyway (the GPS waits up to 8 seconds, dispatch up to 20 seconds), so a turn instruction is never lost. This needs [ETS2-ATS GPS for Windows](https://github.com/johnevansau320/ETS2-ATS-GPS-Win/releases) 1.13.0 or later. With an older GPS, both still work, but they can talk over each other.

## Tablet app

A read-only mirror of the dispatch window for an Android 7.0+ tablet, so you can keep the job and the radio log in view beside the wheel. It needs the tablet to be on the same Wi-Fi as the game PC. Download **`TSDispatch-<version>.apk`** from the [Releases](../../releases) page and open it (Android asks to allow installs from your browser or file manager).

Then tap the gear (or long-press the screen) and enter **PC address**: the address shown in the Windows app under **Settings > Tablet** (for example `192.168.1.20`; port 31379 is assumed, or write `host:port` if you changed it). Enter `demo` to see made-up data without the game. The menu also has **Text size** (Normal or Large) and the update check.

It is display only: voice, push to talk and the AI all stay on the PC. The first time, Windows Firewall may ask whether to allow TS Dispatch on the network; choose **Allow on private networks**. The **Tablet** section in Windows Settings can switch the sharing off. The app is signed with a development key (not on Google Play), so Android or Play Protect may ask for confirmation; the release page lists the SHA-256 checksum. The source is in [`android/`](android) (plain Android APIs, no third-party libraries).

## Privacy

* **Your voice never leaves your PC and is never stored.** The recording is turned into text by Whisper on your PC and discarded.
* **Text is sent to Anthropic** to write the replies: what you said, the job facts, and the driver name you entered.
* The API key is stored only encrypted for your Windows user (DPAPI) and is never logged.
* Settings, the radio log and job summaries are plain files in `%APPDATA%\TS-Dispatch`.
* The update check is one small request to api.github.com; nothing is downloaded or installed for you.

## Command line

For testing without the game:

| Option | What it does |
|---|---|
| `--demo` | Made-up job and radio log, no game needed |
| `--snapshot out.png` | Draws the window to a picture and quits (`--size 900x420` sets the size) |
| `--event <name>` | Triggers one dispatch event, for example `--event Delivered` (an unknown name lists the valid ones) |
| `--say "text"` | Sends a line as if you had said it |
| `--speak "text"` | Speaks a line with the chosen voice |
| `--ptt-test` | Shows which wheel button numbers are pressed |
| `--config file.json` | Uses another settings file |

## Building

Needs the .NET 8 SDK, and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the setup program. The tablet app needs Gradle 8, a JDK and the Android SDK.

```
dotnet test            the test suite (set DISPATCH_TEST_WHISPER_MODEL to a ggml-base.en.bin file to include the speech test)
build.ps1              self-contained app in publish\ (plain files, win-x64 only)
build-installer.ps1    the setup program: installer\Output\TSDispatchSetup-<version>.exe  (-SkipBuild reuses publish\)
build-portable.ps1     the portable zip: installer\Output\TSDispatch-portable-<version>.zip
build-apk.ps1          the tablet app: installer\Output\TSDispatch-<version>.apk  (needs Gradle 8 and the Android SDK)
```

## Support

Questions, problems or ideas? Use the [contact form](https://johnevansau.com/#contact) and I'll reply by email.

These apps are free and stay free. If they've made your hauls better and you'd like to say thanks, you can [buy me a coffee](https://buymeacoffee.com/johnevansau320). More apps and mods: [johnevansau.com](https://johnevansau.com).

## License

GNU General Public License v3.0, see [LICENSE](LICENSE). ETS2, ATS and the SCS Software names are trademarks of SCS Software; this project is not affiliated with or endorsed by SCS Software. Claude is a product of Anthropic; this project is not affiliated with or endorsed by Anthropic. No game data is included.

Author: kajotech.
