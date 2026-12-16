# -*- coding: utf-8 -*-
"""Live E2E driver for the dsh-speakdive follow-up-listening feature.

Writes a test command into data/inbox (same path as a recognised voice command),
waits for VoiceWake to enter FOLLOW-UP, optionally plays a WAV through the
speaker (simulating the user continuing without the wake word), then reports
the voicewake/bridge log evidence.

Examples:
  python scripts\\followup_e2e.py --prompt-file data\\followup-test\\q1.txt --audio data\\followup-test\\cafe.wav
  python scripts/followup_e2e.py --prompt-file data/followup-test/q2.txt --audio data/followup-test/buyongle.wav
  python scripts/followup_e2e.py --prompt-file data/followup-test/q3.txt --expect timeout
"""
from __future__ import annotations

import argparse
import json
import sys
import time
import winsound
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LOG = ROOT / "logs" / f"voicewake.{time.strftime('%Y-%m-%d')}.log"
BRIDGE = ROOT / "data" / "voice-bridge" / "bridge.log"
INBOX = ROOT / "data" / "inbox"
REPLY = ROOT / "data" / "voice-bridge" / "reply.json"


def size(p: Path) -> int:
    try:
        return p.stat().st_size
    except FileNotFoundError:
        return 0


def new_text(p: Path, off: int):
    try:
        data = p.read_bytes()[off:]
    except FileNotFoundError:
        return "", off
    text = data.decode("utf-8", "replace")
    # only return complete lines; keep the offset at the last newline boundary
    last_nl = text.rfind("\n")
    if last_nl < 0:
        return "", off
    return text[: last_nl + 1], off + len(text[: last_nl + 1].encode("utf-8"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--prompt-file", required=True)
    ap.add_argument("--audio", default="")
    ap.add_argument("--max-wait", type=float, default=100.0)
    ap.add_argument("--expect", choices=["answer", "timeout"], default="answer")
    ap.add_argument("--play-delay", type=float, default=0.35)
    args = ap.parse_args()

    prompt = Path(args.prompt_file).read_text(encoding="utf-8").strip()
    v_off = size(LOG)
    b_off = size(BRIDGE)

    now = time.time()
    rec = {"ts": time.strftime("%Y-%m-%d %H:%M:%S"), "text": prompt}
    INBOX.mkdir(parents=True, exist_ok=True)
    fname = INBOX / f"cmd-{time.strftime('%Y%m%d-%H%M%S')}-{int(now*1000)%1000:03d}.json"
    fname.write_text(json.dumps(rec, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"[send] {fname.name} :: {prompt}", flush=True)

    wait_until = time.time() + args.max_wait
    followup_at = None
    played_at = None
    outcome = None
    all_vlines = []
    all_blines = []

    while time.time() < wait_until:
        vt, v_off = new_text(LOG, v_off)
        bt, b_off = new_text(BRIDGE, b_off)

        for line in vt.splitlines():
            print(f"[voice] {line}", flush=True)
            all_vlines.append(line)
            if followup_at is None and "FOLLOW-UP #" in line and "listening started" in line:
                followup_at = time.time()
                print(f"[driver] detected FOLLOW-UP at {time.strftime('%H:%M:%S')}", flush=True)
                if args.audio:
                    time.sleep(args.play_delay)
                    print(f"[driver] playing user wav: {args.audio}", flush=True)
                    winsound.PlaySound(str(Path(args.audio)), winsound.SND_FILENAME)
                    played_at = time.time()
                    print(f"[driver] playback finished after {played_at - followup_at:.2f}s", flush=True)
                else:
                    print("[driver] no audio this run -> expecting timeout", flush=True)

        for line in bt.splitlines():
            if any(k in line for k in ("delivered cmd-", "turn ", "end: effort", "reply ->", "classifier ")):
                print(f"[bridge] {line}", flush=True)
                all_blines.append(line)

        if followup_at is not None:
            if outcome is None and "FOLLOW-UP stop word" in vt:
                outcome = "stopword"
                print("[driver] observed stop-word short circuit", flush=True)
                time.sleep(1.0)
                break
            if outcome is None and "FOLLOW-UP timeout" in vt:
                outcome = "timeout"
                print("[driver] observed 5s follow-up timeout", flush=True)
                time.sleep(1.0)
                break
            if args.expect == "answer" and played_at is not None and outcome is None:
                if "assistant reply spoken" in vt:
                    outcome = "answered"
                    print("[driver] observed continuation reply spoken", flush=True)
                    time.sleep(2.5)  # let any (unexpected) next follow-up surface
                    break
            if args.expect == "answer" and played_at is not None and outcome is None:
                # keep waiting for model reply after the answer; other follow-up triggers are not auto-played
                if "FOLLOW-UP #" in vt and "listening started" in vt and time.time() - played_at > 12:
                    pass

        time.sleep(0.08)

    print("\n================ SUMMARY ================")
    print("prompt:", prompt)
    print("followup_at:", time.strftime("%H:%M:%S", time.localtime(followup_at)) if followup_at else None)
    print("played_at:", time.strftime("%H:%M:%S", time.localtime(played_at)) if played_at else None)
    print("outcome:", outcome)
    print("voice log lines (filtered):")
    for l in all_vlines:
        if any(k in l for k in ("WAKE", "FOLLOW-UP", "speech start", "end of utterance", "ASR raw", "FINAL #", "assistant reply", "toggle", "paused", "resumed", "yield", "follow-up requested", "follow-up selftest")):
            print("  ", l)
    print("bridge log lines:")
    for l in all_blines:
        print("  ", l)
    try:
        r = json.loads(REPLY.read_text(encoding="utf-8"))
        print("reply.json:", json.dumps({k: r.get(k) for k in ("id", "turn", "text", "followUp")}, ensure_ascii=False))
    except Exception as e:
        print("reply.json read error:", e)
    return 0


if __name__ == "__main__":
    sys.exit(main())
