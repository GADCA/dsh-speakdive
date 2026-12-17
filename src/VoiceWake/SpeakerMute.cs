using NAudio.CoreAudioApi;

namespace VoiceWake;

/// <summary>
/// Mute every active playback endpoint while VoiceWake is actively listening to the user
/// (Woken / Recognizing), then restore exactly the mute states it changed. This keeps music,
/// video and other apps from stopping the local ASR/endpoint, without touching capture devices.
/// </summary>
internal static class SpeakerMute
{
    private static readonly object Gate = new();
    private static readonly List<(string Id, bool WasMuted)> Saved = new();
    private static bool _active;

    public static bool IsActive
    {
        get { lock (Gate) return _active; }
    }

    public static void MuteForListening()
    {
        lock (Gate)
        {
            if (_active) return;
            try
            {
                using var en = new MMDeviceEnumerator();
                var devices = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                int count = 0;
                int changed = 0;
                foreach (var dev in devices)
                {
                    try
                    {
                        string id = dev.ID;
                        var vol = dev.AudioEndpointVolume;
                        bool was = vol.Mute;
                        Saved.Add((id, was));
                        count++;
                        if (!was) { vol.Mute = true; changed++; }
                    }
                    catch (Exception ex) { Log.Warn("speaker mute: endpoint failed: " + ex.Message); }
                    finally { try { dev.Dispose(); } catch { } }
                }
                _active = count > 0;
                Log.Info($"speaker mute: listening -> {changed} of {count} active render endpoint(s) newly muted");
            }
            catch (Exception ex) { Log.Warn("speaker mute: enumerate failed: " + ex.Message); }
        }
    }

    public static void RestoreAfterListening()
    {
        lock (Gate)
        {
            if (!_active && Saved.Count == 0) return;
            try
            {
                var wanted = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var s in Saved) wanted[s.Id] = s.WasMuted;
                using var en = new MMDeviceEnumerator();
                var devices = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                int restored = 0;
                foreach (var dev in devices)
                {
                    try
                    {
                        if (wanted.TryGetValue(dev.ID, out bool was))
                        {
                            dev.AudioEndpointVolume.Mute = was;
                            restored++;
                        }
                    }
                    catch (Exception ex) { Log.Warn("speaker mute: restore endpoint failed: " + ex.Message); }
                    finally { try { dev.Dispose(); } catch { } }
                }
                Log.Info($"speaker mute: restored {restored}/{Saved.Count} render endpoint(s)");
            }
            catch (Exception ex) { Log.Warn("speaker mute: restore enumerate failed: " + ex.Message); }
            finally { Saved.Clear(); _active = false; }
        }
    }
}
