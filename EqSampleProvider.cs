using NAudio.Dsp;
using NAudio.Wave;

namespace FifineAm8Control;

public sealed class EqBandSetting
{
    public float Frequency { get; set; }
    public float GainDb { get; set; }
    public float Q { get; set; } = 1.0f;
}

public sealed class EqSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly object _lock = new();
    private BiQuadFilter[,] _filters;
    private EqBandSetting[] _bands;

    public WaveFormat WaveFormat => _source.WaveFormat;
    public bool Enabled { get; set; } = true;

    public EqSampleProvider(ISampleProvider source, EqBandSetting[] bands)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        _bands = bands;
        _filters = new BiQuadFilter[_channels, bands.Length];
        RebuildFilters();
    }

    public void UpdateBands(EqBandSetting[] bands, bool enabled)
    {
        lock (_lock)
        {
            _bands = bands;
            Enabled = enabled;
            RebuildFilters();
        }
    }

    private void RebuildFilters()
    {
        int sr = _source.WaveFormat.SampleRate;
        _filters = new BiQuadFilter[_channels, _bands.Length];
        for (int ch = 0; ch < _channels; ch++)
        {
            for (int b = 0; b < _bands.Length; b++)
            {
                float freq = Math.Clamp(_bands[b].Frequency, 20f, sr * 0.45f);
                float q = Math.Clamp(_bands[b].Q, 0.3f, 8.0f);
                float gain = Math.Clamp(_bands[b].GainDb, -12f, 12f);
                _filters[ch, b] = BiQuadFilter.PeakingEQ(sr, freq, q, gain);
            }
        }
    }

    public int Read(Span<float> buffer)
    {
        int read = _source.Read(buffer);
        if (!Enabled || read == 0) return read;

        lock (_lock)
        {
            int bandCount = _bands.Length;
            for (int n = 0; n < read; n++)
            {
                int ch = n % _channels;
                float s = buffer[n];
                for (int b = 0; b < bandCount; b++)
                {
                    s = _filters[ch, b].Transform(s);
                }
                buffer[n] = Math.Clamp(s, -1.0f, 1.0f);
            }
        }
        return read;
    }

    public int Read(float[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
}
