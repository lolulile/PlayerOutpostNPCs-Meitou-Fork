using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation.Population;

using HarmonyLib;

const string id = "PlayerOutpostNPCs_Meitou_Fork";
string dir = Path.GetFullPath(Path.Combine("artifacts", id));
string path = Path.Combine(dir, id + ".mod");
var m = CodeModManifest.Read(Path.Combine(dir, "meitou.json"));
if (m.GameVersion is not null || m.Id != id || !ModApi.Supports(m.ApiVersion) || m.ApiVersion != 11 ||
    m.Version != new CodeModVersion(0, 0, 42) || m.Entry != "PlayerOutpostNPCs.MeitouFork.Plugin" ||
    m.Assemblies.Single() != id + ".dll" || !File.Exists(Path.Combine(dir, id + ".dll")))
    throw new InvalidDataException("Manifest mismatch");
var order = new LoadOrder();
order.Entries.Add(new(id + ".mod", path));
var db = GameDatabase.Load(order);
var pop = new PopulationData { Db = db, Factions = [], Sites = [] };
var info = new ModInfo(id, path, ModSource.Local);
var host = ModHost.Load(new ModHostOptions([info], db, pop, () => null,
    GameVersion: new CodeModVersion(0, 64, 0)));
if (host.Mods.Count != 1 || host.Mods[0].Instance?.GetType().FullName != m.Entry)
    throw new InvalidOperationException("Load failed: " + string.Join(" | ", host.Notices));
Console.WriteLine($"PASS {m.Id} API {m.ApiVersion}");

var count = Harmony.GetAllPatchedMethods().Count();
if(count != 18) throw new Exception("No Harmony patches");
Console.WriteLine($"Hooks {count}");
System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(host.Mods[0].Instance!.GetType().Assembly.GetType("PlayerOutpostNPCs.MeitouFork.Residents",true)!.TypeHandle);
Console.WriteLine("PASS static initialization");

var sim = typeof(PopulationSystem).Assembly;
var spawn = AccessTools.DeclaredMethod(typeof(PopulationSystem),"SpawnSquad");
var slots = AccessTools.DeclaredMethod(sim.GetType("Meitou.Simulation.Items.ItemSlots"),"AddSlots");
var parameters = spawn.GetParameters();
const int minor = 64;
if(parameters.Length != 15 || (parameters.Length==15 && parameters[14].Name!="copies") ||
   slots.ReturnType != typeof(bool)) throw new Exception("Unexpected Meitou methods");
if(AccessTools.Method(sim.GetType("Meitou.Simulation.Saving.SavedPopulation"),"ResolveOwners")==null) throw new Exception("Missing owner resolution");
Console.WriteLine($"PASS 0.{minor}.0 SpawnSquad/{parameters.Length} AddSlots/{slots.ReturnType.Name} FCS records={FcsReader.ReadFile(path).Records.Count}");
