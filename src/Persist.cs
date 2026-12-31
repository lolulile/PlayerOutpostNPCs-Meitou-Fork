using Meitou.Data.Save;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace PlayerOutpostNPCs.MeitouFork;

internal static partial class Residents
{
    internal const string VacatedKey = "Lolu_PON_no_principal";
    const string LayoutKey = "interior layout name";
    // Finish can run on a worker. Resolve live owners and links on the capture thread.
    static void Persist(World world, PopulationData data, PendingCapture __result)
    {

        var game = __result.Game;
        ObserveDeaths(world);
        ClearReturned(world, data, game);
        SaveItems(world, data, game);
        FcsRecord? State(string id)
        {
            var b = world.Buildings.Find(id);
            return b != null && game.Zones.TryGetValue(b.Zone, out var z)
                ? z.File.Records.FirstOrDefault(r => r.StringId == id + "-S23") : null;
        }
        HashSet<string> written = new();
        var existing = new Dictionary<(string, Hand), Home>();
        if (world.Saved is { } saved) foreach (var sp in saved.Platoons)
            if (!sp.Despawned && homes.TryGetValue(sp, out var homeRef)) existing[(sp.Name, sp.Source.Handle)] = homeRef;
        foreach (var p in game.Platoons)
        {
            Home? h;
            if (fresh.TryGetValue(p, out var match))
            {
                h = match.Home;
                if (world.Squads.Find(match.Id)?.Shop is { } shop)
                    HarmonyLib.AccessTools.Method(typeof(SaveCapture).Assembly.GetType("Meitou.Simulation.Saving.ShopSave"), "Write").Invoke(null, [p.Record, shop, world, data]);
                p.Record.Ints["sqt"] = 1;
                p.Record.Bools["is resident"] = true;
            }
            else if (!existing.TryGetValue((p.Name, p.Handle), out h)) continue;
            if (world.Buildings.Find(h.Id) is not { } site || site.Town != h.Town ||
               data.FactionId(site.Owner) != h.Faction) continue;
            if (!h.Mate && leases.TryGetValue(world, out var regP) && regP.Watches.TryGetValue(h.Id, out var wt) && (wt.Pending || (fresh.TryGetValue(p, out var fm) && wt.Unit?.Id != fm.Id))) continue;
            if (p == null || p.IsDead || p.FactionId != h.SquadOwner || p.Handle.IsNull) continue;
            if (State(h.Id) is not { } house) continue;
            var home = Hand.Read(house, "handle");
            var town = Hand.Read(house, "town");
            if (home.IsNull || town.IsNull) continue;
            home.Write(p.Record, "homebuilding");
            town.Write(p.Record, "hometown");
            p.Record.Strings["basetown"] = "player_town_template";
            if (h.GroupKey > 0) p.Record.Ints["Lolu_PON_group"] = h.GroupKey;
            if (h.MasterKey > 0) p.Record.Ints["Lolu_PON_master"] = h.MasterKey;
            if (h.Mate)
            {
                if (Tenant(world, h.Id) is { } principal) p.Record.Strings["Lolu_PON_host"] = principal.Item2;
                continue;
            }
            // Kenshi can store a character handle here, including its slot and serial.
            var occupant = h.Resident == p.Handle || p.Characters.Any(c => c.Handle == h.Resident)
                ? h.Resident : p.Characters.FirstOrDefault(c => c.IsLeader)?.Handle ?? p.Handle;
            occupant.Write(house, "residents");
            written.Add(h.Id);
            house.Ints.Remove(VacatedKey);
            Stamp(h, site, house, home, p.SquadTemplate);
        }
        // A wiped principal no longer has a platoon to carry its building links.
        if (leases.TryGetValue(world, out var registry))
            foreach (var h in registry.Active.Values)
            {
                if (written.Contains(h.Id) || world.Buildings.Find(h.Id) is not { } site || site.Destroyed ||
                   site.Town != h.Town || world.Buildings.FindTown(site.Town)?.Owner != data.PlayerFaction ||
                   data.FactionId(site.Owner) != h.Faction || State(h.Id) is not { } house) continue;
                var hand = Hand.Read(house, "handle");
                if (hand.IsNull || Hand.Read(house, "town").IsNull) continue;
                Hand.Null.Write(house, "residents");
                house.Ints[VacatedKey] = 1;
                Stamp(h, site, house, hand, h.Template);
            }
        void Stamp(Home h, Meitou.Simulation.Construction.BuildSite site, FcsRecord house, Hand home, string template)
        {
            house.Strings.Remove(RebuildKey); house.Ints.Remove(RebuildGroup);
            SaveMates(world, h, house);
            if (leases.TryGetValue(world, out var reg) && reg.Watches.TryGetValue(h.Id, out var watch) && watch.Pending)
            {
                house.Strings[RebuildKey] = watch.Package; house.Ints[RebuildGroup] = h.GroupKey;
            }
            house.Strings["squad template"] = h.Template;
            house.Strings["residents template"] = template;
            if (world.Fixtures.RecordOf(h.Id) is { } stamp)
            {
                house.Ints["meitou designation"] = stamp.Designation;
                house.Strings["meitou template"] = template;
                house.Bools["is public day"] = site.Public;
                house.Ints.Remove("meitou entry access");
            }
            // NONE explicitly clears the preset. Saved child objects remain authoritative.
            house.Strings[LayoutKey] = h.Layout;
            WriteSiteName(site, house);
            house.Strings["owner faction ID"] = h.Faction;
            var children = new HashSet<Hand>();
            foreach (var b in world.Buildings.All)
            {
                if (b.Parent != h.Id || State(b.Id) is not { } child ||
                   data.FactionId(b.Owner) is not { Length: > 0 } owner) continue;
                var hand = Hand.Read(child, "handle");
                if (hand.IsNull || !children.Add(hand)) continue;
                if (loans.TryGetValue(b, out var loan) && loan.Parent == h.Id) child.Ints[LoanKey] = loan.Pending ? 3 : loan.Sales ? 2 : 1;
                else child.Ints.Remove(LoanKey);
                child.Strings["owner faction ID"] = child.Strings["owner faction ID0"] = owner;
                home.Write(child, "isInsideBuilding");
                child.Bools["is inside building"] = true;
            }
            // Preserve existing slots, drop stale handles and append new children.
            var keys = house.Ints.Keys.Where(k => k.StartsWith("internalbuildings-", StringComparison.Ordinal) && k.EndsWith("TYPE", StringComparison.Ordinal)).Select(k => k[..^4]).ToArray();
            foreach (var k in keys) if (!children.Remove(Hand.Read(house, k))) Hand.Null.Write(house, k);
            int n = 0;
            foreach (var c in children)
            {
                while (house.Ints.ContainsKey($"internalbuildings-{n}TYPE")) n++;
                c.Write(house, $"internalbuildings-{n++}");
            }
        }
    }
}
