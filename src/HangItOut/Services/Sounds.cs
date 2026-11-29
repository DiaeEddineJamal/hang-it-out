using System.Runtime.InteropServices;
using HangItOut.Model;

namespace HangItOut.Services;

/// Two small sounds of the app's own, made in code: a bright tink when
/// something hangs, a soft pop when it lets go. Played quietly, and only
/// when "Sounds" is on.
internal static partial class Sounds
{
    private static readonly byte[] s_tink = Make(seconds: 0.16, volume: 0.35, t =>
        Math.Exp(-t * 32) * (Math.Sin(2 * Math.PI * 1975 * t) * 0.7 + Math.Sin(2 * Math.PI * 3950 * t) * 0.3 * Math.Exp(-t * 30)));

    private static readonly byte[] s_pop = Make(seconds: 0.11, volume: 0.25, t =>
    {
        // A pitch that falls quickly, like a clothespin letting go.
        var f = 520 * Math.Exp(-t * 18) + 140;
        return Math.Exp(-t * 45) * Math.Sin(2 * Math.PI * f * t);
    });

    // The bytes stay put for as long as the app runs: Windows reads them
    // while it plays, after the call has returned.
    private static readonly GCHandle s_tinkPinned = GCHandle.Alloc(s_tink, GCHandleType.Pinned);
    private static readonly GCHandle s_popPinned = GCHandle.Alloc(s_pop, GCHandleType.Pinned);

    public static void Hang() => Play(s_tinkPinned);
    public static void LetGo() => Play(s_popPinned);

    private static void Play(GCHandle wave)
    {
        if (!Settings.Current.Sounds) return;
        PlaySound(wave.AddrOfPinnedObject(), 0, 0x0004 | 0x0001 | 0x0002 /* SND_MEMORY | SND_ASYNC | SND_NODEFAULT */);
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);

    /// A 16-bit mono WAV, with soft edges so it never clicks.
    private static byte[] Make(double seconds, double volume, Func<double, double> wave)
    {
        const int Rate = 44100;
        var samples = (int)(Rate * seconds);
        var data = new byte[44 + samples * 2];
        void Text(int at, string s) { for (var i = 0; i < 4; i++) data[at + i] = (byte)s[i]; }
        void Int(int at, int v) => BitConverter.TryWriteBytes(data.AsSpan(at, 4), v);
        void Short(int at, short v) => BitConverter.TryWriteBytes(data.AsSpan(at, 2), v);
        Text(0, "RIFF"); Int(4, data.Length - 8); Text(8, "WAVE");
        Text(12, "fmt "); Int(16, 16); Short(20, 1); Short(22, 1); Int(24, Rate); Int(28, Rate * 2); Short(32, 2); Short(34, 16);
        Text(36, "data"); Int(40, samples * 2);
        for (var i = 0; i < samples; i++)
        {
            var t = i / (double)Rate;
            var fadeIn = Math.Min(1, i / (Rate * 0.002));
            Short(44 + i * 2, (short)(Math.Clamp(wave(t) * volume * fadeIn, -1, 1) * short.MaxValue));
        }
        return data;
    }
}
