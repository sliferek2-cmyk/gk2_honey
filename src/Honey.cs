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
    [BepInPlugin("pl.gk2.honey", "GK2 Honey", "0.1.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
        const string ExpectedSha = "7f8170ceee77ca3750aae1532a989f696742ecccb16491090dffb3f52099dfa4";
        ConfigEntry<bool> enabledMod, diagnostics;
        ConfigEntry<int> scanMinutes, startPercent, honeyTarget, waxTarget;
        Harmony patches;
        static Plugin owner;
        Scheduler scheduler;
        float nextPoll, nextWarning;

        void Awake()
        {
            enabledMod = Config.Bind("Honey", "Enabled", true, "Ogrodnik zbiera miód i wosk w winnicy.");
            diagnostics = Config.Bind("Honey", "Diagnostics", false, "Zapisuj decyzje ogrodnika w LogOutput.log.");
            scanMinutes = Config.Bind("Honey", "ScanMinutes", 9, "Minuty aktywnej rozgrywki pomiedzy sprawdzeniami zapotrzebowania i uli (8-10 domyslnie 9).");
            startPercent = Config.Bind("Honey", "StartPercent", 50, "Rozpocznij cykl ponizej tego procentu docelowego zapasu (1-100).");
            honeyTarget = Config.Bind("Honey", "HoneyTarget", 100, "Docelowy lokalny zapas miodu, gdy F6 nie ma limitu tego produktu; 0 zatrzymuje zbior.");
            waxTarget = Config.Bind("Honey", "WaxTarget", 100, "Docelowy lokalny zapas wosku, gdy F6 nie ma limitu tego produktu; 0 zatrzymuje zbior.");
            try {
                string dll = Path.Combine(Path.Combine(Application.dataPath, "Managed"), "Assembly-CSharp.dll");
                using (var hash = SHA256.Create())
                using (var file = File.OpenRead(dll))
                    if (BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant() != ExpectedSha)
                        throw new InvalidOperationException("Niezgodna wersja Assembly-CSharp.dll.");
                StartHooks();
                Logger.LogInfo("GK2 Honey 0.1.1 • zbiór z uli w winnicy, tryb jednoosobowy.");
            } catch (Exception ex) {
                OnDestroy();
                Logger.LogError("GK2 Honey wyłączony. " + ex);
            }
        }

        internal void StartHooks()
        {
            scheduler = new Scheduler(s => { if (diagnostics.Value) Logger.LogInfo(s); },
                () => scanMinutes == null ? 9 : Math.Max(1, Math.Min(60, scanMinutes.Value)),
                () => startPercent == null ? 50 : startPercent.Value,
                () => honeyTarget == null ? 100 : Math.Max(0, honeyTarget.Value),
                () => waxTarget == null ? 100 : Math.Max(0, waxTarget.Value));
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
            if (owner != this) return;
            try {
                // A shared, allocation-free clock; no inventory or hive query per frame.
                if (enabledMod.Value) scheduler.Advance(Time.deltaTime);
                if (!scheduler.HasTrip || Time.realtimeSinceStartup < nextPoll) return;
                nextPoll = Time.realtimeSinceStartup + 0.5f;
                scheduler.Poll(enabledMod.Value);
            } catch (Exception ex) { Warn(ex); }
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
        readonly DemandCycle cycle = new DemandCycle();
        readonly Queue<WgoData> pending = new Queue<WgoData>();
        readonly Func<int> minutes, percent, honeyTarget, waxTarget;
        readonly List<string> ids = new List<string>();
        StockLimits limits;
        WorldData world;
        Trip trip;
        string lastMessage;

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

        /// <summary>Creates one demand timer for the entire world, not one per worker.</summary>
        internal Scheduler(Action<string> log, Func<int> minutes = null, Func<int> percent = null,
            Func<int> honeyTarget = null, Func<int> waxTarget = null)
        {
            this.log = log;
            this.minutes = minutes ?? (() => 9);
            this.percent = percent ?? (() => 50);
            this.honeyTarget = honeyTarget ?? (() => 100);
            this.waxTarget = waxTarget ?? (() => 100);
        }

        /// <summary>Advance only while the current single-player world is unpaused.</summary>
        internal void Advance(float elapsed)
        {
            if (!Solo() || MainGame.IsGamePaused || MainGame.WorldData == null) return;
            if (!ReferenceEquals(world, MainGame.WorldData)) Reset(MainGame.WorldData);
            cycle.Advance(elapsed);
        }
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
            pending.Clear();
            cycle.Reset();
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
            // No expensive checks until a scheduled scan or an already queued hive.
            if (pending.Count == 0 && !cycle.Due) return null;
            if (z.GardenerRefusesGatherOrders || !FreeHands(z) || !Registered(z)
                || z.Hand == null || z.Hand.IsEmpty || z.Hand.Definition == null
                || z.Hand.Definition.type != ItemType.Shovel) return null;
            float now = Time.realtimeSinceStartup;

            if (limits == null) {
                if (GameBalance.Me == null || GameBalance.Me.wgoDefs == null || GameBalance.Me.wgoDefs.Count == 0) return null;
                ids.Clear();
                foreach (var def in GameBalance.Me.wgoDefs)
                    if (Harvest.Candidate(def)) ids.Add(def.id);
                limits = new StockLimits(honeyTarget, waxTarget);
                Report("Rozpoznane typy uli → " + String.Join(", ", ids.ToArray()));
            }

            if (pending.Count == 0) {
                cycle.Begin(minutes() * 60f);
                if (!limits.NeedsHarvest(zone, percent())) {
                    Report("Zapas miodu i wosku nie wymaga uzupelnienia.");
                    return null;
                }
                QueueHives(zone, z);
            }

            string reason = "Brak gotowego ula w strefie winnicy.";
            while (pending.Count > 0) {
                WgoData w = pending.Dequeue();
                var job = new Trip { Worker = z, Zone = zone, Hive = w, Started = now };
                if (!Available(job)) continue;
                reason = Harvest.Check(z, w, zone, limits);
                if (reason != null) continue;
                job.Order = new GatherOrder(w.UniqueId, Item.Empty);
                if (zone.IsOrderSuspended(job.Order) || !job.Order.CanBeTakenBy(z)) {
                    reason = "Gra lub inny mod wstrzymał zbiór.";
                    continue;
                }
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

        /// <summary>Build a single bounded batch; subsequent workers reuse this queue.</summary>
        void QueueHives(WorldZoneData zone, ZombieWgoData worker)
        {
            var seen = new HashSet<WgoData>();
            foreach (var id in ids) {
                var entries = world.GetWgoDataList(id);
                if (entries == null) continue;
                foreach (var w in entries)
                    if (w != null && w.WorldId == worker.WorldId && ReferenceEquals(w.WorldZoneData, zone)
                        && seen.Add(w)) pending.Enqueue(w);
            }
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
