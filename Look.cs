using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace JolieMiroir;

// Apparence complète, dans le format du jeu : 26 octets (race, visage, coiffure, couleurs…).
public sealed class Look : IEquatable<Look>
{
    public const int Size = 26;
    private readonly byte[] bytes;

    public Look(ReadOnlySpan<byte> from) => bytes = from[..Size].ToArray();
    public Look(CustomizeData from) : this(from.Data) { }

    public byte Tribe => bytes[4];
    public byte Sex => bytes[1];
    public int Race => (Tribe + 1) / 2;
    public byte[] Bytes => bytes.ToArray();
    public bool Valid => Check(bytes);
    public bool Npc => bytes[5] > 200 || bytes[6] > 200 || bytes[2] != 1; // visage, coiffure ou corps qu'un joueur ne peut pas avoir

    public static bool Check(byte[]? look) => look is { Length: Size } && look[4] is >= 1 and <= 16 && look[1] <= 1;

    public CustomizeData Data
    {
        get
        {
            var data = new CustomizeData();
            bytes.CopyTo(data.Data);
            return data;
        }
    }

    public bool Equals(Look? other) => other != null && bytes.AsSpan().SequenceEqual(other.bytes);
    public override bool Equals(object? other) => Equals(other as Look);
    public override int GetHashCode() => HashCode.Combine(bytes[4], bytes[5], bytes[6]);
}

// Ce que le personnage montre : apparence et tenue. Ne change plus une fois créé.
// Voice : numéro de voix du jeu ; 0 : la vraie.
// Beast : le corps d'une créature, à la place de tout le reste (Métamorphose).
public sealed record Skin(Look Look, Outfit Outfit, byte Voice) { public Beast? Beast { get; init; } }
