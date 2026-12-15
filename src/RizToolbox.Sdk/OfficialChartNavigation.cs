namespace RizToolbox.Sdk;

/// <summary>Typed commands for the original LevelList. Both require riz.navigation.menu
/// on the game thread. Neither command changes the active disc or bypasses a stock check.</summary>
public static class OfficialChartNavigation
{
    public const string SelectEasyPrefix = "game.level-list.select-official-easy/";
    public const string PlayEasyPrefix = "game.level-list.play-official-easy/";

    /// <summary>Checks only the supported identifier syntax, never ownership or readiness.</summary>
    public static bool IsEasyId(string? value) => value is not null && value.Length is > 9 and <= 160
        && value.StartsWith("chart.", StringComparison.Ordinal) && value.EndsWith(".EZ", StringComparison.Ordinal)
        && value.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.' or '-');

    /// <summary>Selects one EASY card on the current disc. Selection is asynchronous.
    /// Observe IOfficialChartSelectionService.ReadCurrent before requesting Play.</summary>
    public static Result SelectOfficialEasy(this IGameNavigationService navigation, string chartId)
        => Dispatch(navigation, chartId, SelectEasyPrefix);

    /// <summary>Presses the original Play button only for the matching card already selected.
    /// Success acknowledges button dispatch. Use RunStarted to confirm entry into gameplay.</summary>
    public static Result PlaySelectedOfficialEasy(this IGameNavigationService navigation, string chartId)
        => Dispatch(navigation, chartId, PlayEasyPrefix);

    private static Result Dispatch(IGameNavigationService navigation, string chartId, string prefix)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        return IsEasyId(chartId) ? navigation.Navigate(prefix + chartId)
            : Result.Fail(new(ErrorCode.InvalidArgument, "Expected an exact official EASY chart ID.",
                UiInputCapabilityIds.Navigation));
    }
}
