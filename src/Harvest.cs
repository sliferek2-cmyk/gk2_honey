using System;
using System.Collections.Generic;
using System.Reflection;

namespace GK2.Honey
{
    // Inspect the natural harvest without rolling a drop or touching the hive.
    internal static class Harvest
    {
        static IEnumerable<ChanceOutputItem> Drops(WGODef def)
        {
            OutputItems drops = def.deathChanceItems;
            if (drops == null) yield break;
            if (drops.chanceOutputItems != null)
                foreach (var item in drops.chanceOutputItems)
                    if (item != null) yield return item;
            if (drops.groupChanceOutputItems == null) yield break;
            foreach (var group in drops.groupChanceOutputItems)
                if (group != null && group.chanceItems != null)
                    foreach (var item in group.chanceItems)
                        if (item != null) yield return item;
        }

        static bool HiveName(string id)
        {
            return id.Contains("hive") || id.Contains("apiary") || id.Contains("beehouse")
                || id.Contains("bee_house") || id.Contains("beegarden");
        }

        internal static bool Candidate(WGODef def)
        {
            if (def == null || String.IsNullOrEmpty(def.id)) return false;
            string id = def.id.ToLowerInvariant();
            if (id.Contains("wild") || id.Contains("forest") || id.Contains("empty")
                || id.Contains("stump") || id.Contains("construction")) return false;
            // Do not dismantle structures or fell a tree for resources.
            if (!def.reviveOnDie && (def.replaceToWgoOnDie == null || !def.replaceToWgoOnDie.HasExpression))
                return false;
            bool honey = false, wax = false;
            foreach (var drop in Drops(def)) {
                honey |= drop.id == "honey";
                wax |= drop.id == "beeswax";
            }
            return (honey && wax) || (HiveName(id) && (honey || wax || def.dropInventoryOnDeath));
        }

        static int Estimate(ChanceOutputItem drop, WgoData wgo)
        {
            LazyExpression n = drop.count;
            if (n == null || !n.HasExpression) n = drop.maxValue;
            if (n == null || !n.HasExpression) n = drop.minValue;
            return n == null || !n.HasExpression ? 1 : Math.Max(0, n.EvaluateInt(wgo));
        }

        static void Add(Dictionary<string,long> forecast, string id, int n)
        {
            if (String.IsNullOrEmpty(id) || n <= 0) return;
            long old;
            forecast.TryGetValue(id, out old);
            forecast[id] = old + n;
        }

        internal static Dictionary<string,long> Estimate(WgoData hive)
        {
            var forecast = new Dictionary<string,long>(StringComparer.Ordinal);
            foreach (var item in Drops(hive.Definition))
                Add(forecast, item.id, Estimate(item, hive));
            if (hive.Definition.dropInventoryOnDeath && hive.Inventory != null
                && hive.Inventory.Data != null && hive.Inventory.Data.Inventory != null)
                foreach (var item in hive.Inventory.Data.Inventory)
                    if (item != null && !item.IsEmpty) Add(forecast, item.id, item.Count);
            return forecast;
        }

        internal static string Check(ZombieWgoData z, WgoData hive, WorldZoneData zone, StockLimits limits)
        {
            if (z.GardenerRefusesGatherOrders || z.Hand == null || z.Hand.IsEmpty
                || z.Hand.Definition == null || z.Hand.Definition.type != ItemType.Shovel)
                return "Ogrodnik nie może podjąć zbioru. Sprawdź łopatę.";
            var work = new ZombieHPActivity(hive, z);
            if (!work.CanStartActivity() || !work.CanUseTool(z.Hand)
                || (!hive.Definition.noMasteryLock && !work.IsEnoughMastery()))
                return "Brak narzędzia lub umiejętności wymaganych do zbioru.";
            var forecast = Estimate(hive);
            if (!forecast.ContainsKey("honey") && !forecast.ContainsKey("beeswax"))
                return "Ul nie ma gotowego zbioru.";
            var items = new List<ItemCount>();
            foreach (var pair in forecast)
                items.Add(new ItemCount(pair.Key, checked((int)pair.Value)));
            if (!z.GardenerCargo.CanAddItemsToInventory(items)) return "Brak miejsca w bagażu.";
            if (!new MultiInventory(zone, null, false).CanAddItems(items))
                return "Brak miejsca we wspólnych skrzyniach winnicy.";
            if (limits.Blocks(forecast)) return "Zbiór wstrzymany przez limity F6.";
            return null;
        }
    }

    // Global Stock Manager is optional. Its API accounts for shared quality groups
    // and its own inventory cache. Never read or overwrite the user's config.
    internal sealed class StockLimits
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;
        readonly Type type;
        readonly FieldInfo me;
        readonly PropertyInfo active;
        readonly MethodInfo scan, wouldBlock;

        internal StockLimits()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                type = assembly.GetType("GK2.GlobalStockManager.Plugin", false);
                if (type != null) break;
            }
            if (type == null) return;
            me = type.GetField("Me", Flags);
            active = type.GetProperty("Active", Flags);
            scan = type.GetMethod("Scan", Flags, null, new [] {typeof(bool)}, null);
            wouldBlock = type.GetMethod("WouldBlock", Flags, null,
                new [] {typeof(Dictionary<string,long>), typeof(bool)}, null);
        }

        internal bool Blocks(Dictionary<string,long> forecast)
        {
            if (type == null) return false;
            if (me == null || active == null || scan == null || wouldBlock == null)
                throw new InvalidOperationException("Nieznana wersja API F6.");
            object instance = me.GetValue(null);
            if (instance == null || !(bool)active.GetValue(instance, null)) return false;
            return !(bool)scan.Invoke(instance, new object[] {false})
                || (bool)wouldBlock.Invoke(instance, new object[] {forecast, false});
        }
    }
}
