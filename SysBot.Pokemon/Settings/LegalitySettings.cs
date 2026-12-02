using System.ComponentModel;
using PKHeX.Core;
using PKHeX.Core.AutoMod;

namespace SysBot.Pokemon;

public class LegalitySettings
{
    private string DefaultTrainerName = "SysBot";
    private string? PendingTrainerName;
    private List<AllowedOTNickname> _allowedOTNicknames = [];
    private const string Generate = nameof(Generate);
    private const string Misc = nameof(Misc);
    public override string ToString() => "Legality Generating Settings";

    // Generate
    [Category(Generate), Description("MGDB directory path for Wonder Cards.")]
    public string MGDBPath { get; set; } = string.Empty;

    [Category(Generate), Description("Folder for PKM files with trainer data to use for regenerated PKM files.")]
    public string GeneratePathTrainerInfo { get; set; } = string.Empty;

    [Category(Generate), Description("Default Original Trainer name for PKM files that don't match any of the provided PKM files.")]
    public string GenerateOT
    {
        get => DefaultTrainerName;
        set
        {
            if (!StringsUtil.IsSpammyString(value))
            {
                DefaultTrainerName = value;
                PendingTrainerName = null;
            }
            else
            {
                PendingTrainerName = value;
            }
        }
    }

    [Category(Generate), Description("Default 16-bit Trainer ID (TID) for requests that don't match any of the provided trainer data files. This should be a 5-digit number.")]
    public ushort GenerateTID16 { get; set; } = 44510;

    [Category(Generate), Description("Default 16-bit Secret ID (SID) for requests that don't match any of the provided trainer data files. This should be a 5-digit number.")]
    public ushort GenerateSID16 { get; set; } = 61374;

    [Category(Generate), Description("Default language for PKM files that don't match any of the provided PKM files.")]
    public LanguageID GenerateLanguage { get; set; } = LanguageID.English;

    [Category(Generate), Description("Method of searching for encounters when generating Pokémon. \"NativeOnly\" searches current game pair only, \"NewestFirst\" searches from most recent game, and \"PriorityOrder\" uses the order designated in the \"GameVersionPriority\" setting.")]
    public GameVersionPriorityType GameVersionPriority { get; set; } = GameVersionPriorityType.NativeOnly;

    [Category(Generate), Description("Specifies the order of games to use to generate encounters. Set PrioritizeGame to \"true\" to enable.")]
    public List<GameVersion> PriorityOrder { get; set; } = [.. Enum.GetValues<GameVersion>().Where(GameUtil.IsValidSavedVersion).Reverse()];

    [Category(Generate), Description("Set all possible legal ribbons for any generated Pokémon.")]
    public bool SetAllLegalRibbons { get; set; }

    [Category(Generate), Description("Set a matching ball (based on color) for any generated Pokémon.")]
    public bool SetMatchingBalls { get; set; } = true;

    [Category(Generate), Description("Force the specified ball if legal.")]
    public bool ForceSpecifiedBall { get; set; } = true;

    [Category(Generate), Description("Assumes level 50 sets are level 100 competitive sets.")]
    public bool ForceLevel100for50 { get; set; }

    [Category(Generate), Description("Requires HOME tracker when trading Pokémon that had to have traveled between the Switch games.")]
    public bool EnableHOMETrackerCheck { get; set; }

    [Category(Generate), Description("The order in which Pokémon encounter types are attempted.")]
    public List<EncounterTypeGroup> PrioritizeEncounters { get; set; } =
    [
        EncounterTypeGroup.Egg, EncounterTypeGroup.Slot,
        EncounterTypeGroup.Static, EncounterTypeGroup.Mystery,
        EncounterTypeGroup.Trade,
    ];

    [Category(Generate), Description("Adds Battle Version for games that support it (SWSH only) for using past-gen Pokémon in online competitive play.")]
    public bool SetBattleVersion { get; set; }

    [Category(Generate), Description("Bot will create an Easter Egg Pokémon if provided an illegal set.")]
    public bool EnableEasterEggs { get; set; }

    [Category(Generate), Description("Allow users to submit custom OT, TID, SID, and OT Gender in Showdown sets.")]
    public bool AllowTrainerDataOverride { get; set; }

    [Category(Generate), Description("Allow users to submit further customization with Batch Editor commands.")]
    public bool AllowBatchCommands { get; set; }

    [Category(Generate), Description("Maximum time in seconds to spend when generating a set before canceling. This prevents difficult sets from freezing the bot.")]
    public int Timeout { get; set; } = 15;

    // Misc

    [Category(Misc), Description("Zero out HOME trackers for cloned and user-requested PKM files. It is recommended to leave this disabled to avoid creating invalid HOME data.")]
    public bool ResetHOMETracker { get; set; } = false;

    [Category(Misc), Description("Override Pokémon OT info with trade partner OT for non-Native Pokémon or version-exclusive Pokémon. UseTradePartnerDetails (Trade Settings) must also be set to True.")]
    public bool ForceTradePartnerDetails { get; set; } = false;

    [Category(Misc), Description("Checks player given Nicknames and Trainer Names for profanity. Bad words will be flagged using the appropriate console's lists.")]
    public bool CheckWordFilter { get; set; } = false;

    [Category(Misc), Description("OT names and Nicknames allowed to bypass the spammy string check.")]
    public List<AllowedOTNickname> AllowedOTNicknames
    {
        get => _allowedOTNicknames;
        set
        {
            _allowedOTNicknames = value ?? [];
            SyncAllowedOTNicknames();
        }
    }

    public void SyncAllowedOTNicknames()
    {
        StringsUtil.SetAllowedStrings(_allowedOTNicknames.Select(static x => x.Name));
        if (PendingTrainerName is not null && !StringsUtil.IsSpammyString(PendingTrainerName))
        {
            DefaultTrainerName = PendingTrainerName;
            PendingTrainerName = null;
        }
    }
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public class AllowedOTNickname
{
    [Description("OT name or Nickname allowed to bypass the spammy string check (case-insensitive).")]
    public string Name { get; set; } = string.Empty;

    [Description("Optional note for this entry.")]
    public string Comment { get; set; } = string.Empty;

    public override string ToString() => string.IsNullOrWhiteSpace(Comment)
        ? (string.IsNullOrWhiteSpace(Name) ? "(Empty)" : Name)
        : $"{Name} // {Comment}";
}
