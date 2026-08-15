# Public Release Checklist — v1.0.2

## Repository

- [ ] Create GitHub repository
- [ ] Push source code
- [ ] Verify README / LICENSE / PRIVACY / CHANGELOG / SECURITY / CONTRIBUTING
- [ ] Ensure no tokens, client secrets, signing keys or certificates are committed
- [ ] Ensure `dist/`, `bin/`, `obj/` are not committed

## Discord Application

- [ ] Final public application name
- [ ] Final icon uploaded in Discord Developer Portal
- [ ] Correct shared Application ID
- [ ] No Client Secret bundled anywhere

## Release build

- [ ] Build v1.0.2 with shared Application ID
- [ ] Test portable ZIP
- [ ] Test Setup.exe
- [ ] Clean uninstall/reinstall test
- [ ] Test Start with Windows
- [ ] Test Discord launched after the app
- [ ] Test CapCut Home
- [ ] Test project open/close
- [ ] Test CapCut restart
- [ ] Test export window open/close
- [ ] Test full CapCut close

## GitHub Release

- [ ] Tag: `v1.0.2`
- [ ] Title: `CapCut Rich Presence v1.0.2`
- [ ] Paste `RELEASE_v1.0.2.md`
- [ ] Attach `CapCutRichPresence-Setup-v1.0.2.exe`
- [ ] Attach `CapCutRichPresence-v1.0.2-win-x64-portable.zip`
- [ ] Consider marking the first public release as **Pre-release** for initial external testing

## Trust / distribution

- [ ] Decide whether to code-sign before broad promotion
- [ ] Explain SmartScreen warning while unsigned
- [ ] Test installer downloaded from GitHub itself
- [ ] Ask at least one second PC/user to test
