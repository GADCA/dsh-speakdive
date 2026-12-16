# AGENTS.md

If you are an AI agent asked to **install dsh-speakdive** on this Windows machine:
read and follow [docs/INSTALL_FOR_AGENTS.md](docs/INSTALL_FOR_AGENTS.md) end to end, and do not
report success until its acceptance checklist passes (or state clearly what remains pending).

If you are **contributing to this repository**:

- Normal install uses the prebuilt VoiceWake release zip: `scripts\setup.ps1` (no .NET SDK/NuGet).
- Build from source: `powershell -ExecutionPolicy Bypass -File scripts\publish.ps1` (needs .NET 8 SDK)
- Check the bridge + follow-up parser: `node --check dsh-voice-bridge/index.js` and
  `node dsh-voice-bridge/tests/followup.test.mjs`
- Follow-up self-test: `dist\VoiceWake\VoiceWake.exe --selftest-followup` → `data\followup-selftest.txt`
- Never commit `data/`, `logs/`, `models/`, `dist/`, `.dotnet_home/`, tokens, or personal memory.
- DSH plugin target: DeepSeek Harness Desktop 0.3.0-rc.2 (Host API in `dsh-voice-bridge/index.js`).
- Conventions and PR expectations: [CONTRIBUTING.md](CONTRIBUTING.md).

Project documentation:

- User overview & quick start: [README.md](README.md)
- Manual install, config, troubleshooting: [docs/SETUP.md](docs/SETUP.md)
- Design records: [docs/DESIGN-NOTES.md](docs/DESIGN-NOTES.md)
- Verification record: [docs/TESTING.md](docs/TESTING.md)
- Follow-up listening tests: [docs/FOLLOWUP_TEST.md](docs/FOLLOWUP_TEST.md)
- Plugin market index: [docs/PUBLISHING.md](docs/PUBLISHING.md)
