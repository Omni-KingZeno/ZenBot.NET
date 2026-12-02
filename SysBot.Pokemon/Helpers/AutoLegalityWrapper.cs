using PKHeX.Core;
using PKHeX.Core.AutoMod;

namespace SysBot.Pokemon;

public static class AutoLegalityWrapper
{
    private static bool Initialized;

    public static void EnsureInitialized(LegalitySettings cfg)
    {
        if (Initialized)
            return;
        Initialized = true;
        InitializeAutoLegality(cfg);
    }

    public static void InitializeAutoLegality(LegalitySettings cfg)
    {
        EncounterEvent.RefreshMGDB(cfg.MGDBPath);
        InitializeTrainerDatabase(cfg);
        InitializeSettings(cfg);
    }

    // The list of encounter types in the priority we prefer if no order is specified.
    private static readonly EncounterTypeGroup[] EncounterPriority = [EncounterTypeGroup.Egg, EncounterTypeGroup.Slot, EncounterTypeGroup.Static, EncounterTypeGroup.Mystery, EncounterTypeGroup.Trade];

    private static void InitializeSettings(LegalitySettings cfg)
    {
        APILegality.SetAllLegalRibbons = cfg.SetAllLegalRibbons;
        APILegality.SetMatchingBalls = cfg.SetMatchingBalls;
        APILegality.ForceSpecifiedBall = cfg.ForceSpecifiedBall;
        APILegality.ForceLevel100for50 = cfg.ForceLevel100for50;
        Legalizer.EnableEasterEggs = cfg.EnableEasterEggs;
        APILegality.AllowTrainerOverride = cfg.AllowTrainerDataOverride;
        APILegality.AllowBatchCommands = cfg.AllowBatchCommands;
        APILegality.GameVersionPriority = cfg.GameVersionPriority;
        cfg.PriorityOrder = APILegality.PriorityOrder = SanitizePriorityOrder(cfg.PriorityOrder); // Clean this up because user can add duplicate or invalid entries.
        APILegality.SetBattleVersion = cfg.SetBattleVersion;
        APILegality.Timeout = cfg.Timeout;
        APILegality.Version = ValidSpeciesConverter.Version;

        var settings = ParseSettings.Settings;

        // As of February 2024, the default setting in PKHeX is Invalid for missing HOME trackers.
        // If the host wants to allow missing HOME trackers, we need to override the default setting.
        if (!cfg.EnableHOMETrackerCheck)
            settings.HOMETransfer.HOMETransferTrackerNotPresent = Severity.Fishy;

        settings.Handler.CheckActiveHandler = false;
        settings.WordFilter.CheckWordFilter = cfg.CheckWordFilter;
        cfg.SyncAllowedOTNicknames();

        // We need all the encounter types present, so add the missing ones at the end.
        var missing = EncounterPriority.Except(cfg.PrioritizeEncounters);
        cfg.PrioritizeEncounters.AddRange(missing);
        cfg.PrioritizeEncounters = [.. cfg.PrioritizeEncounters.Distinct()]; // Don't allow duplicates.
        EncounterMovesetGenerator.PriorityList = cfg.PrioritizeEncounters;
    }

    private static List<GameVersion> SanitizePriorityOrder(List<GameVersion> versionList)
    {
        var validVersions = Enum.GetValues<GameVersion>().Where(GameUtil.IsValidSavedVersion).Reverse().ToList();

        foreach (var ver in validVersions)
        {
            if (!versionList.Contains(ver))
                versionList.Add(ver); // Add any missing versions.
        }

        // Remove any versions in versionList that are not in validVersions and clean up duplicates in the process.
        return [.. versionList.Intersect(validVersions)];
    }

    private static void InitializeTrainerDatabase(LegalitySettings cfg)
    {
        var externalSource = cfg.GeneratePathTrainerInfo;
        if (Directory.Exists(externalSource))
            TrainerSettings.LoadTrainerDatabaseFromPath(externalSource);

        // Seed the Trainer Database with enough fake save files so that we return a generation sensitive format when needed.
        var fallback = GetDefaultTrainer(cfg);
        for (var context = (EntityContext)1; context <= Latest.Context; context++)
        {
            var versions = GameUtil.GetVersionsInGeneration(context, Latest.Version);
            foreach (var version in versions)
                RegisterIfNoneExist(fallback, context, version);
        }
    }

    private static SimpleTrainerInfo GetDefaultTrainer(LegalitySettings cfg)
    {
        var OT = cfg.GenerateOT;
        if (OT.Length == 0)
            OT = "Blank"; // Will fail if actually left blank.
        var fallback = new SimpleTrainerInfo(GameVersion.Any)
        {
            Language = (byte)cfg.GenerateLanguage,
            TID16 = cfg.GenerateTID16,
            SID16 = cfg.GenerateSID16,
            OT = OT,
            Generation = 0,
        };
        return fallback;
    }

    private static void RegisterIfNoneExist(SimpleTrainerInfo fallback, EntityContext context, GameVersion version)
    {
        fallback = new SimpleTrainerInfo(version)
        {
            Language = fallback.Language,
            TID16 = fallback.TID16,
            SID16 = fallback.SID16,
            OT = fallback.OT,
            Context = context,
            Generation = context.Generation,
        };
        var exist = TrainerSettings.GetSavedTrainerData(context, version, fallback);
        if (exist is SimpleTrainerInfo) // not anything from files; this assumes ALM returns SimpleTrainerInfo for non-user-provided fake templates.
            TrainerSettings.Register(fallback);
    }

    public static (bool, string) CanBeTraded(this PKM pk, IEncounterTemplate enc)
    {
        if (pk.IsNicknamed && enc is not IFixedNickname { IsFixedNickname: true })
        {
            Span<char> nick = stackalloc char[pk.TrashCharCountNickname];
            int len = pk.LoadString(pk.NicknameTrash, nick);
            nick = nick[..len];
            if (StringsUtil.IsSpammyString(nick))
                return (false, "Nickname contains illegal characters");
        }
        {
            Span<char> ot = stackalloc char[pk.TrashCharCountTrainer];
            int len = pk.LoadString(pk.OriginalTrainerTrash, ot);
            ot = ot[..len];
            if (StringsUtil.IsSpammyString(ot) && !IsFixedOT(enc, pk))
                return (false, "OT contains illegal characters");
        }

        if (TradeRestrictions.IsUntradableHeld(pk.Context, pk.HeldItem))
            return (false, "That held item cannot be traded!");

        if (TradeRestrictions.IsUntradable(pk.Species, pk.Form, pk is IFormArgument f ? f.FormArgument : 0, pk.Format))
            return (false, "That form cannot be traded!");

        return (true, string.Empty);
    }

    public static bool IsFixedOT(IEncounterTemplate t, PKM pkm) => t switch
    {
        IFixedTrainer { IsFixedTrainer: true } => true,
        EncounterGift9a { Trainer: not 0 } => true, // todo ZA DLC: remove me, implicitly covered by IFixedTrainer
        MysteryGift g => !g.IsEgg && g switch
        {
            WA9 wa9 => wa9.GetHasOT(pkm.Language),
            WC9 wc9 => wc9.GetHasOT(pkm.Language),
            WA8 wa8 => wa8.GetHasOT(pkm.Language),
            WB8 wb8 => wb8.GetHasOT(pkm.Language),
            WC8 wc8 => wc8.GetHasOT(pkm.Language),
            WB7 wb7 => wb7.GetHasOT(pkm.Language),
            { Generation: >= 5 } => g.OriginalTrainerName.Length > 0,
            _ => true,
        },
        _ => false,
    };

    public static ITrainerInfo GetTrainerInfo<T>() where T : PKM, new()
    {
        if (typeof(T) == typeof(PB7))
            return TrainerSettings.GetSavedTrainerData(GameVersion.GG);
        if (typeof(T) == typeof(PK8))
            return TrainerSettings.GetSavedTrainerData(GameVersion.SWSH);
        if (typeof(T) == typeof(PB8))
            return TrainerSettings.GetSavedTrainerData(GameVersion.BDSP);
        if (typeof(T) == typeof(PA8))
            return TrainerSettings.GetSavedTrainerData(GameVersion.PLA);
        if (typeof(T) == typeof(PK9))
            return TrainerSettings.GetSavedTrainerData(GameVersion.SV);
        if (typeof(T) == typeof(PA9))
            return TrainerSettings.GetSavedTrainerData(GameVersion.ZA);

        throw new ArgumentException("Type does not have a recognized trainer fetch.", typeof(T).Name);
    }

    public static ITrainerInfo GetTrainerInfo(byte gen) => TrainerSettings.GetSavedTrainerData(EntityContextExtensions.GetSingleGameVersion((EntityContext)gen));

    public static PKM GetLegal(this ITrainerInfo sav, IBattleTemplate set, out LegalizationResult res)
    {
        var result = sav.GetLegalFromSet(set);
        res = result.Status;
        return result.Created;
    }

    public static string GetLegalizationHint(IBattleTemplate set, ITrainerInfo sav, PKM pk, bool disallowNonNatives = false)
    {
        if (TryGetUnavailableOrNonNativeReason(set, sav, out var reason, disallowNonNatives))
            return reason;

        return set.SetAnalysis(sav, pk);
    }

    public static bool TryGetUnavailableOrNonNativeReason(IBattleTemplate set, ITrainerInfo sav, out string reason, bool disallowNonNatives = false)
    {
        reason = string.Empty;
        if (set.Species == 0)
            return false;

        var strings = GameInfo.Strings;
        var speciesName = set.Species < strings.Species.Count ? strings.Species[set.Species] : set.Species.ToString();
        var personal = GameData.GetPersonal(sav.Version);

        if (!personal.IsSpeciesInGame(set.Species))
        {
            reason = string.Format(BattleTemplateLegality.SPECIES_UNAVAILABLE, speciesName);
            return true;
        }

        if (!personal.IsPresentInGame(set.Species, set.Form))
        {
            var formName = ShowdownParsing.GetStringFromForm(set.Form, strings, set.Species, sav.Context);
            if (string.IsNullOrEmpty(formName))
                formName = set.Form.ToString();
            reason = string.Format(BattleTemplateLegality.SPECIES_UNAVAILABLE_FORM, speciesName, formName);
            return true;
        }

        bool nativeOnly = disallowNonNatives
            || APILegality.GameVersionPriority == GameVersionPriorityType.NativeOnly
            || !APILegality.AllowHOME;

        if (nativeOnly && !HasNativeEncounter(sav, set.Species, set.Form))
        {
            var displayName = FormatSpeciesFormName(set.Species, set.Form, sav.Context, strings, speciesName);
            var currentGame = GetGameName(sav);
            reason = $"{displayName} cannot be obtained natively in {currentGame}.";
            return true;
        }

        return false;
    }

    public static bool HasNativeEncounter(ITrainerInfo sav, ushort species, byte form)
    {
        var nativeVersions = GetNativeVersions(sav);
        if (nativeVersions.Length == 0)
            return false;

        var blank = EntityBlank.GetBlank(sav);
        blank.Species = species;
        blank.Form = form;
        blank.Gender = blank.GetSaneGender();
        return EncounterMovesetGenerator.GenerateEncounters(blank, ReadOnlyMemory<ushort>.Empty, nativeVersions).Any();
    }

    private static GameVersion[] GetNativeVersions(ITrainerInfo sav) => sav.Context switch
    {
        EntityContext.Gen7b => [GameVersion.GP, GameVersion.GE],
        EntityContext.Gen8  => [GameVersion.SW, GameVersion.SH],
        EntityContext.Gen8b => [GameVersion.BD, GameVersion.SP],
        EntityContext.Gen8a => [GameVersion.PLA],
        EntityContext.Gen9  => [GameVersion.SL, GameVersion.VL],
        EntityContext.Gen9a => [GameVersion.ZA],
        _ => [.. GameUtil.GetVersionsInGeneration(sav.Context, sav.Version)
            .Where(v => v.Context == sav.Context && v is not (GameVersion.GO or GameVersion.CP))],
    };

    private static string GetGameName(ITrainerInfo sav) => sav.Context switch
    {
        EntityContext.Gen7b => nameof(ProgramMode.LGPE),
        EntityContext.Gen8  => nameof(ProgramMode.SWSH),
        EntityContext.Gen8b => nameof(ProgramMode.BDSP),
        EntityContext.Gen8a => nameof(ProgramMode.LA),
        EntityContext.Gen9  => nameof(ProgramMode.SV),
        EntityContext.Gen9a => nameof(ProgramMode.LZA),
        _ => "this game",
    };

    private static string FormatSpeciesFormName(ushort species, byte form, EntityContext context, GameStrings strings, string speciesName)
    {
        if (form == 0)
            return speciesName;

        var formName = ShowdownParsing.GetStringFromForm(form, strings, species, context);
        return string.IsNullOrEmpty(formName) ? speciesName : $"{speciesName}-{formName}";
    }
    public static PKM LegalizePokemon(this PKM pk) => pk.Legalize();
    public static IBattleTemplate GetTemplate(ShowdownSet set) => new RegenTemplate(set);
}
