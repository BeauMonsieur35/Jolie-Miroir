namespace JolieMiroir;

// Son de l'explosion colorée, calculé par nous : un « pouf » doux, un souffle, puis une pluie de clochettes.
public static class Boom
{
    public const int Rate = 44100;
    private const double Lasts = 1.7;

    // Dé secoué puis lancé : des petits chocs secs, de plus en plus espacés.
    public static short[] Rattle()
    {
        var sound = new double[(int)(Rate * 0.9)];
        var dice = new Random(11);
        var at = 0.0;
        for (var k = 0; k < 9; k++)
        {
            var (note, force) = (900 + dice.NextDouble() * 900, 9000 * (1 - k * 0.08));
            for (var i = (int)(at * Rate); i < sound.Length; i++)
            {
                var t = (double)i / Rate - at;
                if (t > 0.06) break;
                sound[i] += force * Math.Exp(-t * 90) * (Math.Sin(Math.Tau * note * t) + 0.5 * (dice.NextDouble() * 2 - 1));
            }

            at += 0.035 + k * 0.012;
        }

        return Array.ConvertAll(sound, s => (short)Math.Clamp(s, -32000, 32000));
    }

    // Pièce lancée du pouce : deux notes claires qui s'éteignent, en tremblant comme elle tourne.
    public static short[] Ting()
    {
        var sound = new short[(int)(Rate * 0.9)];
        for (var i = 0; i < sound.Length; i++)
        {
            var t = (double)i / Rate;
            var shape = Math.Min(1, t / 0.002) * Math.Exp(-t * 5.5) * (0.75 + 0.25 * Math.Cos(Math.Tau * 9 * t)) * Math.Min(1, (sound.Length - i) / (0.1 * Rate));
            sound[i] = (short)(9000 * shape * (Math.Sin(Math.Tau * 2960 * t) + 0.6 * Math.Sin(Math.Tau * 4435 * t) + 0.3 * Math.Exp(-t * 20) * Math.Sin(Math.Tau * 7100 * t)));
        }

        return sound;
    }

    public static short[] Make()
    {
        var sound = new double[(int)(Rate * Lasts)];
        var dice = new Random(7); // toujours le même son

        double phase = 0, soft = 0, softer = 0;
        for (var i = 0; i < sound.Length; i++)
        {
            var t = (double)i / Rate;
            var rise = Math.Min(1, t / 0.004);
            // Le coup : une note grave qui tombe.
            phase += Math.Tau * (62 + 150 * Math.Exp(-t * 26)) / Rate;
            sound[i] += 0.8 * rise * Math.Exp(-t * 11) * Math.Sin(phase);
            // Le souffle : un bruit de plus en plus sourd.
            var open = 0.02 + 0.4 * Math.Exp(-t * 13);
            soft += open * (dice.NextDouble() * 2 - 1 - soft);
            softer += open * (soft - softer);
            sound[i] += 1.1 * rise * Math.Exp(-t * 7) * softer;
        }

        // Les clochettes : gamme de cinq notes, serrées au début puis plus rares, comme les confettis.
        double[] notes = [1046.5, 1174.7, 1318.5, 1568, 1760, 2093, 2349.3, 2637, 3136];
        const int bells = 16;
        for (var b = 0; b < bells; b++)
        {
            var at = 0.05 + 0.85 * Math.Pow((double)b / bells, 1.5) + dice.NextDouble() * 0.02;
            var note = notes[Math.Min(notes.Length - 1, b * notes.Length / bells + dice.Next(-1, 2) is var n && n < 0 ? 0 : n)];
            var force = 0.17 * (1 - 0.6 * b / bells);
            for (var i = (int)(at * Rate); i < sound.Length; i++)
            {
                var t = (double)i / Rate - at;
                if (t < 0) continue;
                sound[i] += force * Math.Min(1, t / 0.002) * (Math.Exp(-t * 7) * Math.Sin(Math.Tau * note * t) + 0.35 * Math.Exp(-t * 14) * Math.Sin(Math.Tau * note * 2.76 * t));
            }
        }

        // Fin en douceur, force réglée une fois pour toutes.
        var end = 0.25 * Rate;
        for (var i = 0; i < sound.Length; i++) sound[i] *= Math.Min(1, (sound.Length - i) / end);
        var peak = sound.Max(Math.Abs);
        // Une fois et demie la force de départ ; les pointes sont arrondies au lieu de grésiller.
        return Array.ConvertAll(sound, s => (short)(Math.Tanh(s / peak * 26000 / 32767 * 1.5) * 32000));
    }
}
