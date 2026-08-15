# CapCut Rich Presence v1.0.2

## Simplified export behavior

Based on live testing, export detection is intentionally simplified:

- If a CapCut export window such as `Exportar-Meme` is visible:
  - Discord shows `Exporting in CapCut`
  - The project name is shown
  - A separate export-window timer is shown

- When the export window closes:
  - Discord immediately returns to `Editing in CapCut`
  - The original editing-session timer is preserved

This works both while configuring export, while CapCut is rendering, and while
CapCut shows post-export/share options.

v1.0.2 no longer depends on SmartCrop, Downloads, output-file growth, final
file size, or export destination folders for the Discord export state.

The proven Home/project/restart behavior remains unchanged.
