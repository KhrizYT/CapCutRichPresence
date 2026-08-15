# Privacy

CapCut Rich Presence runs locally on Windows.

It reads local process/window metadata and CapCut draft/cache filesystem activity only to determine the current CapCut state and project. It sends only the configured Rich Presence activity to the local Discord desktop IPC connection.

The application does not require a Discord user token, does not upload project files, and does not inject code into CapCut. Diagnostic logs remain in `%LOCALAPPDATA%\CapCutRichPresence` unless the user chooses to share them.
