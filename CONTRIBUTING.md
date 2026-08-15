# Contributing

## Development requirements

- Windows
- .NET 8 SDK
- Discord Desktop
- CapCut Desktop

## Bug reports

Include:

- CapCut Rich Presence version
- Windows version
- CapCut Desktop version
- default or custom draft folder
- reproduction steps
- expected Discord state
- actual Discord state

Diagnostic logs can contain local project names and filesystem paths. Review them before posting publicly.

## Pull requests

Keep changes focused. If detection logic changes, document the signal used, why it is reliable, how false positives are avoided, and what happens when the signal is unavailable.

Do not add Discord user tokens, bot tokens, client secrets, private signing keys, DLL injection, or CapCut process-memory scraping.
