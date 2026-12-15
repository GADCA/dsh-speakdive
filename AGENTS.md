# AGENTS.md

If you are an AI agent asked to **install dsh-speakdive** on this Windows machine:
read and follow [docs/INSTALL_FOR_AGENTS.md](docs/INSTALL_FOR_AGENTS.md) end to end, and do not
report success until its acceptance checklist passes (or state clearly what remains pending).

If you are **contributing to this repository**:

- Build: `powershell -ExecutionPolicy Bypass -File scripts\publish.ps1`
- Check the bridge: `node --check dsh-voice-bridge/index.js`
- Never commit `data/`, `logs/`, `models/`, `dist/`, `.dotnet_home/`, tokens, or personal memory.
- DSH plugin target: DeepSeek Harness Desktop 0.3.0-rc.2 (Host API in `dsh-voice-bridge/index.js`).
- Conventions and PR expectations: [CONTRIBUTING.md](CONTRIBUTING.md).

Project documentation:

- User overview & quick start: [README.md](README.md)
- Manual install, config, troubleshooting: [docs/SETUP.md](docs/SETUP.md)
- Design records: [docs/DESIGN-NOTES.md](docs/DESIGN-NOTES.md)
- Verification record: [docs/TESTING.md](docs/TESTING.md)
- Plugin market index: [docs/PUBLISHING.md](docs/PUBLISHING.md)
