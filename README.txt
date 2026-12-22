NEXUS Media Player 1.2.2 — Windows 10/11 x64
============================================
Standalone Twitch player. No NEXUS desktop install is needed.

1. Extract the entire ZIP into a writable folder (e.g. Downloads\NEXUS-Media-Player).
2. Run START-NEXUS-MEDIA-PLAYER.cmd. On first launch the Windows .NET Framework compiler builds the local application. Chrome or Edge is used as a dedicated app window. No admin privileges needed.
3. Enter a Twitch channel name or channel URL and choose Watch stream.
4. For local playback, click Install local playback engine under Playback engine setup. The app downloads an official pinned Streamlink/FFmpeg portable archive, verifies its SHA-256, and extracts it locally. This is a one-time internet download. You may use the official Twitch player without installing it.

Windowed fullscreen
-------------------
Click Windowed fullscreen (Alt+V) to show video only, filling the resizable app window. Use the small exit button or Esc to return to the previous layout. The window does not become monitor fullscreen. Video retains its aspect ratio.

Twitch login
------------
If a developer Client ID is included, click Connect Twitch > Sign in with Twitch > Open Twitch and authorize. Log in on Twitch and approve the displayed device code.
If no Client ID is included, register a Public application in https://dev.twitch.tv/console/apps (verified Twitch account and 2FA required). Use a unique name, a localhost redirect URL like http://localhost:3000, and a suitable category. Copy the Client ID (NOT a Client Secret). Paste it into Connect Twitch. Then sign in and approve the code. This only needs to be done once unless authorization expires or is revoked.
The same account powers followed live channels and chat; no passwords or OAuth access tokens go into the app UI. Tokens are protected by Windows DPAPI in your local user profile. Use Disconnect to remove your stored sign-in. Twitch access can also be revoked at https://www.twitch.tv/settings/connections.
The official embedded player has its own account session; local video playback does not inherit subscription access from the chat login. Video availability and advertising depend on Twitch and the player. Some streams/codecs may not be supported.
Twitch and 7TV chat art is loaded from their respective services. NEXUS is an independent project and is not affiliated with Twitch or 7TV.

Engine information: https://github.com/streamlink/windows-builds/releases/tag/8.6.3-1
Upstream license information is provided with the engine when downloaded.

Updates
-------
Use Check for updates in the player, then Install and Restart to update. Releases come from the NEXUS website over HTTPS; the ZIP is checked against its SHA-256 checksum and compiled locally. Updates install into a versioned subfolder of the original installation, retaining the previous version and sharing the existing playback engine and Windows account profile. No administrator permission required. For manual rollback, close the player and remove .nexus-releases/latest.txt, then launch your original installation.

Version 1.2.1: Adds a visible version badge in the player header.

Version 1.2.2: Blue N Windows and browser-window icon.
