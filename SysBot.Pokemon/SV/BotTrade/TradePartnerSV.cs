using System.Buffers.Binary;
using PKHeX.Core;

namespace SysBot.Pokemon;

public sealed class TradePartnerSV(TradeMyStatus9 info)
{
    public string TID7 { get; } = info.TID7.ToString("D6");
    public string SID7 { get; } = info.SID7.ToString("D4");
    public string TrainerName { get; } = info.OT;
    public TradeMyStatus9 MyInfo { get; } = info;
}

public sealed class TradeMyStatus9 : ITradePartner
{
    public readonly byte[] Data = new byte[0x30];

    public uint SID7 => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(0)) / 1_000_000;
    public uint TID7 => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(0)) % 1_000_000;

    public int Game => Data[4];
    public int Gender => Data[5];
    public int Language => Data[6];

    public string OT => StringConverter8.GetString(Data.AsSpan(8, 24));
}

public sealed class SurpriseTradePartnerSV(SurpriseTradeMyStatus9 info)
{
    public string TID7 { get; } = info.TID7.ToString("D6");
    public string SID7 { get; } = info.SID7.ToString("D4");
    public string TrainerName { get; } = info.OT;
    public SurpriseTradeMyStatus9 MyInfo { get; } = info;

    public PK9 Pokemon => MyInfo.Pokemon;
    public bool WillTradeEvolve => MyInfo.IsValid && TradeEvolutions.WillTradeEvolve(Pokemon.Species, Pokemon.Form, Pokemon.HeldItem);
    public bool IsValid => MyInfo.IsValid;

    public string FormatLogSummary() =>
        $"Surprise Trade partner: {TrainerName} (TID: {TID7}, SID: {SID7}, Language: {(LanguageID)MyInfo.Language}) Sending: {(Species)MyInfo.Pokemon.Species}";
}

public sealed class SurpriseTradeMyStatus9 : ITradePartner
{
    public readonly byte[] Data = new byte[0x16C];
    private readonly bool _hasFullPokemon = true;
    private PK9? _pokemon;

    public SurpriseTradeMyStatus9(ReadOnlySpan<byte> data)
    {
        _hasFullPokemon = data.Length >= 0x168;
        data[..Math.Min(data.Length, Data.Length)].CopyTo(Data);
    }

    public uint SID7 => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(0x1C)) / 1_000_000;
    public uint TID7 => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(0x1C)) % 1_000_000;

    public int Game => Data[0x169];
    public int Gender => Data[0x1A];
    public int Language => Data[0x1B];

    public string OT => StringConverter8.GetString(Data.AsSpan(0, 26));

    public PK9 Pokemon => _pokemon ??= _hasFullPokemon
        ? new PK9(Data.AsSpan(0x20, 0x148).ToArray())
        : new PK9();

    public bool IsValid => _hasFullPokemon && Pokemon is { ChecksumValid: true, Species: not 0 };
}
