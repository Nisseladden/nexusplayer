# NEXUS Media Player

A free, standalone Windows desktop player for Twitch. Watch a live channel, browse your followed live channels, and read or send chat messages in a dedicated theatre-style window.

**[Download the latest public release](https://nexus-media-player.arbeidsomr-d-2296.chatgpt.site/)** · **[Support development on Ko-fi](https://ko-fi.com/nisseladden)**

## Features

- Official Twitch embedded player or optional local Streamlink/FFmpeg playback.
- Twitch device-code authentication, followed live channels, and integrated chat.
- Twitch badges and emotes, plus 7TV emotes where available.
- Theatre mode (Alt+T), video-only windowed fullscreen (Alt+V, Esc or the small exit button to return), and quality selection for local playback.
- Portable app with no separate NEXUS installation.

## Get started

1. Download a release ZIP (or clone this repository) and extract it into a writable folder.
2. On Windows 10/11 x64, run `START-NEXUS-MEDIA-PLAYER.cmd`. It compiles the C# application on first launch with the installed .NET Framework compiler and opens the dedicated Chrome or Edge window.
3. Enter a Twitch channel name or URL and choose **Watch stream**.
4. For local playback, use **Install local playback engine** once. It downloads a pinned upstream Streamlink package containing FFmpeg, verifies its SHA-256, and extracts it locally. Official player mode does not require this engine.

Requirements: Windows 10/11 x64, .NET Framework 4.8, Google Chrome or Microsoft Edge, internet access. The executable is locally compiled and unsigned.

## Connect a Twitch account

Watching is possible without signing in. For followed channels and chat, this source release leaves the Twitch public Client ID blank. If no Client ID has been configured, register a Public application in the [Twitch Developer Console](https://dev.twitch.tv/console/apps) using a unique name, a localhost redirect URI (e.g. `http://localhost:3000`), and a suitable category. Twitch may require account verification or 2FA.

1. Copy the **Client ID**, not a Client Secret.
2. In NEXUS, select **Connect Twitch**, paste the Client ID, and select **Sign in with Twitch**.
3. Open Twitch and approve the displayed device code. Return to the player.
4. Authorize chat access if prompted.

A distributor can configure its own Twitch **public** Client ID in `app/config.js` so users do not need to register their own application. Never put a Client Secret, access token or refresh token in the repository or frontend.

The same Twitch authorization is used for followed channels and chat. The official Twitch player has a separate browser session: chat login does not grant subscription access to local playback. Availability, subscriptions and ads depend on Twitch and playback mode. No ad-free or subscriber-content access is promised.

## Build from source

The launcher compiles all eight C# files under `source/` with the Windows .NET Framework 4.x compiler. No Visual Studio project or Node build is required.

- Run `START-NEXUS-MEDIA-PLAYER.cmd` to compile and launch.
- To rebuild after editing source, close the player, delete the generated `NEXUS-Media-Player-1.2.2.exe`, and run the launcher again.
- Keep the `app/` folder next to the compiled executable.

## Project structure

```
app/
  config.js              Optional public Twitch Client ID
  index.html             Application entry point
  player.js              UI, playback and chat
  style.css              Styles
source/
  Player.cs              Desktop entry point and loopback HTTP server
  OwnedProcess.cs        Child process lifecycle
  StreamingBridge.cs     Streamlink/FFmpeg playback bridge
  EngineSetup.cs         Optional engine installation
  TwitchAccount.cs       Twitch authorization and followed channels
  TwitchChat.cs          Twitch IRC WebSocket chat
  TwitchChatAssets.cs    Twitch and 7TV emotes and badges
  nexus.ico              App icon
tests/
  player.test.js         Mocked frontend regression test
START-NEXUS-MEDIA-PLAYER.cmd
```

The desktop host uses C# and .NET Framework, with HTML/CSS/JavaScript in an isolated Chrome or Edge app profile. The local HTTP server binds to loopback on port 47932. Local API requests are protected by a per-session random token.

## Tests

From the repository root, with Node.js installed:

```sh
node --check app/player.js
node tests/player.test.js
```

The test mocks the frontend's local API and checks account consent, chat rendering and sending, followed channels, theatre mode, logout, and request authentication. It does not contact Twitch, test live video, or replace Windows runtime testing.

## Privacy

The desktop player communicates with Twitch and 7TV for its account, stream, and chat features; optional engine installation communicates with GitHub. Twitch credentials are stored in the local Windows user profile using DPAPI. You can disconnect in the app or revoke access via [Twitch Connections](https://www.twitch.tv/settings/connections). This repository does not include the separately hosted download site's analytics or its administrator credentials.

## License and third-party software

The NEXUS Media Player project source and original project assets are available under the MIT License (see [LICENSE](LICENSE)). The third-party software and services it uses are independently licensed and are not covered by this license. No Streamlink or FFmpeg binaries are bundled in this source repository. See [THIRD_PARTY.md](THIRD_PARTY.md).

NEXUS is an independent project, not affiliated with Twitch, Streamlink, FFmpeg or 7TV.

Updates
-------
Use Check for updates in the player, then Install and Restart to update. Releases come from the NEXUS website over HTTPS; the ZIP is checked against its SHA-256 checksum and compiled locally. Updates install into a versioned subfolder of the original installation, retaining the previous version and sharing the existing playback engine and Windows account profile. No administrator permission required. For manual rollback, close the player and remove .nexus-releases/latest.txt, then launch your original installation.

## Release 1.2.1

Adds a visible version badge in the player header.

## Release 1.2.2

New blue N Windows and browser-window icon.
