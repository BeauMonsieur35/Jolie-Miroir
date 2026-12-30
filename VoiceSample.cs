using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace JolieMiroir;

// Cris d'une voix, lus dans les fichiers du jeu et remis à la même force.
public static class VoiceSample
{
    public const int Most = 5; // cris proposés par voix
    private static readonly int[] Steps = { 230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230 };
    private static readonly int[] First = { 256, 512, 0, 192, 240, 460, 392 }, Second = { 0, -256, 0, 64, 0, -208, -232 };

    // Numéro de fichier d'une voix, selon la même règle que le jeu : les voix empruntées à un autre peuple ont une version à elles.
    public static int FileOf(int voice, int tribe)
    {
        int race, sex, letter, kind;
        if (voice < 97) (race, sex, letter, kind) = (voice - 1 >> 4, voice - 1 >> 3 & 1, voice - 1 >> 1 & 3, voice - 1 & 1);
        else (race, sex, letter, kind) = ((voice - 97) / 24 + 6, (voice - 97) % 24 / 12, (voice - 97) % 24 / 3 & 3, (voice - 97) % 3);
        var body = tribe switch { 1 => 0, 2 => 3, 3 or 4 => 2, 5 or 6 => 1, 7 or 8 => 4, 9 or 10 => 5, 11 or 12 => 6, 13 or 14 => 7, _ => 8 };
        var place = body * 6 + (body == race ? kind : 2);
        return (body >= 7 ? 17301 + place - 42 : 7301 + place) + letter * 50 + sex * 3;
    }

    // Les cris d'une voix, du plus puissant au plus doux : ni trop courts pour être compris, ni trop longs.
    public static List<(short[] Sound, int Rate)> Cries(int voice, int tribe, Func<string, byte[]?> read)
    {
        var all = new List<(short[] Sound, int Rate, double Force)>();
        for (var i = 0; i < 20; i++)
            if (read($"sound/voice/Vo_Emote/{FileOf(voice, tribe):0000}{i:000}.scd") is { } file && Decode(file, out var rate) is { Length: > 0 } sound)
                all.Add((Trim(sound), rate, Force(sound, rate)));
        var good = all.Where(s => s.Sound.Length > 0.5 * s.Rate && s.Sound.Length < 3.2 * s.Rate).ToList();
        return (good.Count >= 2 ? good : all).OrderByDescending(s => s.Force).Take(Most).Select(s => (Level(s.Sound, s.Force), s.Rate)).ToList();
    }

    // Son du jeu au format « Microsoft ADPCM », une voie ; null : autre format.
    public static short[]? Decode(byte[] d, out int rate)
    {
        rate = 0;
        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at));
        int Short(int at) => BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(at));
        try
        {
            var audio = Int(Int(Short(14) + 12));
            var (length, ways, format) = (Int(audio), Int(audio + 4), Int(audio + 12));
            rate = Int(audio + 8);
            if (format != 12 || ways != 1 || rate is < 8000 or > 96000) return null;
            var block = Short(audio + 32 + 12);
            var start = audio + 32 + Int(audio + 24);
            var end = Math.Min(d.Length, start + length);
            if (block < 8) return null;
            var made = new List<short>(length * 2);
            for (var b = start; b + 7 <= end; b += block)
            {
                int kind = d[b], step = Short(b + 1), last = Short(b + 3), before = Short(b + 5);
                if (kind > 6) break;
                made.Add((short)before);
                made.Add((short)last);
                for (var k = b + 7; k < Math.Min(b + block, end); k++)
                    for (var half = 4; half >= 0; half -= 4)
                    {
                        var code = d[k] >> half & 15;
                        var next = Math.Clamp((last * First[kind] + before * Second[kind] >> 8) + (code > 7 ? code - 16 : code) * step, short.MinValue, short.MaxValue);
                        (before, last) = (last, next);
                        made.Add((short)next);
                        step = Math.Max(16, Steps[code] * step >> 8);
                    }
            }

            return made.ToArray();
        }
        catch (ArgumentOutOfRangeException) { return null; } // fichier abîmé
    }

    // Silence du début et de la fin.
    private static short[] Trim(short[] sound)
    {
        const int quiet = 300;
        var from = Array.FindIndex(sound, s => Math.Abs((int)s) > quiet);
        return from < 0 ? [] : sound[from..(Array.FindLastIndex(sound, s => Math.Abs((int)s) > quiet) + 1)];
    }

    // Force du passage le plus fort, sur un vingtième de seconde.
    private static double Force(short[] sound, int rate)
    {
        var most = 0.0;
        var window = rate / 20;
        for (var at = 0; at + window / 2 < sound.Length; at += window)
        {
            var part = sound.AsSpan(at, Math.Min(window, sound.Length - at));
            var sum = 0.0;
            foreach (var s in part) sum += (double)s * s;
            most = Math.Max(most, Math.Sqrt(sum / part.Length));
        }

        return most;
    }

    // Même force pour tous, sans saturer.
    private static short[] Level(short[] sound, double force)
    {
        var peak = sound.Length == 0 ? 1 : Math.Max(1, sound.Max(s => Math.Abs((int)s)));
        var gain = Math.Min(11500 / Math.Max(1, force), 32000.0 / peak);
        return Array.ConvertAll(sound, s => (short)(s * gain));
    }
}

// Joue un son directement sur la sortie de Windows : ni la distance de la caméra ni le volume du jeu ne l'étouffent.
public sealed unsafe class VoicePlayer : IDisposable
{
    private readonly Dictionary<(int Voice, int Tribe), List<(short[] Sound, int Rate)>> known = new();
    private readonly object door = new();
    private int turn;
    private Task work = Task.CompletedTask;

    // cry : rang du cri, en boucle. volume : de 0 à 1.
    public void Play(int voice, int tribe, int cry, float volume)
    {
        var mine = Interlocked.Increment(ref turn); // le son d'avant s'arrête
        work = work.ContinueWith(_ =>
        {
            try
            {
                if (mine != Volatile.Read(ref turn)) return;
                List<(short[] Sound, int Rate)>? cries;
                lock (door)
                    if (!known.TryGetValue((voice, tribe), out cries))
                        known[(voice, tribe)] = cries = VoiceSample.Cries(voice, tribe, path => Plugin.DataManager.GetFile(path)?.Data);
                if (cries.Count == 0) { Plugin.Log.Warning($"Aucun cri trouvé pour la voix {voice}, clan {tribe}"); return; }
                var (sound, rate) = cries[cry % cries.Count];
                Send(Array.ConvertAll(sound, s => (short)(s * volume)), rate, mine);
            }
            catch (Exception e) { Plugin.Log.Error(e, "Voix non jouée"); }
        }, TaskScheduler.Default);
    }

    // Un son déjà prêt.
    public void Play(Func<short[]> make, int rate, float volume)
    {
        var mine = Interlocked.Increment(ref turn);
        work = work.ContinueWith(_ =>
        {
            try { if (mine == Volatile.Read(ref turn)) Send(Array.ConvertAll(make(), s => (short)(s * volume)), rate, mine); }
            catch (Exception e) { Plugin.Log.Error(e, "Son non joué"); }
        }, TaskScheduler.Default);
    }

    public void Dispose()
    {
        Interlocked.Increment(ref turn);
        work.Wait(1000);
    }

    private void Send(short[] sound, int rate, int mine)
    {
        if (sound.Length == 0) return;
        var format = new Format { Tag = 1, Channels = 1, Rate = (uint)rate, Bytes = (uint)rate * 2, Block = 2, Bits = 16 };
        nint device;
        if (waveOutOpen(&device, 0xFFFFFFFF, &format, 0, 0, 0) is var error and not 0) { Plugin.Log.Warning($"Sortie audio indisponible : {error}"); return; }
        fixed (short* start = sound)
        {
            var head = new Header { Data = (byte*)start, Length = (uint)sound.Length * 2 };
            if (waveOutPrepareHeader(device, &head, (uint)sizeof(Header)) == 0)
            {
                if (waveOutWrite(device, &head, (uint)sizeof(Header)) == 0)
                    while ((Volatile.Read(ref head.Flags) & 1) == 0)
                    {
                        if (mine != Volatile.Read(ref turn)) waveOutReset(device);
                        Thread.Sleep(10);
                    }

                waveOutUnprepareHeader(device, &head, (uint)sizeof(Header));
            }
        }

        waveOutClose(device);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Block, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public byte* Data; public uint Length, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }

    [DllImport("winmm.dll")] private static extern uint waveOutOpen(nint* device, uint id, Format* format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(nint device, Header* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutWrite(nint device, Header* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(nint device, Header* header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveOutReset(nint device);
    [DllImport("winmm.dll")] private static extern uint waveOutClose(nint device);
}
