using System;
using System.Collections;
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
            if (limits.Blocks(zone, forecast)) return "Zbiór wstrzymany przez limity F6.";
            return null;
        }
    }

    // Global Stock Manager is optional. Its API accounts for shared quality groups
    // and its own inventory cache. Never read or overwrite the user's config.
    internal sealed class StockLimits
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;
        static readonly string[] Products = { "honey", "beeswax" };
        readonly Type type;
        readonly FieldInfo me, caps;
        readonly PropertyInfo active;
        readonly MethodInfo scan, wouldBlock, measured, amount, groupKey;
        readonly Func<int> honeyTarget, waxTarget;

        /// <summary>Bind the optional F6 adapter once; standalone targets remain local.</summary>
        internal StockLimits(Func<int> honeyTarget, Func<int> waxTarget)
        {
            this.honeyTarget = honeyTarget; this.waxTarget = waxTarget;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                type = assembly.GetType("GK2.GlobalStockManager.Plugin", false);
                if (type != null) break;
            }
            if (type == null) return;
            me = type.GetField("Me", Flags);
            active = type.GetProperty("Active", Flags);
            caps = type.GetField("Limits", Flags);
            scan = type.GetMethod("Scan", Flags, null, new [] {typeof(bool)}, null);
            wouldBlock = type.GetMethod("WouldBlock", Flags, null,
                new [] {typeof(Dictionary<string,long>), typeof(bool)}, null);
            measured = type.GetMethod("IsMeasured", Flags, null, new [] {typeof(string)}, null);
            amount = type.GetMethod("Amount", Flags, null, new [] {typeof(string)}, null);
            groupKey = type.GetMethod("GroupKey", Flags, null, new [] {typeof(string)}, null);
        }

        /// <summary>Get active F6, failing closed for an incompatible installed API.</summary>
        object ActiveStock()
        {
            if (type == null) return null;
            if (me == null || active == null || scan == null || wouldBlock == null ||
                caps == null || measured == null || amount == null || groupKey == null)
                throw new InvalidOperationException("Nieznana wersja API F6.");
            object instance = me.GetValue(null);
            return instance != null && (bool)active.GetValue(instance, null) ? instance : null;
        }

        /// <summary>Resolve the exact F6 cap or its group; no cap means use the local target.</summary>
        bool TryCap(object instance, string id, out string key, out int limit)
        {
            key = id; limit = 0;
            if (instance == null) return false;
            IDictionary values = caps.GetValue(instance) as IDictionary;
            if (values == null) throw new InvalidOperationException("Brak limitow F6.");
            if (!values.Contains(key)) key = groupKey.Invoke(instance, new object[]{id}) as string;
            if (key == null || !values.Contains(key)) return false;
            if (!(values[key] is int) || (int)values[key] < 0)
                throw new InvalidOperationException("Niepoprawny limit F6.");
            limit = (int)values[key];
            return true;
        }

        /// <summary>Read the native shared vineyard inventory once, deduplicating linked roots.</summary>
        static Dictionary<string,long> LocalStock(WorldZoneData zone)
        {
            var result = new Dictionary<string,long>(StringComparer.Ordinal);
            Type t = zone.GetType();
            PropertyInfo property = t.GetProperty("MultiInventoryWgoDatas", Flags);
            FieldInfo field = t.GetField("MultiInventoryWgoDatas", Flags);
            object raw = property != null ? property.GetValue(zone, null) : field != null ? field.GetValue(zone) : null;
            IEnumerable stores = raw as IEnumerable;
            if (stores == null) throw new InvalidOperationException("Brak wiarygodnego magazynu winnicy.");
            var roots = new List<Item>();
            foreach (object entry in stores) {
                WgoData wgo = entry as WgoData;
                if (wgo == null || wgo is ZombieWgoData || wgo.Inventory == null) continue;
                Item root = wgo.Inventory.Data;
                if (root == null || roots.Exists(r => ReferenceEquals(r, root))) continue;
                roots.Add(root);
                if (root.Inventory == null) continue;
                foreach (var item in root.Inventory) {
                    if (item == null || item.IsEmpty || (item.id != "honey" && item.id != "beeswax")) continue;
                    long old; result.TryGetValue(item.id, out old);
                    result[item.id] = old + Math.Max(0, item.Count);
                }
            }
            return result;
        }

        /// <summary>Return the configured standalone target for the selected product.</summary>
        int LocalTarget(string id) { return Math.Max(0, id == "honey" ? honeyTarget() : waxTarget()); }

        /// <summary>Read the local amount lazily once per decision, never per inventory alias.</summary>
        static long LocalAmount(WorldZoneData zone, string id, ref Dictionary<string,long> local)
        {
            if (local == null) local = LocalStock(zone);
            long n; return local.TryGetValue(id, out n) ? n : 0L;
        }

        /// <summary>Check both products against their configured start threshold once per cycle.</summary>
        internal bool NeedsHarvest(WorldZoneData zone, int percent)
        {
            object instance = ActiveStock();
            bool scanned = false, demand = false;
            Dictionary<string,long> local = null;
            foreach (string id in Products) {
                string key; int limit;
                long current;
                if (TryCap(instance, id, out key, out limit)) {
                    if (!scanned) {
                        if (!(bool)scan.Invoke(instance, new object[]{false})) return false;
                        scanned = true;
                    }
                    if (!(bool)measured.Invoke(instance, new object[]{key})) return false;
                    current = (long)amount.Invoke(instance, new object[]{key});
                } else {
                    limit = LocalTarget(id);
                    current = LocalAmount(zone, id, ref local);
                }
                if (DemandCycle.Below(current, limit, percent)) demand = true;
            }
            return demand;
        }

        /// <summary>Revalidate hard caps immediately before a real gathering action.</summary>
        internal bool Blocks(WorldZoneData zone, Dictionary<string,long> forecast)
        {
            object instance = ActiveStock();
            if (instance != null && (!(bool)scan.Invoke(instance, new object[]{false})
                || (bool)wouldBlock.Invoke(instance, new object[]{forecast, false}))) return true;
            Dictionary<string,long> local = null;
            foreach (string id in Products) {
                long n;
                if (!forecast.TryGetValue(id, out n) || n <= 0) continue;
                string key; int cap;
                if (TryCap(instance, id, out key, out cap)) continue; // F6 already enforced exact/group caps
                if (LocalAmount(zone, id, ref local) + n > LocalTarget(id)) return true;
            }
            return false;
        }
    }
}
