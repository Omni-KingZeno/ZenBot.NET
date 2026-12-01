using PKHeX.Core;
using SysBot.Base;

namespace SysBot.Pokemon;

public class SurprisePool<T>(BaseConfig settings) : PokemonPoolBase<T, SurpriseTradeRequest<T>> where T : PKM, new()
{
    protected override string PoolName => nameof(SurprisePool<T>);
    protected override bool Randomized => settings.Shuffled;

    protected override bool ShouldAdd(T pk, LegalityAnalysis la)
    {
        if (DisallowRandomRecipientTrade(pk, la.EncounterMatch))
        {
            LogUtil.LogInfo($"SKIPPED: Provided file can't be Surprise traded: {pk.FileName}", PoolName);
            return false;
        }

        if (settings.Legality.ResetHOMETracker && pk is IHomeTrack h)
            h.Tracker = 0;

        return true;
    }

    protected override SurpriseTradeRequest<T> CreateRequest(T pkm, string fn) =>
        new(pkm, fn);

    public static bool DisallowRandomRecipientTrade(T pk, IEncounterTemplate enc)
    {
        if (pk.IsNicknamed && StringsUtil.IsSpammyString(pk.Nickname))
            return true;
        if (StringsUtil.IsSpammyString(pk.OriginalTrainerName) && !AutoLegalityWrapper.IsFixedOT(enc, pk))
            return true;

        return DisallowRandomRecipientTrade(pk);
    }
}

