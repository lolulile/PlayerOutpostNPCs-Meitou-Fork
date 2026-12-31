using System.Runtime.CompilerServices;
using Meitou.Data.Fcs;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Saving;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // The HUD prioritizes CustomName. Leave the localized building type intact.
    sealed record PlayerName(string? Custom);
    static readonly ConditionalWeakTable<BuildSite, PlayerName> originalNames = new();
    static void SetResidentName(BuildSite site, string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        originalNames.GetValue(site, b => new PlayerName(b.CustomName));
        site.CustomName = title;
    }

    // Kenshi reads "name". Keep the player's own Meitou rename separate so
    // reload can reapply the resident title without losing the original.
    static void WriteSiteName(BuildSite site, FcsRecord state)
    {
        state.Strings["name"] = site.CustomName ?? site.Name;
        var custom = originalNames.TryGetValue(site, out var before) ? before.Custom : site.CustomName;
        if (custom != null) state.Strings[BuildingSave.CustomNameKey] = custom;
        else state.Strings.Remove(BuildingSave.CustomNameKey);
    }
}
