# CapCut Rich Presence

Unofficial Discord Rich Presence integration for **CapCut Desktop on Windows**.

CapCut Rich Presence automatically detects what you are doing in CapCut and updates your Discord activity without manual status changes.

> This project is unofficial and is not affiliated with, endorsed by, or sponsored by CapCut/ByteDance or Discord.

## Features

- Detects when CapCut Desktop is open
- Shows **Browsing projects** on the CapCut home screen
- Detects the active CapCut project automatically
- Shows the project name on Discord
- Shows **Exporting in CapCut** while CapCut's export window is open
- Returns to **Editing in CapCut** when the export window closes
- Removes the activity when CapCut closes
- Preserves editing elapsed time across export windows
- Automatically reconnects to Discord
- Optional project-name privacy
- Optional elapsed-time display
- Optional Start with Windows
- System tray app
- Portable build and Windows installer
- No DLL injection
- No CapCut process-memory reading
- No Discord user token or bot token required

## Discord states

### Home

```text
CapCut
Browsing projects
No project open
```

### Editing

```text
CapCut
Editing in CapCut
Meme
12:30 elapsed
```

### Export window

```text
CapCut
Exporting in CapCut
Meme
0:23 elapsed
```

When the export window closes, the presence automatically returns to the editing state.

## Installation

### Installer — recommended

1. Download `CapCutRichPresence-Setup-v1.0.2.exe` from the latest GitHub Release.
2. Run the installer.
3. Launch CapCut Rich Presence.
4. Open CapCut Desktop.

The app stays in the Windows system tray.

### Portable

Download `CapCutRichPresence-v1.0.2-win-x64-portable.zip`, extract it, and run `CapCutRichPresence.exe`.

The published self-contained build does not require the .NET SDK.

## Settings

Double-click the tray icon or right-click it and choose **Settings**.

Available options include:

- Show project name
- Show elapsed time
- Start with Windows
- Custom CapCut drafts folder if automatic detection is not enough

Settings are stored under:

```text
%LOCALAPPDATA%\CapCutRichPresence
```

## How it works

CapCut Desktop does not provide a public Discord Rich Presence API, so this project combines local Windows signals:

```text
Visible CapCut window
        +
CapCut local draft activity
        +
Windows Restart Manager
        ↓
Active project
        ↓
Discord IPC
```

The app does **not** inject DLLs into CapCut and does not read CapCut process memory.

### Export state

On the tested CapCut Desktop build, the export workflow creates a visible window such as:

```text
Exportar-Meme
```

For stability, the public build treats the entire export window as one state:

```text
Export window visible  → Exporting in CapCut
Export window closed   → Editing in CapCut
```

It intentionally does not display a numeric export percentage.

## Supported platform

Current release target:

- Windows 10/11
- x64
- Discord Desktop
- CapCut Desktop

## Build from source

Requirements:

- Windows
- .NET 8 SDK
- Optional: Inno Setup to generate the installer

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\build-release.ps1 -DiscordApplicationId "YOUR_DISCORD_APPLICATION_ID"
```

If Inno Setup is installed, the same script also builds the Setup executable.

## Discord Application ID

A public release can be compiled with a shared Discord Application ID. An Application ID is an identifier, not a secret.

Never commit a Discord bot token, user token, client secret, signing key, or certificate.

## Privacy

CapCut Rich Presence runs locally. It reads only the local signals needed to determine CapCut state and the active project. See [PRIVACY.md](PRIVACY.md).

## Troubleshooting

### No Discord activity

- Use Discord Desktop.
- Make sure only one CapCut Rich Presence instance is running.
- Restart Discord if Rich Presence appears stuck.

### Wrong project after reopening CapCut

v1.0.2 uses a fresh-session draft baseline so the previous project should not be inherited when CapCut starts on Home.

If needed, generate a diagnostic from the tray menu and review it before sharing; diagnostics can contain local project names and filesystem paths.

### Windows SmartScreen

Unsigned independent Windows applications can trigger SmartScreen. Code-signing the installer and executable is recommended before wider distribution.

## Contributing

Issues and pull requests are welcome. Useful bug reports include Windows version, CapCut version, reproduction steps, expected Discord state, actual Discord state, and a sanitized diagnostic when relevant.

## License

MIT. See [LICENSE](LICENSE).

## Disclaimer

CapCut Rich Presence is an independent community project. CapCut and related marks belong to their respective owners. Discord and related marks belong to Discord Inc.
