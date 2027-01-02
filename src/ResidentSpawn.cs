using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    static readonly System.Reflection.MethodInfo spawnMethod = AccessTools.DeclaredMethod(typeof(PopulationSystem), "SpawnSquad");

    static Squad SpawnResident(PopulationSystem pop, World w, object built, bool regenerate)
    {
        var p = spawnMethod.GetParameters();
        if (p.Length is not (14 or 15) || p[12].ParameterType != typeof(CharacterSpawnKind) ||
            p[13].ParameterType != typeof(bool) ||
            (p.Length == 15 && (p[14].Name != "copies" || p[14].ParameterType != typeof(bool))))
            throw new MissingMethodException("Unsupported PopulationSystem.SpawnSquad signature");
        object?[] args = [w, built, null, 100f, false, -1, false, 0f, false, null, false, -1,
            regenerate ? CharacterSpawnKind.PlatoonRegenerate : p[12].DefaultValue, regenerate];
        if (p.Length == 15) args = [.. args, false];
        return (Squad)spawnMethod.Invoke(pop, args)!;
    }
}
