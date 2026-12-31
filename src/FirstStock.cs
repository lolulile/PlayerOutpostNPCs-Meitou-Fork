using HarmonyLib;
using System.Runtime.CompilerServices;
using Meitou.Simulation.Items;
using Meitou.Simulation.Trading;
namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    // Preserve a stocked loan only for its initial fill. Filter the clearing
    // call's argument, never the list used by the subsequent stock spread.
    static readonly ConditionalWeakTable<Inventory, Loan> pendingStock = new();
    static void InstallFirstStock(Harmony h)
    {
        var clear = AccessTools.Method(typeof(TradeSystem), "ClearBoxes");
        var box = clear.GetParameters()[1].ParameterType.GetGenericArguments()[0];
        h.Patch(clear, prefix: new HarmonyMethod(AccessTools.Method(typeof(Residents), nameof(KeepInitial)).MakeGenericMethod(box)));
    }
    static class GridOf<T>
    {
        public static readonly Func<T, Inventory> Get = AccessTools.PropertyGetter(typeof(T), "Grid").CreateDelegate<Func<T, Inventory>>();
    }
    static void KeepInitial<T>(ref List<T> __1)
    {
        List<T>? filtered = null;
        for (int i = 0; i < __1.Count; i++)
        {
            var grid = GridOf<T>.Get(__1[i]);
            if (pendingStock.TryGetValue(grid, out var loan))
            {
                pendingStock.Remove(grid);
                loan.Pending = false;
                filtered ??= __1.GetRange(0, i);
            }
            else filtered?.Add(__1[i]);
        }
        if (filtered != null) __1 = filtered;
    }
}
