using System;
using System.Reflection;
using GK2.Honey;
using UnityEngine;
using BepInEx.Configuration;
using State = ZombieWgoData.ZombieGardenerState;

class Tests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Plugin mod = new Plugin();
    static readonly ConfigEntry<bool> enabled = new ConfigEntry<bool> { Value=true };
    static WorldZoneData zone = new WorldZoneData();
    static WgoData hive;
    static ZombieWgoData z, second;
    static int checks;
    static void Check(bool success, string test)
    {
        if (!success) throw new Exception("Failed: " + test);
        checks++;
    }
    static void Invoke(string method) { typeof(Plugin).GetMethod(method, Private).Invoke(mod, null); }
    static OrderBase Ask(ZombieWgoData worker)
    {
        Time.realtimeSinceStartup += 5;
        Time.deltaTime = 540;
        Invoke("Update");
        Time.deltaTime = 0;
        return zone.GetOrderForGardener(worker, null, null);
    }
    static void Skip(string why)
    {
        Check(Ask(z)==null && zone.Orders.Count==0, why);
    }
    static OrderBase Assign()
    {
        var job=Ask(z);
        Check(job is GatherOrder && job.TargetWgoUniqueId==hive.UniqueId && zone.Orders.Count==1, "assigned only one hive");
        job.ExecutorUniqueId=z.UniqueId;
        z.GardenerState=State.Moving;
        return job;
    }
    static void Poll() { Time.realtimeSinceStartup++; Invoke("Update"); }
    static void Main()
    {
        // Unit tests of the exact threshold and one shared active-play timer.
        var cycle = new DemandCycle();
        Check(cycle.Due, "first scan");
        cycle.Begin(540); cycle.Advance(539); Check(!cycle.Due,"wait until interval");
        cycle.Advance(0); cycle.Advance(Single.NaN); Check(!cycle.Due,"invalid or paused elapsed ignored");
        cycle.Advance(1); Check(cycle.Due,"interval elapsed");
        cycle.Begin(540); cycle.Reset(); Check(cycle.Due,"new world reset");
        Check(DemandCycle.Below(49,100,50) && !DemandCycle.Below(50,100,50),"strict half");
        Check(!DemandCycle.Below(0,0,50) && !DemandCycle.Below(100,100,50),"stop and full");
        Check(DemandCycle.Below(1,3,50) && !DemandCycle.Below(2,3,50),"odd cap");
        var def = new WGODef {id="ready_beehive", replaceToWgoOnDie=new LazyExpression()};
        def.deathChanceItems.chanceOutputItems.Add(new ChanceOutputItem {id="honey", maxValue=new LazyExpression{Value=6}});
        var group = new Group();
        group.chanceItems.Add(new ChanceOutputItem {id="beeswax", count=new LazyExpression{Value=2}});
        def.deathChanceItems.groupChanceOutputItems.Add(group);
        Check(Harvest.Candidate(def),"renewable hive");
        def.id="wild_beehive"; Check(!Harvest.Candidate(def),"wild hive"); def.id="ready_beehive";
        def.replaceToWgoOnDie=null; Check(!Harvest.Candidate(def),"no dismantling"); def.reviveOnDie=true;
        var crop=new WGODef{id="vineyard_grapes",reviveOnDie=true};
        crop.deathChanceItems.chanceOutputItems.Add(new ChanceOutputItem{id="grapes"});
        Check(!Harvest.Candidate(crop),"no picking crops");
        GameBalance.Me.wgoDefs.AddRange(new[]{def,crop});
        hive=new WgoData {Definition=def,WorldZoneData=zone};
        var forecast=Harvest.Estimate(hive);
        Check(forecast["honey"]==6 && forecast["beeswax"]==2,"group and direct quantities");
        MainGame.WorldData.Targets.Add(hive);
        z=new ZombieWgoData{WorldZoneData=zone};
        second=new ZombieWgoData{WorldZoneData=zone};
        MainGame.ZombieSystemData.Workers.AddRange(new[]{z,second});
        typeof(Plugin).GetField("enabledMod",Private).SetValue(mod,enabled);
        typeof(Plugin).GetField("diagnostics",Private).SetValue(mod,new ConfigEntry<bool>());
        mod.StartHooks();

        zone.Ordinary=new OrderBase();
        Check(Ask(z)==zone.Ordinary && zone.Orders.Count==0,"ordinary order wins");
        zone.Ordinary=null;
        Check(zone.GetOrderForGardener(z,typeof(GatherOrder),null)==null,"specific order type");
        Check(zone.GetOrderForGardener(z,null,hive.UniqueId)==null,"specific target");
        enabled.Value=false; Skip("disabled"); enabled.Value=true;
        LazyNetwork.IsInitialized=true; LazyNetwork.NetworkManager.IsCoopGame=true; Skip("coop"); LazyNetwork.IsInitialized=false;
        MainGame.IsGamePaused=true; Skip("paused"); MainGame.IsGamePaused=false;
        zone.id="vineyard_basement"; Skip("cellar"); zone.id="vineyard";
        z.GardenerState=State.Moving; Skip("busy"); z.GardenerState=State.OnStation;
        z.ZombieType=ZombieType.Crafter; Skip("role"); z.ZombieType=ZombieType.Gardener;
        z.Hand.Definition.type=ItemType.Other; Skip("shovel"); z.Hand.Definition.type=ItemType.Shovel;
        z.Skill=false; Skip("mastery"); z.Skill=true;
        z.Tool=false; Skip("tool"); z.Tool=true;
        z.Accept=false; Skip("order veto"); z.Accept=true;
        z.GardenerRefusesGatherOrders=true; Skip("refuses"); z.GardenerRefusesGatherOrders=false;
        z.GardenerCargo.Room=false; Skip("cargo full"); z.GardenerCargo.Room=true;
        zone.Room=false; Skip("no storage"); zone.Room=true;
        zone.Suspended=true; Skip("suspended"); zone.Suspended=false;
        hive.WorldId="elsewhere"; Skip("wrong map"); hive.WorldId=z.WorldId;
        hive.WorldZoneData=new WorldZoneData(); Skip("other zone instance"); hive.WorldZoneData=zone;
        hive.HpComponent.Hp=0; Skip("spent"); hive.HpComponent.Hp=5;
        hive.Worker=second; Skip("occupied"); hive.Worker=null;
        BuildMoveHelper.Lifted=hive.UniqueId; Skip("lifted"); BuildMoveHelper.Lifted=null;
        hive.CraftComponent.CurrentCraftElement=new object(); Skip("active craft"); hive.CraftComponent.CurrentCraftElement=null;
        zone.Orders.Add(new OrderBase{TargetWgoUniqueId=hive.UniqueId});
        Check(Ask(z)==null && zone.Orders.Count==1,"player order retained"); zone.Orders.Clear();
#if STOCK
        var f6=GK2.GlobalStockManager.Plugin.Me;
        f6.Active=true;
        f6.Honey=5; Skip("honey cap"); f6.Honey=6;
        f6.Wax=1; Skip("wax cap"); f6.Wax=2;
        f6.Readable=false; Skip("unavailable stock"); f6.Readable=true;
#endif
        // One clock for both workers; no scan at exactly half or until the timer expires.
        var bin=new WgoData{Definition=new WGODef{id="chest"},WorldZoneData=zone};
        bin.Inventory.Data.Inventory.Add(new Item{id="honey",Count=50});
        bin.Inventory.Data.Inventory.Add(new Item{id="beeswax",Count=50});
        zone.MultiInventoryWgoDatas.Add(bin);
#if STOCK
        f6.HoneyStock=50; f6.WaxStock=50;
#endif
        Skip("both products at threshold");
        bin.Inventory.Data.Inventory[0].Count=49;
#if STOCK
        f6.HoneyStock=49;
#endif
        Check(zone.GetOrderForGardener(second,null,null)==null,"second gardener cannot bypass timer");
        MainGame.IsGamePaused=true; Time.deltaTime=540; Invoke("Update"); MainGame.IsGamePaused=false; Time.deltaTime=0;
        Check(zone.GetOrderForGardener(second,null,null)==null,"pause does not advance timer");
        Assign(); Check(Ask(second)==null && zone.Orders.Count==1,"two gardeners");
        zone.MultiInventoryWgoDatas.Clear();
#if STOCK
        f6.HoneyStock=0; f6.WaxStock=0;
#endif
        zone.Room=false; z.Arrive(); Check(zone.Orders.Count==0 && z.Arrivals==0,"full on arrival");
        zone.Room=true; z.GardenerState=State.OnStation;
        Assign(); MainGame.WorldData.Targets.Clear(); z.Arrive();
        Check(zone.Orders.Count==0 && z.Arrivals==0,"player harvested first");
        MainGame.WorldData.Targets.Add(hive); z.GardenerState=State.OnStation;
        Assign(); z.GardenerState=State.FailedToFindPath; Poll();
        Check(zone.Orders.Count==0,"unreachable");
        z.GardenerState=State.OnStation; Assign();
        var save = new GameSave(); save.PrepareToSave(null);
        Check(save.Saved==1 && zone.Orders.Count==0,"no temporary order in save");
        z.GardenerState=State.OnStation; Assign(); z.Arrive(); hive.Worker=z;
        Check(z.Arrivals==1,"native arrival");
        var activity=new ZombieHPActivity(hive,z);
        activity.UseTool(z.Hand,1); Check(hive.HpComponent.Hp==4,"valid native hit");
#if STOCK
        f6.Wax=1;
#else
        zone.Room=false;
#endif
        activity.UseTool(z.Hand,1); Poll();
        Check(hive.HpComponent.Hp==4 && zone.Orders.Count==0,"conditions changed before hit");
#if STOCK
        f6.Wax=2;
#endif
        zone.Room=true; hive.Worker=null;
        z.GardenerState=State.OnStation; OrderBase picked=Assign();
        zone.RemoveOrder(picked.UniqueId);
        z.GardenerCargo.Data.Inventory.Add(new Item{id="honey", Count=4});
        Poll(); Check(Ask(second)==null,"wait for deposit");
        z.GardenerCargo.Data.Inventory.Clear(); Poll();
        Check(Ask(second)!=null,"resume after unloading");
        Poll(); Check(zone.Orders.Count==0,"abandoned job");
        var old=MainGame.WorldData;
        z.GardenerState=State.OnStation; Assign();
        MainGame.WorldData=new WorldData(); Poll();
        Check(zone.Orders.Count==1 && old.Targets.Count==1,"world isolation");
        zone.Orders.Clear(); MainGame.WorldData=old; z.GardenerState=State.OnStation;
        var own=new Scheduler(s=>{});
        zone.ThrowAfterAdding=true;
        try { own.TryOffer(zone,z); throw new Exception("expected event failure"); }
        catch (Exception ex) { Check(ex.Message=="add event" && zone.Orders.Count==0,"registration rollback"); }
        zone.ThrowAfterAdding=false;
        Invoke("OnDestroy"); Check(Ask(z)==null, "unpatch");
        Console.WriteLine("OK, "+checks+" checks");
    }
}
