# Third-party components and model sources

dsh-speakdive's own code is MIT-licensed (see [LICENSE](LICENSE)). It builds on the following
components, models and services. **None of their code or weights are vendored in this repository**
(except the tiny metadata `config/keywords.txt` keyword list, which is ours). The prebuilt
VoiceWake release zips are compiled from this repository's source and include binaries of the
Apache-2.0 / MIT components below; those zips also ship `LICENSE` and this notice.

| Component | Use | License / source |
|---|---|---|
| [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 2.0.4 (`org.k2fsa.sherpa.onnx` NuGet) | KWS (keyword spotting) + SenseVoice ASR runtime | Apache-2.0 |
| [NAudio](https://github.com/naudio/NAudio) 2.2.1 | Play Edge-TTS mp3 replies (`WaveOutEvent` + `AudioFileReader`) | MIT |
| [.NET 8](https://dotnet.microsoft.com/) Desktop Runtime / SDK | VoiceWake WinForms app | MIT |
| [KWS model](https://github.com/k2-fsa/sherpa-onnx/releases/tag/kws-models): `sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20` | Offline wake-word detection | from k2-fsa/sherpa-onnx releases (upstream repo Apache-2.0); downloaded by script, not committed |
| [SenseVoice-small](https://github.com/FunAudioLLM/SenseVoice) (`sensevoice-official` int8 ONNX, via [csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17](https://huggingface.co/csukuangfj/sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17)) | Offline speech recognition | upstream SenseVoice is MIT; see the model card for the converted weights |
| [edge-tts](https://github.com/rany2/edge-tts) (Python package, pinned commit `cb000db4`) | Neural voice synthesis for spoken replies | **LGPL-3.0-only AND MIT**. Installed separately by pip; invoked as a subprocess (`scripts/edge_tts_helper.py`), not linked or vendored. |
| Microsoft Edge Read Aloud voices (`zh-CN-XiaoxiaoNeural` etc.) | Online TTS service | Microsoft service; independent from this project - service availability and terms may change |
| [DeepSeek Harness](https://deepseek-harness.github.io/deepseek-harness/) (DSH) | Host runtime, CUA, agent loop, plugin loader; **not bundled** | its own license/terms (use of DSH is required to run the bridge) |
| DeepSeek models (e.g. `deepseek-v4.1-flash-1214`) | Computer-use / reasoning | via your DeepSeek account or model provider; usage billed/limited by them |

## Notes

- **Model files are downloaded on demand** by `scripts/download-models.ps1` (~260 MB) and are
  excluded from Git. Review the upstream model cards/terms before redistribution.
- **TTS text** is sent to Microsoft's Edge Read Aloud endpoint when `ttsEnabled` is true.
  Set `"ttsEnabled": false` in `config/settings.json` for a fully local (text-only) reply.
- **Tool dependencies**: DeepSeek Harness is a separate product; check its license before use.
- Trademarks (DeepSeek, DeepSeek Harness, Microsoft Edge, etc.) belong to their owners.
  dsh-speakdive is a community prototype and is not endorsed by DeepSeek or Microsoft.
- If you redistribute a built binary, ship the applicable third-party license texts alongside it.
  The prebuilt release zips do this. Model weights are **not** included in release zips; they are
  downloaded on demand from their upstream sources.
