# Changelog

## [1.0.2] - 2026-08-14

### Public release candidate

- Added Windows installer packaging
- Added portable self-contained Windows x64 release
- Added shared Discord Application ID support
- Simplified export behavior for reliability:
  - export window open → `Exporting in CapCut`
  - export window closed → `Editing in CapCut`
- Preserved editing elapsed time across export windows
- Kept fresh-session project baselining so the last project is not inherited after restarting CapCut
- Kept Home → Editing → Exporting → Editing → Closed state flow
- Added Start with Windows
- Added Settings and system-tray controls
- Added privacy/release packaging

## [0.7.2]

- Fixed reopening CapCut on Home incorrectly inheriting the last edited project
- Added per-session draft activity baseline

## [0.7.0–0.7.1]

- Added export-window detection and experimental export-phase work

## [0.5.x]

- Added stable Home/Editing/Closed state handling
- Added Restart Manager integration
- Improved visible-window detection

## [0.4.x]

- Added Settings, tray controls, Start with Windows and privacy toggles

## [0.3]

- First successful automatic project detection through local draft activity
