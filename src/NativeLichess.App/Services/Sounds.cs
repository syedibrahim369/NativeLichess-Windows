using System.Runtime.InteropServices;
using NativeLichess.Chess;

namespace NativeLichess.Services;

/// <summary>
/// Short sounds for moves, captures, checks, the end of a game and mistakes. They are synthesised
/// when the app starts (no sound files) and played with the Windows PlaySound API, which is quick and
/// needs nothing else. Off when the Sounds setting is off.
/// </summary>
public static class Sounds
{
    private const int Rate = 44100;
    private const uint SndAsync = 0x0001, SndNoDefault = 0x0002, SndMemory = 0x0004;

    // PlaySound reads the buffer while it plays, so the buffers are pinned (never moved by the GC).
    private static readonly Lazy<byte[]> MoveWav = new(() => Wav(Tap(1150, 0.060, 0.012, 0.9)));
    private static readonly Lazy<byte[]> CaptureWav = new(() => Wav(Mix(Tap(820, 0.090, 0.018, 1.0), Delay(Tap(1300, 0.050, 0.010, 0.55), 0.028))));
    private static readonly Lazy<byte[]> CheckWav = new(() => Wav(Mix(Tap(1150, 0.060, 0.012, 0.8), Delay(Tone([988], 0.14, 0.05, 0.28), 0.03))));
    private static readonly Lazy<byte[]> EndWav = new(() => Wav(Mix(Tone([523.25], 0.45, 0.16, 0.45), Delay(Tone([783.99], 0.55, 0.2, 0.42), 0.16))));
    private static readonly Lazy<byte[]> ErrorWav = new(() => Wav(Buzz(155, 0.18, 0.35)));

    // A byte[] is passed as a pointer to its data; the arrays live in the pinned heap, so the pointer
    // stays valid while the sound plays after the call returns.
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(byte[]? sound, IntPtr module, uint flags);

    private static bool Enabled => AppSettings.Current.Sounds;

    /// <summary>The sound for a move: check, capture or a plain move.</summary>
    public static void PlayMove(Position before, Move move)
    {
        if (!Enabled) return;
        var after = before.Play(move);
        Play(after.IsCheck ? CheckWav.Value : before.IsCapture(move) ? CaptureWav.Value : MoveWav.Value);
    }

    public static void GameEnd()
    {
        if (Enabled) Play(EndWav.Value);
    }

    public static void Error()
    {
        if (Enabled) Play(ErrorWav.Value);
    }

    private static void Play(byte[] wav)
    {
        try
        {
            PlaySound(wav, IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    // ------------------------------------------------------------------ synthesis

    /// <summary>A knock on wood: a burst of noise through a resonant filter, with a low thump under it.</summary>
    private static float[] Tap(double resonance, double seconds, double decay, double gain)
    {
        int n = (int)(seconds * Rate);
        var samples = new float[n];
        var random = new Random(7);
        double r = 0.985, w = 2 * Math.PI * resonance / Rate;
        double a1 = 2 * r * Math.Cos(w), a2 = -r * r;
        double y1 = 0, y2 = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            double envelope = Math.Exp(-t / decay);
            double noise = (random.NextDouble() * 2 - 1) * envelope;
            double y = 0.12 * noise + a1 * y1 + a2 * y2;
            y2 = y1;
            y1 = y;
            double thump = Math.Sin(2 * Math.PI * 170 * t) * Math.Exp(-t / (decay * 1.4));
            samples[i] = (float)(gain * (y * 0.9 + thump * 0.35) * Math.Min(1, i / 40.0));
        }
        return Normalize(samples, 0.55 * gain);
    }

    /// <summary>A soft bell-like note: a sine with a quieter octave, fading out.</summary>
    private static float[] Tone(double[] frequencies, double seconds, double decay, double gain)
    {
        int n = (int)(seconds * Rate);
        var samples = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            double v = 0;
            foreach (double f in frequencies)
                v += Math.Sin(2 * Math.PI * f * t) + 0.3 * Math.Sin(4 * Math.PI * f * t) + 0.12 * Math.Sin(6 * Math.PI * f * t);
            double attack = Math.Min(1, t / 0.006);
            samples[i] = (float)(gain * v / frequencies.Length * attack * Math.Exp(-t / decay));
        }
        return samples;
    }

    /// <summary>A low, short buzz for a wrong move.</summary>
    private static float[] Buzz(double frequency, double seconds, double gain)
    {
        int n = (int)(seconds * Rate);
        var samples = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            double v = Math.Tanh(3 * Math.Sin(2 * Math.PI * frequency * t)) * 0.7 + 0.3 * Math.Sin(2 * Math.PI * frequency * 1.5 * t);
            double envelope = Math.Min(1, t / 0.005) * Math.Min(1, (seconds - t) / 0.04);
            samples[i] = (float)(gain * v * envelope);
        }
        return samples;
    }

    private static float[] Delay(float[] samples, double seconds)
    {
        int offset = (int)(seconds * Rate);
        var result = new float[samples.Length + offset];
        Array.Copy(samples, 0, result, offset, samples.Length);
        return result;
    }

    private static float[] Mix(float[] a, float[] b)
    {
        var result = new float[Math.Max(a.Length, b.Length)];
        for (int i = 0; i < result.Length; i++)
            result[i] = (i < a.Length ? a[i] : 0) + (i < b.Length ? b[i] : 0);
        return result;
    }

    private static float[] Normalize(float[] samples, double peak)
    {
        float max = samples.Length == 0 ? 0 : samples.Max(Math.Abs);
        if (max <= 0) return samples;
        float scale = (float)(peak / max);
        for (int i = 0; i < samples.Length; i++) samples[i] *= scale;
        return samples;
    }

    /// <summary>16-bit mono PCM WAV in a pinned array.</summary>
    internal static byte[] Wav(float[] samples)
    {
        int dataBytes = samples.Length * 2;
        var wav = GC.AllocateArray<byte>(44 + dataBytes, pinned: true);
        using var stream = new MemoryStream(wav);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);        // PCM
        w.Write((short)1);        // mono
        w.Write(Rate);
        w.Write(Rate * 2);        // bytes per second
        w.Write((short)2);        // block align
        w.Write((short)16);       // bits per sample
        w.Write("data"u8);
        w.Write(dataBytes);
        foreach (float s in samples) w.Write((short)Math.Clamp(s * 32767, -32768, 32767));
        return wav;
    }
}
