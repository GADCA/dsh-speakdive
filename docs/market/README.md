# docs/market — a DSH custom plugin index (format 1)

This folder is served by GitHub Pages (source: `main` / `/docs`). `index.json` lists the
DeepSpeak bridge (`dsh-voice-bridge/`) as an installable git-source version, so DSH users can
add the index URL under **Plugins → Discover → Add index source** and click **Install**.

Live URL: <https://gadca.github.io/DeepSpeak/market/index.json>

It is generated, not hand-edited:

```powershell
python scripts\make_market_index.py `
  --repo-url https://github.com/<user>/DeepSpeak `
  --commit <40-hex commit SHA containing dsh-voice-bridge/>
```

Then commit `docs/market/index.json` and push. Full instructions (and the state of DSH's
official plugin marketplace as of 2026-12-15) are in [../PUBLISHING.md](../PUBLISHING.md).

> Only the **bridge plugin** is installed this way. The Windows app (`VoiceWake.exe`), local
> models and edge-tts are prepared separately with `scripts\setup.ps1` — see [../SETUP.md](../SETUP.md).
