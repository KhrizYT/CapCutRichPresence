# GitHub publish commands

After creating an empty GitHub repository, open PowerShell in this folder:

```powershell
git init
git add .
git commit -m "Release CapCut Rich Presence v1.0.2"
git branch -M main
git remote add origin https://github.com/YOUR_USERNAME/CapCutRichPresence.git
git push -u origin main
```

Create and push the tag:

```powershell
git tag v1.0.2
git push origin v1.0.2
```

Create a GitHub Release for tag `v1.0.2`, paste `RELEASE_v1.0.2.md`, then attach:

```text
CapCutRichPresence-Setup-v1.0.2.exe
CapCutRichPresence-v1.0.2-win-x64-portable.zip
```
