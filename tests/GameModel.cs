// Small, deterministic test doubles. Excluded from the Live Sync package.
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnityEngine {
    public static class Application { public static string dataPath; }
    public static class Time { public static float realtimeSinceStartup, deltaTime; }
}
namespace BepInEx.Configuration {
    public class ConfigEntry<T> { public T Value; }
    public class ConfigFile {
        public ConfigEntry<T> Bind<T>(string section, string name, T value, string description)
            { return new ConfigEntry<T> {Value=value}; }
    }
}
namespace BepInEx {
    public class BepInPlugin : Attribute { public BepInPlugin(string id,string name,string ver) {} }
    public class BaseUnityPlugin {
        protected Configuration.ConfigFile Config = new Configuration.ConfigFile();
        protected Log Logger = new Log();
    }
    public class Log {
        public void LogInfo(string message) {}
        public void LogWarning(string message) { throw new Exception(message); }
        public void LogError(string message) { throw new Exception(message); }
    }
}
public class SGuid {
    public string Id = Guid.NewGuid().ToString();
    public static bool IsNullOrEmpty(SGuid id) { return id == null || String.IsNullOrEmpty(id.Id); }
}
public class MainGame {
    public enum GameState { InGame, Menu }
    public static MainGame Instance = new MainGame();
    public GameState gameState = GameState.InGame;
    public static bool IsGamePaused;
    public static WorldData WorldData = new WorldData();
    public static ZombieSystemData ZombieSystemData = new ZombieSystemData();
}
public class GameSave {
    public WorldData WorldData = MainGame.WorldData;
    public int Saved;
    public void PrepareToSave(object slotData) { Saved++; }
}
public class LazyNetwork {
    public static bool IsInitialized;
    public static LazyNetwork NetworkManager = new LazyNetwork();
    public bool IsCoopGame;
}
public class GameBalance {
    public static GameBalance Me = new GameBalance();
    public List<WGODef> wgoDefs = new List<WGODef>();
}
public class ZombieSystemData {
    public List<ZombieWgoData> Workers = new List<ZombieWgoData>();
    public ZombieWgoData GetZombie(SGuid id) { return Workers.Find(z => z.UniqueId == id); }
}
public class WorldData {
    public List<WgoData> Targets = new List<WgoData>();
    public WgoData GetWgoData(SGuid id) { return Targets.Find(x => x.UniqueId == id); }
    public List<WgoData> GetWgoDataList(string id) { return Targets.FindAll(x => x.id == id); }
}
public class OrderBase {
    public SGuid UniqueId = new SGuid(), TargetWgoUniqueId, ExecutorUniqueId;
}
public class GatherOrder : OrderBase {
    public GatherOrder(SGuid target, Item item) { TargetWgoUniqueId = target; }
    public bool CanBeTakenBy(ZombieWgoData z) { return z.Accept; }
}
public class WorldZoneData {
    public string id = "vineyard";
    public List<WgoData> MultiInventoryWgoDatas = new List<WgoData>();
    public List<OrderBase> Orders = new List<OrderBase>();
    public OrderBase Ordinary;
    public bool Room = true, Suspended, ThrowAfterAdding;
    public OrderBase GetOrderForGardener(ZombieWgoData orderTaker, Type orderType, SGuid target) { return Ordinary; }
    public bool IsOrderSuspended(OrderBase order) { return Suspended; }
    public OrderBase FindOrder(SGuid id) { return Orders.Find(x => x.UniqueId == id); }
    public void PlaceNewOrder(OrderBase order) {
        Orders.Add(order);
        if (ThrowAfterAdding) throw new Exception("add event");
    }
    public void RemoveOrder(SGuid id) { Orders.Remove(FindOrder(id)); }
}
public enum ZombieType { Gardener, Crafter }
public enum ItemType { Shovel, Other }
public class ItemDef { public ItemType type; }
public class Item {
    public string id;
    public int Count;
    public ItemDef Definition = new ItemDef();
    public bool IsEmpty;
    public static Item Empty = new Item {IsEmpty=true};
    public List<Item> Inventory = new List<Item>();
    public bool IsInventoryEmpty() { return Inventory.Count == 0; }
}
public class ItemCount {
    public string Id; public int Count;
    public ItemCount(string id, int n) { Id=id; Count=n; }
}
public class Inventory {
    public Item Data = new Item();
    public bool Room = true;
    public bool CanAddItemsToInventory(List<ItemCount> items) { return Room; }
}
public class MultiInventory {
    readonly WorldZoneData zone;
    public MultiInventory(WorldZoneData z, WgoData excluded, bool includePlayer) {
        if (includePlayer || excluded != null) throw new Exception("wrong storage");
        zone = z;
    }
    public bool CanAddItems(List<ItemCount> items) { return items.Count > 0 && zone.Room; }
}
public class LazyExpression {
    public bool HasExpression = true;
    public int Value;
    public int EvaluateInt(WgoData hive) { return Value; }
}
public class ChanceOutputItem { public string id; public LazyExpression count, minValue, maxValue; }
public class Group { public List<ChanceOutputItem> chanceItems = new List<ChanceOutputItem>(); }
public class OutputItems {
    public List<ChanceOutputItem> chanceOutputItems = new List<ChanceOutputItem>();
    public List<Group> groupChanceOutputItems = new List<Group>();
}
public class WGODef {
    public string id;
    public OutputItems deathChanceItems = new OutputItems();
    public bool reviveOnDie, dropInventoryOnDeath, noMasteryLock;
    public LazyExpression replaceToWgoOnDie;
}
public class HP { public int Hp = 5; public bool isDeathDelayed; }
public class Craft {
    public bool IsDestroyingCraftActive, Paused;
    public object CurrentCraftElement;
    public bool IsWorkPausedByMove() { return Paused; }
}
public static class BuildMoveHelper {
    public static SGuid Lifted;
    public static bool IsLifted(SGuid id) { return id == Lifted; }
}
public class WgoData {
    public WGODef Definition;
    public string id { get { return Definition.id; } }
    public WorldZoneData WorldZoneData;
    public string WorldId = "RuinedTemple";
    public SGuid UniqueId = new SGuid();
    public Inventory Inventory = new Inventory();
    public bool IsHidden, isTempObject, IsMoving, isRemovingFromData;
    public HP HpComponent = new HP();
    public Craft CraftComponent = new Craft();
    public ZombieWgoData Worker;
}
public class ZombieWgoData : WgoData {
    public enum ZombieGardenerState { OnStation, GatheringPlants, FailedToFindPath, Moving }
    public ZombieGardenerState GardenerState;
    public ZombieType ZombieType;
    public bool GardenerRefusesGatherOrders, Accept=true, Skill=true, Tool=true;
    public Item Hand = new Item(), GardenerPortableItem;
    public Inventory GardenerCargo = new Inventory();
    public WgoData AttachedWgoData;
    public int Arrivals, Finishes;
    public void Arrive() { GardenerTryStartGathering(); }
    void GardenerTryStartGathering() { Arrivals++; GardenerState=ZombieGardenerState.GatheringPlants; }
    public void GardenerStopWorkActivity(SGuid id, bool onlyStop) { Finishes++; }
}
public class ZombieHPActivity {
    readonly WgoData wgoData;
    public ZombieWgoData Zombie;
    public ZombieHPActivity(WgoData target,ZombieWgoData z) { wgoData=target; Zombie=z; }
    public bool CanStartActivity() { return wgoData.HpComponent.Hp > 0; }
    public bool CanUseTool(Item hand) { return Zombie.Tool; }
    public bool IsEnoughMastery() { return Zombie.Skill; }
    public void UseTool(Item tool, int deltaTick) { wgoData.HpComponent.Hp--; }
}
#if STOCK
namespace GK2.GlobalStockManager {
    public class Plugin {
        internal static Plugin Me = new Plugin();
        internal bool Active { get; set; }
        public int Honey = 10, Wax = 10;
        public long HoneyStock, WaxStock;
        internal readonly Dictionary<string,int> Limits = new Dictionary<string,int>{{"honey",100},{"beeswax",100}};
        internal string GroupKey(string id) { return null; }
        internal bool IsMeasured(string id) { return Readable && Limits.ContainsKey(id); }
        internal long Amount(string id) { return id == "honey" ? HoneyStock : WaxStock; }
        public bool Readable = true;
        internal bool Scan(bool force) { return Readable; }
        internal bool WouldBlock(Dictionary<string,long> forecast, bool thresholdOnly) {
            if (thresholdOnly) throw new Exception("need quantity");
            return forecast.Any(i => i.Value > (i.Key == "honey" ? Honey : Wax));
        }
    }
}
#endif
