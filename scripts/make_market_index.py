#!/usr/bin/env python3
"""Generate docs/market/index.json - a DSH custom plugin index (format 1).

Run it after you push dsh-speakdive to GitHub (public repo, GitHub Pages from /docs):

    python scripts/make_market_index.py \
        --repo-url https://github.com/<user>/dsh-speakdive \
        --commit <40-hex git commit sha>

Users then add  https://<user>.github.io/<repo>/market/index.json  as an index source
in DSH (Plugins -> Discover -> Add index source) and can click Install on the card.
See docs/PUBLISHING.md.
"""
import argparse
import json
import pathlib
import re
import shutil
import sys
import time


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--repo-url", required=True, help="https://github.com/<user>/<repo>")
    ap.add_argument("--commit", required=True, help="40-hex commit SHA containing dsh-voice-bridge/")
    ap.add_argument("--out-dir", default="", help="default: <repo>/docs/market")
    a = ap.parse_args()

    repo_url = a.repo_url.rstrip("/")
    if not repo_url.startswith("https://"):
        ap.error("--repo-url must be an https:// URL (DSH requires https for git sources)")
    commit = a.commit.strip().lower()
    if not re.fullmatch(r"[0-9a-f]{40}", commit):
        ap.error("--commit must be a full 40-character hex git SHA")

    root = pathlib.Path(__file__).resolve().parent.parent
    out_dir = pathlib.Path(a.out_dir) if a.out_dir else root / "docs" / "market"
    out_dir.mkdir(parents=True, exist_ok=True)

    pkg = json.loads((root / "dsh-voice-bridge" / "package.json").read_text(encoding="utf-8"))
    engines = (pkg.get("engines") or {}).get("dsh")
    if not engines:
        ap.error("dsh-voice-bridge/package.json is missing engines.dsh")

    icon_src = root / "dsh-voice-bridge" / "icon.svg"
    if icon_src.exists():
        shutil.copyfile(icon_src, out_dir / "icon.svg")

    index = {
        "format": 1,
        "title": {"en": "dsh-speakdive", "zh": "dsh-speakdive"},
        "description": {
            "en": "Voice-first, always-on computer use for DeepSeek Harness (Windows).",
            "zh": "面向 DeepSeek Harness 的 Windows 常驻语音 computer-use 插件索引。",
        },
        "plugins": [
            {
                "name": pkg["name"],
                "title": {"en": "dsh-speakdive voice bridge", "zh": "dsh-speakdive 语音唤醒桥"},
                "description": {
                    "en": "Watches VoiceWake's inbox and delivers every recognized voice command into a persistent DSH session. "
                          "The session runs computer use for you and its reply is spoken back through Edge-TTS. "
                          "Requires the dsh-speakdive VoiceWake app and local models (one-click setup in the repo).",
                    "zh": "监听 VoiceWake 的 inbox，把每条语音指令送进固定的 DSH 会话并用 computer use 执行；"
                          "干完活后回复会由 Edge-TTS 晓晓念出来。还需要 dsh-speakdive 的 VoiceWake 程序与本地模型（仓库内一键脚本）。",
                },
                "icon": "icon.svg",
                "author": "dsh-speakdive contributors",
                "homepage": repo_url,
                "repository": {"url": repo_url, "directory": "dsh-voice-bridge"},
                "versions": [
                    {
                        "version": pkg["version"],
                        "publishTimestamp": int(time.time()),
                        "source": {
                            "type": "git",
                            "url": repo_url,
                            "commit": commit,
                            "path": "dsh-voice-bridge",
                        },
                        "engines": {"dsh": engines},
                    }
                ],
            }
        ],
    }

    out = out_dir / "index.json"
    out.write_text(json.dumps(index, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {out}")
    print(f"  plugin : {pkg['name']} {pkg['version']}  (engines.dsh {engines})")
    print(f"  source : git+{repo_url}@{commit[:10]}... path=dsh-voice-bridge")
    print("Publish /docs with GitHub Pages, then add this URL as an index source in DSH:")
    print("  https://<user>.github.io/<repo>/market/index.json")
    return 0


if __name__ == "__main__":
    sys.exit(main())
