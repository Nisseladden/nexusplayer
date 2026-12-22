# Third-party components and services

These are external dependencies or services, not bundled NEXUS source code. Their own licenses and terms apply.

- [Streamlink](https://github.com/streamlink/streamlink) — optional streaming engine. The app installs the pinned [upstream Windows package](https://github.com/streamlink/windows-builds/releases/tag/8.6.3-1). See upstream license and notices shipped with that package.
- [FFmpeg](https://ffmpeg.org/legal.html) — optional remuxing engine included in the upstream Streamlink Windows package. Licensing depends on the build configuration. Refer to the upstream package's notices and source information if redistributing the engine.
- [Twitch](https://dev.twitch.tv/) — channel playback, API, authentication and chat. Twitch trademarks, badges and emotes belong to their respective owners.
- [7TV](https://7tv.app/) — remotely loaded third-party emotes; artwork remains the property of its respective rights holders.
- Microsoft .NET Framework, Google Chrome, and Microsoft Edge — runtime dependencies installed separately by the user under their respective terms.

No third-party executable or copyrighted Twitch/7TV artwork is shipped in this source archive. The player fetches supported artwork from the respective services at runtime.
