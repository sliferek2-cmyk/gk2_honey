using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using State = ZombieWgoData.ZombieGardenerState;

namespace GK2.Honey
{
    [BepInPlugin("pl.gk2.honey", "GK2 Honey", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        const string ExpectedSha = "7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4";
        ConfigEntry<bool> enabledMod, diagnostics;
        Harmony patches;
        static Plugin owner;
        Scheduler scheduler;
        float nextPoll, nextWarning;

        void Awake()
        {
            enabledMod = Config.Bind("Honey", "Enabled", true, "Ogrodnik zbiera miód i wosk w winnicy.");
            diagnostics = Config.Bind("Honey", "Diagnostics", false, "Zapisuj decyzje ogrodnika w LogOutput.log.");
            try {
                string dll = Path.Combine(Path.Combine(Application.dataPath, "Managed"), "Assembly-CSharp.dll");
                using (var hash = SHA256.Create())
                using (var file = File.OpenRead(dll))
                    if (BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant() != ExpectedSha)
                        throw new InvalidOperationException("Niezgodna wersja Assembly-CSharp.dll.");
                StartHooks();
                Logger.LogInfo("GK2 Honey 0.1.0 • zbiór z uli w winnicy, tryb jednoosobowy.");
            } catch (Exception ex) {
                OnDestroy();
                Logger.LogError("GK2 Honey wyłączony. " + ex);
            }
        }

        internal void StartHooks()
        {
            scheduler = new Scheduler(s => { if (diagnostics.Value) Logger.LogInfo(s); });
            patches = new Harmony("pl.gk2.honey");
            patches.PatchAll(typeof(Hooks));
            owner = this;
        }

        void Warn(Exception ex)
        {
            if (Time.realtimeSinceStartup < nextWarning) return;
            nextWarning = Time.realtimeSinceStartup + 30;
            Logger.LogWarning("Pominięto zbiór. " + ex.GetBaseException().Message);
        }

        void Update()
        {
            if (owner != this || !scheduler.HasTrip || Time.realtimeSinceStartup < nextPoll) return;
            nextPoll = Time.realtimeSinceStartup + 0.5f;
            try { scheduler.Poll(enabledMod.Value); }
            catch (Exception ex) { Warn(ex); }
        }

        void OnDestroy()
        {
            if (owner == this) {
                owner = null;
                try { scheduler.CancelInCurrentWorld(); } catch (Exception ex) { Warn(ex); }
            }
            if (patches != null) patches.UnpatchSelf();
        }

        [HarmonyPatch]
        static class Hooks
        {
            // The caller assigns the executor, moves the gardener, performs HP
            // work and deposits the game's actual yield. Never replace a job.
            [HarmonyPatch(typeof(WorldZoneData), "GetOrderForGardener")]
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            static void Offer(WorldZoneData __instance, ZombieWgoData orderTaker,
                Type orderType, SGuid target, ref OrderBase __result)
            {
                if (__result != null || orderType != null || !ReferenceEquals(target, null)
                    || owner == null || !owner.enabledMod.Value) return;
                try { __result = owner.scheduler.TryOffer(__instance, orderTaker); }
                catch (Exception ex) { owner.Warn(ex); }
            }

            [HarmonyPatch(typeof(ZombieWgoData), "GardenerTryStartGathering")]
            [HarmonyPrefix]
            static bool Arrive(ZombieWgoData __instance)
            {
                if (owner == null || !owner.scheduler.IsWorker(__instance)) return true;
                try { return owner.scheduler.Arrive(owner.enabledMod.Value); }
                catch (Exception ex) { owner.Warn(ex); return owner.Abort(); }
            }

            // Do not change the craft system's list of workers from inside Tick.
            // A blocked hit is skipped and the order is released on Update.
            [HarmonyPatch(typeof(ZombieHPActivity), "UseTool")]
            [HarmonyPrefix, HarmonyPriority(Priority.First)]
            static bool CheckHit(ZombieHPActivity __instance, WgoData ___wgoData)
            {
                if (owner == null || !owner.scheduler.IsHive(___wgoData)) return true;
                try { return owner.scheduler.CanHit(__instance.Zombie, owner.enabledMod.Value); }
                catch (Exception ex) { owner.Warn(ex); owner.scheduler.BlockHit(); return false; }
            }

            [HarmonyPatch(typeof(GameSave), "PrepareToSave")]
            [HarmonyPrefix]
            static void BeforeSave(GameSave __instance)
            {
                if (owner == null || !owner.scheduler.HasTrip) return;
                try {
                    if (ReferenceEquals(__instance.WorldData, MainGame.WorldData))
                        owner.scheduler.CancelInCurrentWorld();
                } catch (Exception ex) { owner.Warn(ex); }
            }
        }

        bool Abort()
        {
            try { scheduler.CancelInCurrentWorld(); return false; }
            catch (Exception ex) { Warn(ex); return true; }
        }
    }

    internal sealed class Scheduler
    {
        readonly Action<string> log;
        readonly Dictionary<ZombieWgoData,float> nextScan = new Dictionary<ZombieWgoData,float>();
        readonly List<string> ids = new List<string>();
        StockLimits limits;
        WorldData world;
        Trip trip;
        string lastMessage;
        int cursor;

        sealed class Trip
        {
            internal WorldZoneData Zone;
            internal WgoData Hive;
            internal ZombieWgoData Worker;
            internal GatherOrder Order;
            internal float Started;
            internal bool Blocked;
            internal bool Listed { get { return ReferenceEquals(Zone.FindOrder(Order.UniqueId), Order); } }
            internal bool Assigned { get { return Order.ExecutorUniqueId == Worker.UniqueId; } }
        }

        internal Scheduler(Action<string> log) { this.log = log; }
        internal bool HasTrip { get { return trip != null; } }
        internal bool IsWorker(ZombieWgoData z) { return trip != null && ReferenceEquals(trip.Worker, z); }
        internal bool IsHive(WgoData hive) { return trip != null && ReferenceEquals(trip.Hive, hive); }

        void Report(string message)
        {
            if (message == lastMessage) return;
            lastMessage = message;
            log(message);
        }

        static bool Solo()
        {
            return MainGame.Instance != null && MainGame.Instance.gameState == MainGame.GameState.InGame
                && (!LazyNetwork.IsInitialized || (LazyNetwork.NetworkManager != null && !LazyNetwork.NetworkManager.IsCoopGame));
        }

        void Reset(WorldData current)
        {
            world = current;
            ids.Clear();
            nextScan.Clear();
            cursor = 0;
            trip = null;
            limits = null;
            lastMessage = null;
        }

        bool Registered(ZombieWgoData z)
        {
            var registry = MainGame.ZombieSystemData;
            var found = registry == null ? null : registry.GetZombie(z.UniqueId);
            return found == null ? ReferenceEquals(world.GetWgoData(z.UniqueId), z) : ReferenceEquals(found, z);
        }

        static bool FreeHands(ZombieWgoData z)
        {
            return (z.GardenerPortableItem == null || z.GardenerPortableItem.IsEmpty)
                && z.GardenerCargo != null && z.GardenerCargo.Data.IsInventoryEmpty();
        }

        static bool Vineyard(WorldZoneData zone)
        {
            return zone != null && String.Equals(zone.id, "vineyard", StringComparison.OrdinalIgnoreCase);
        }

        internal OrderBase TryOffer(WorldZoneData zone, ZombieWgoData z)
        {
            if (!Vineyard(zone) || z == null || z.ZombieType != ZombieType.Gardener
                || z.GardenerState != State.OnStation || !ReferenceEquals(zone, z.WorldZoneData)
                || !Solo() || MainGame.IsGamePaused || MainGame.WorldData == null) return null;
            if (!ReferenceEquals(world, MainGame.WorldData)) Reset(MainGame.WorldData);
            if (trip != null) return null;
            float now = Time.realtimeSinceStartup, next;
            if (nextScan.TryGetValue(z, out next) && now < next) return null;
            nextScan[z] = now + 4f;
            if (z.GardenerRefusesGatherOrders || !FreeHands(z) || !Registered(z))
                return null;

            if (limits == null) {
                if (GameBalance.Me == null || GameBalance.Me.wgoDefs == null || GameBalance.Me.wgoDefs.Count == 0) return null;
                ids.Clear();
                foreach (var def in GameBalance.Me.wgoDefs)
                    if (Harvest.Candidate(def)) ids.Add(def.id);
                limits = new StockLimits();
                Report("Rozpoznane typy uli → " + String.Join(", ", ids.ToArray()));
            }

            var candidates = new List<WgoData>();
            foreach (var id in ids)
                foreach (var w in world.GetWgoDataList(id))
                    if (w != null && w.WorldId == z.WorldId && ReferenceEquals(w.WorldZoneData, zone))
                        candidates.Add(w);

            string reason = "Brak gotowego ula w strefie winnicy.";
            for (int i = 0; i < candidates.Count; i++) {
                int index = (cursor + i) % candidates.Count;
                WgoData w = candidates[index];
                var job = new Trip { Worker = z, Zone = zone, Hive = w, Started = now };
                if (!Available(job)) continue;
                reason = Harvest.Check(z, w, zone, limits);
                if (reason != null) continue;
                job.Order = new GatherOrder(w.UniqueId, Item.Empty);
                if (zone.IsOrderSuspended(job.Order) || !job.Order.CanBeTakenBy(z)) {
                    reason = "Gra lub inny mod wstrzymał zbiór.";
                    continue;
                }
                cursor = index + 1;
                trip = job;
                try {
                    zone.PlaceNewOrder(job.Order);
                    if (!job.Listed || !SGuid.IsNullOrEmpty(job.Order.ExecutorUniqueId)) {
                        trip = null;
                        return null;
                    }
                    Report("Zlecono zbiór z ula " + w.id + " • " + w.UniqueId.Id);
                    return job.Order;
                } catch {
                    CancelInCurrentWorld();
                    throw;
                }
            }
            Report(reason);
            return null;
        }

        bool Available(Trip job)
        {
            WgoData w = job.Hive;
            var z = job.Worker;
            if (!Vineyard(job.Zone) || z.ZombieType != ZombieType.Gardener
                || !ReferenceEquals(z.WorldZoneData, job.Zone) || !ReferenceEquals(w.WorldZoneData, job.Zone)
                || z.WorldId != w.WorldId || !ReferenceEquals(world.GetWgoData(w.UniqueId), w)
                || w.IsHidden || w.isTempObject || w.IsMoving || w.isRemovingFromData
                || BuildMoveHelper.IsLifted(w.UniqueId) || !Harvest.Candidate(w.Definition)
                || w.HpComponent == null || w.HpComponent.Hp <= 0 || w.HpComponent.isDeathDelayed
                || w.CraftComponent == null || w.CraftComponent.IsDestroyingCraftActive
                || w.CraftComponent.IsWorkPausedByMove() || w.CraftComponent.CurrentCraftElement != null
                || (w.Worker != null && !ReferenceEquals(w.Worker, z))) return false;
            if (job.Zone.Orders != null)
                foreach (OrderBase other in job.Zone.Orders)
                    if (other != null && !ReferenceEquals(other, job.Order)
                        && other.TargetWgoUniqueId == w.UniqueId) return false;
            return true;
        }

        bool Ready(bool enabled)
        {
            return enabled && !trip.Blocked && Available(trip) && FreeHands(trip.Worker)
                && Harvest.Check(trip.Worker, trip.Hive, trip.Zone, limits) == null;
        }

        internal bool Arrive(bool enabled)
        {
            if (!Solo() || !ReferenceEquals(MainGame.WorldData, world) || !trip.Listed || !trip.Assigned) return true;
            if (Ready(enabled)) return true;
            CancelInCurrentWorld();
            return false;
        }

        internal void BlockHit() { if (trip != null) trip.Blocked = true; }

        internal bool CanHit(ZombieWgoData z, bool enabled)
        {
            if (!IsWorker(z) || !Solo() || !ReferenceEquals(MainGame.WorldData, world)
                || !trip.Listed || !trip.Assigned) return true;
            if (Ready(enabled) && ReferenceEquals(trip.Hive.Worker, z)) return true;
            BlockHit();
            return false;
        }

        internal void CancelInCurrentWorld()
        {
            Trip job = trip;
            if (job == null || !ReferenceEquals(world, MainGame.WorldData) || !Solo()) return;
            if (job.Listed && (job.Assigned || SGuid.IsNullOrEmpty(job.Order.ExecutorUniqueId))) {
                // RemoveOrder notifies the gardener and lets the game reassign it.
                job.Zone.RemoveOrder(job.Order.UniqueId);
                Report("Zwolniono zlecenie przy ulu.");
            }
            if (FreeHands(job.Worker)) trip = null;
        }

        internal void Poll(bool enabled)
        {
            if (trip == null || !Solo()) return;
            if (!ReferenceEquals(world, MainGame.WorldData)) { Reset(null); return; }
            if (MainGame.IsGamePaused) return;
            var z = trip.Worker;
            bool gone = z.ZombieType != ZombieType.Gardener || !ReferenceEquals(z.WorldZoneData, trip.Zone)
                || !Registered(z);
            if (!trip.Listed) {
                // Keep one reservation until the previous load reaches the zone store.
                if (gone || FreeHands(z)) { trip = null; Report("Zlecenie przy ulu zakończone."); }
                return;
            }
            if (gone || !trip.Assigned || !enabled || trip.Blocked || z.GardenerState == State.FailedToFindPath
                || Time.realtimeSinceStartup - trip.Started > 120f) {
                CancelInCurrentWorld();
                if (gone) trip = null;
                return;
            }
            // Some renewable objects revive in place, without a replaced garden
            // bed. Finish only our own gathering activity after the native drop.
            if (z.GardenerState == State.GatheringPlants && !FreeHands(z)
                && ReferenceEquals(z.AttachedWgoData, trip.Hive))
                z.GardenerStopWorkActivity(null, false);
        }
    }
}
