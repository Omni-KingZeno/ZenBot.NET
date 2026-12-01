namespace SysBot.Pokemon;

/// <summary>
/// Determines which <see cref="ProfileHubSettings"/> (and nested settings) properties apply to a given <see cref="GameMode"/>.
/// </summary>
public static class ProfileHubVisibility
{
    public static bool IsFilteredContainerType(Type type) =>
        type == typeof(ProfileHubSettings)
        || type == typeof(DistributionSettings)
        || type == typeof(TimingSettings)
        || type == typeof(TradeEmbedSettings)
        || type == typeof(QueueSettings);

    public static bool IsPropertyVisible(Type ownerType, string propertyName, GameMode mode)
    {
        if (ownerType == typeof(ProfileHubSettings))
        {
            return propertyName switch
            {
                nameof(ProfileHubSettings.ItemTradeSpecies) => mode.HasHeldItems(),
                nameof(ProfileHubSettings.SeedCheckSWSH)
                    or nameof(ProfileHubSettings.EncounterSWSH)
                    or nameof(ProfileHubSettings.RaidSWSH)
                    or nameof(ProfileHubSettings.StopConditions) => mode == GameMode.SWSH,
                _ => true,
            };
        }

        if (ownerType == typeof(DistributionSettings))
        {
            return propertyName switch
            {
                nameof(DistributionSettings.LGPETradeCode) => mode == GameMode.LGPE,
                nameof(DistributionSettings.SurpriseTradeWhileIdle) => mode is GameMode.SV or GameMode.SWSH,
                nameof(DistributionSettings.TradeCode)
                    or nameof(DistributionSettings.LedySpecies)
                    or nameof(DistributionSettings.LedyQuitIfNoMatch) => mode != GameMode.LGPE,
                nameof(DistributionSettings.RemainInUnionRoomBDSP) => mode == GameMode.BDSP,
                _ => true,
            };
        }

        if (ownerType == typeof(TimingSettings))
        {
            return propertyName switch
            {
                nameof(TimingSettings.ExtraTimeLoadRaid)
                    or nameof(TimingSettings.ExtraTimeOpenRaid)
                    or nameof(TimingSettings.ExtraTimeEndRaid)
                    or nameof(TimingSettings.ExtraTimeAddFriend)
                    or nameof(TimingSettings.ExtraTimeDeleteFriend) => mode == GameMode.SWSH,

                nameof(TimingSettings.ExtraTimeConnectOnline) => mode is GameMode.SWSH or GameMode.SV,

                nameof(TimingSettings.ExtraTimeLeaveUnionRoom)
                    or nameof(TimingSettings.ExtraTimeOpenYMenu)
                    or nameof(TimingSettings.ExtraTimeJoinUnionRoom) => mode == GameMode.BDSP,

                nameof(TimingSettings.ExtraTimeLoadPortal) => mode == GameMode.SV,
                nameof(TimingSettings.ExtraTimeOpenLinkPlayMenu) => mode == GameMode.LZA,
                nameof(TimingSettings.ExtraTimeOpenBox) => mode != GameMode.LGPE,
                nameof(TimingSettings.ExtraTimeOpenCodeEntry) => mode is not (GameMode.LGPE or GameMode.BDSP),
                _ => true,
            };
        }

        if (ownerType == typeof(TradeEmbedSettings))
        {
            return propertyName switch
            {
                nameof(TradeEmbedSettings.UseTeraEmoji)
                    or nameof(TradeEmbedSettings.TeraTypesEmojiCodes) => mode == GameMode.SV,

                nameof(TradeEmbedSettings.UsePlusMoveEmoji)
                    or nameof(TradeEmbedSettings.PlusMoveEmojiCode) => mode == GameMode.LZA,

                _ => true,
            };
        }

        if (ownerType == typeof(QueueSettings))
        {
            return propertyName switch
            {
                nameof(QueueSettings.YieldMultCountSeedCheck)
                    or nameof(QueueSettings.YieldMultWaitSeedCheck) => mode == GameMode.SWSH,

                _ => true,
            };
        }

        return true;
    }

    /// <summary>
    /// Returns true if every property segment along <paramref name="propertyPath"/> (starting from <see cref="ProfileHubSettings"/>)
    /// is visible for <paramref name="mode"/>.
    /// </summary>
    public static bool IsPathVisible(IReadOnlyList<string> propertyPath, GameMode mode)
    {
        var currentType = typeof(ProfileHubSettings);
        foreach (var segment in propertyPath)
        {
            if (!IsPropertyVisible(currentType, segment, mode))
                return false;

            var prop = currentType.GetProperty(segment, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase);
            if (prop is null)
                return false;
            currentType = prop.PropertyType;
        }
        return propertyPath.Count > 0;
    }
}

