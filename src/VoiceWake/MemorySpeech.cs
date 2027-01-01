using System.Runtime.InteropServices;

namespace VoiceWake;

// Use the installed Windows Simplified Chinese desktop voice, never an arbitrary
// default voice. Render into RAM, then play through the ordinary duplex echo tap.
internal static class MemorySpeech
{
    internal static byte[] Render(string text)
    {
        var instances = new Stack<object>();
        dynamic Keep(object obj) { instances.Push(obj); return obj; }
        dynamic Create(string name) => Keep(Activator.CreateInstance(Type.GetTypeFromProgID(name, true)!)!);
        try
        {
            var voice = Create("SAPI.SpVoice");
            var voices = Keep(voice.GetVoices("Language=804", ""));
            for (int i = 0; i < voices.Count; i++)
            {
                var token = Keep(voices.Item(i));
                string id = token.Id;
                if (!id.EndsWith(@"\TTS_MS_ZH-CN_HUIHUI_11.0", StringComparison.OrdinalIgnoreCase)) continue;
                voice.Voice = token;
                var output = Create("SAPI.SpMemoryStream");
                var format = Keep(output.Format);
                format.Type = 22; // SAFT22kHz16BitMono
                output.Format = format;
                voice.AudioOutputStream = output;
                voice.Speak(text, 16); // SVSFIsNotXML. Notes are always plain text.
                byte[] samples = output.GetData();
                if (output.Format.Type != 22 || samples.Length < 2) break;
                return samples;
            }
            throw new InvalidOperationException("Windows 中文离线语音不可用");
        }
        finally
        {
            foreach (var instance in instances)
                if (Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
        }
    }
}
