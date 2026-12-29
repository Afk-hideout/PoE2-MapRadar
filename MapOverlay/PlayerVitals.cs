namespace Poe2Map;

/// <summary>
///     Oyuncunun can / mana / energy shield havuzlari. Life bileseninde her havuz bir yapi: +0x08 bilesenin
///     kendi adresi (kendini dogrulama), +0x10 sabit rezerv, +0x14 yuzde rezerv (2023 = %20.23),
///     +0x2C toplam, +0x30 simdiki. Canli olcum 05.12.2026: can +0x1B0 (1126/1137), mana +0x208 (582/582),
///     ES +0x248 (802/826); ucunde de geri isaretci tuttu.
/// </summary>
internal static class PlayerVitals
{
    private const int LifeAt = 0x1B0;
    private const int ManaAt = 0x208;
    private const int EsAt = 0x248;
    private const int Size = 0x34;

    internal readonly record struct Pool(int Current, int Total, int Usable)
    {
        /// <summary>Rezerv disindaki bolumun doluluk yuzdesi; havuz yoksa null.</summary>
        internal int? Percent => this.Usable > 0 ? (int)Math.Clamp(100L * this.Current / this.Usable, 0, 100) : null;

        public override string ToString() => $"{this.Current}/{this.Usable}";
    }

    internal readonly record struct Vitals(Pool Life, Pool Mana, Pool Es);

    internal static Vitals? Read(IntPtr h, ulong life)
    {
        if (At(h, life, LifeAt) is not { } hp || At(h, life, ManaAt) is not { } mana || At(h, life, EsAt) is not { } es)
        {
            return null;
        }

        return new Vitals(hp, mana, es);
    }

    private static Pool? At(IntPtr h, ulong life, int offset)
    {
        var b = new byte[Size];
        if (!EntityReader.Read(h, life + (ulong)offset, b) || BitConverter.ToUInt64(b, 0x08) != life) { return null; }

        var flat = BitConverter.ToInt32(b, 0x10);
        var percent = BitConverter.ToInt32(b, 0x14);
        var total = BitConverter.ToInt32(b, 0x2C);
        var current = BitConverter.ToInt32(b, 0x30);
        if (total is < 0 or > 10_000_000 || current < 0 || current > total) { return null; }

        var usable = total - flat - (int)Math.Ceiling(percent / 10000.0 * total);
        return new Pool(current, total, Math.Max(0, usable));
    }
}