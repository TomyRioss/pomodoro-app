using System.Drawing.Drawing2D;
using System.Media;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pomodoro;

sealed class Alarm
{
    public static readonly (string Key, string Label)[] Tones = { ("sharp", "Sharp"), ("gentle", "Gentle"), ("bell", "Bell"), ("pulse", "Pulse") };
    const int Rate = 44100;
    static readonly double[] PulseOffsets = { 0, 0.22, 0.44 };

    readonly Dictionary<string, byte[]> wavs = new();
    readonly System.Windows.Forms.Timer repeat = new() { Interval = 1800 };
    SoundPlayer? player;
    public string Tone = "sharp";

    public Alarm()
    {
        foreach (var (k, _) in Tones) wavs[k] = Build(k);
        repeat.Tick += (_, _) => Beep();
    }

    public void Start() { Beep(); repeat.Start(); }
    public void Stop() { repeat.Stop(); player?.Stop(); }

    void Beep()
    {
        try
        {
            player?.Dispose();
            player = new SoundPlayer(new MemoryStream(wavs.TryGetValue(Tone, out var w) ? w : wavs["sharp"]));
            player.Play();
        }
        catch { }
    }

    static byte[] Build(string tone) => tone switch
    {
        "gentle" => Wav(0.9, t => t < 0.3 ? 520 : 440, Sine, t => Env(0.15, t, 0.9)),
        "bell" => Wav(1.4, _ => 1047, Sine, t => Env(0.3, t, 1.4)),
        "pulse" => Wav(0.62, _ => 740, Tri, t =>
        {
            foreach (var o in PulseOffsets) if (t >= o && t < o + 0.18) return Env(0.22, t - o, 0.18);
            return 0;
        }),
        _ => Wav(0.5, t => t < 0.12 || t >= 0.24 ? 880 : 660, Square, t => Env(0.26, t, 0.5)),
    };

    static double Env(double g0, double t, double T) => g0 * Math.Pow(0.001 / g0, t / T);
    static double Sine(double p) => Math.Sin(2 * Math.PI * p);
    static double Square(double p) => p < 0.5 ? 1 : -1;
    static double Tri(double p) => 4 * Math.Abs(p - 0.5) - 1;

    static byte[] Wav(double dur, Func<double, double> freq, Func<double, double> wave, Func<double, double> gain)
    {
        int n = (int)(dur * Rate);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        double phase = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            w.Write((short)(Math.Clamp(wave(phase) * gain(t), -1, 1) * 32767));
            phase += freq(t) / Rate;
            phase -= Math.Floor(phase);
        }
        w.Flush();
        return ms.ToArray();
    }
}

