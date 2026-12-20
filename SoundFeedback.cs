#pragma warning disable CS0618
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace FifineAm8Control;

/// <summary>
/// Generates a soft, subtle two-tone sine chime for Mute / Unmute confirmation.
/// </summary>
public static class SoundFeedback
{
    public static void PlayMuteChime(bool muted, string? outputDeviceId = null)
    {
        Task.Run(() =>
        {
            try
            {
                const int sampleRate = 48000;
                double f1 = muted ? 620.0 : 480.0;
                double f2 = muted ? 420.0 : 680.0;
                int toneSamples = (int)(sampleRate * 0.055); // 55ms per tone
                int gapSamples = (int)(sampleRate * 0.015);
                int total = toneSamples * 2 + gapSamples;

                var floats = new float[total * 2]; // stereo
                WriteTone(floats, 0, toneSamples, sampleRate, f1, 0.085f);
                WriteTone(floats, toneSamples + gapSamples, toneSamples, sampleRate, f2, 0.085f);

                var bytes = new byte[floats.Length * 4];
                Buffer.BlockCopy(floats, 0, bytes, 0, bytes.Length);

                var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
                using var ms = new MemoryStream(bytes);
                using var reader = new RawSourceWaveStream(ms, waveFormat);

                using var enumerator = new MMDeviceEnumerator();
                using var dev = !string.IsNullOrEmpty(outputDeviceId)
                    ? enumerator.GetDevice(outputDeviceId)
                    : enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

                using var output = new WasapiOut(dev, AudioClientShareMode.Shared, true, 40);
                output.Init(reader);
                output.Play();
                Thread.Sleep(190);
                output.Stop();
            }
            catch
            {
                // Non-critical feedback sound
            }
        });
    }

    private static void WriteTone(float[] stereoBuf, int startSample, int length, int sampleRate, double freq, float amp)
    {
        for (int i = 0; i < length; i++)
        {
            double t = i / (double)sampleRate;
            // Smooth sine envelope (fade in/out) to prevent clicks
            double env = Math.Sin(Math.PI * i / length);
            float s = (float)(Math.Sin(2.0 * Math.PI * freq * t) * amp * env);
            int idx = (startSample + i) * 2;
            stereoBuf[idx] = s;
            stereoBuf[idx + 1] = s;
        }
    }
}
