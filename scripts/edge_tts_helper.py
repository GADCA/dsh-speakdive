#!/usr/bin/env python3
"""VoiceWake TTS helper — synthesize ONE sentence with Edge-TTS (free Microsoft neural voice).

Called by ReplySpeaker.cs:
    python edge_tts_helper.py --voice zh-CN-XiaoxiaoNeural --rate +0% \
        --text-file <utf8.txt> --out <out.mp3>

Requires the `edge-tts` python package (pip install edge-tts).  Uses Microsoft's
online Read Aloud voices; needs internet.  No API key.
"""
import argparse
import asyncio
import sys


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--voice", default="zh-CN-XiaoxiaoNeural")
    ap.add_argument("--rate", default="+0%")
    ap.add_argument("--text-file", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()

    with open(a.text_file, "r", encoding="utf-8") as f:
        text = f.read().strip()
    if not text:
        return 2

    import edge_tts

    async def run():
        # Microsoft's Read Aloud endpoint occasionally answers 403 (transient throttling).
        # Retry a few times with a short backoff before giving up.
        last = None
        for attempt in range(4):
            try:
                comm = edge_tts.Communicate(text, a.voice, rate=a.rate)
                await comm.save(a.out)
                return
            except Exception as e:  # noqa: BLE001
                last = e
                await asyncio.sleep(0.8 * (attempt + 1))
        raise last

    asyncio.run(run())
    return 0


if __name__ == "__main__":
    sys.exit(main())
