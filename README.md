# CompanionStrip

A small 8x1 button strip for Windows that presses Bitfocus Companion buttons.
It stays on top and does not take keyboard focus when clicked, so you can park it
over the ATEM Software Control title bar and keep working in ATEM.

## What it does

- Buttons map to page 1, row 0, columns 0-7 (`1/0/0` to `1/0/7`). Changeable in Settings.
- Presses go over Companion's HTTP API, port **8000**
  (`POST /api/location/<page>/<row>/<column>/down` and `/up`, so hold actions work).
- Labels and colours come live from Companion over the Satellite protocol, port **16622**.
  The HTTP API cannot read labels.

## Requirements

- Windows 10 or 11 (uses the built-in .NET Framework 4.8).
- Companion **4.3 or newer** for labels. On older versions presses still work.
- For labels, turn on **Settings → Protocols → Satellite → Enable Button Subscriptions API**
  in Companion. The strip reconnects by itself.
- In Companion, the HTTP API must be enabled. If Companion runs on another PC,
  allow TCP 8000 and 16622 through its firewall.

## Using it

- It starts with Windows automatically. Untick **Start with Windows** in the menu to stop that.
  Put the exe in a permanent folder before the first run; if you move it, run it once again.
- Drag the dotted grip on the left to move it. The position is remembered.
- Right-click the strip, click `≡`, or use the tray icon for Settings and Exit.
- Orange grip: no labels (hover for the reason). Red button border: a press failed.

## Getting the exe

Push to GitHub, open **Actions → Build exe**, and download the `CompanionStrip` artifact.
To publish a release with the exe attached, push a tag:

```bash
git tag v1.0.0
git push origin v1.0.0
```

The exe is unsigned, so Windows SmartScreen may warn on first run.
