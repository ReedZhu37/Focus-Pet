using FocusPet.Core;
using System.Text.Json;

if (args is ["--restart-fixture", var step, var fixtureDirectory])
{
    RestartFixture.Run(step, fixtureDirectory);
    return;
}

var dir = Path.Combine(Path.GetTempPath(), "focuspet-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
var path = Path.Combine(dir, "profile.json");
var store = new ProfileStore(path);
int count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
void Throws<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { Check(true, name); return; }
    throw new Exception("FAIL: " + name);
}
try
{
    var now = DateTimeOffset.Parse("2026-12-28T00:00:00Z");
    var initial = store.LoadOrCreate(now);
    Check(initial.Pets.Length == 1 && initial.Pets[0].Name == "Toast" && initial.SelectedPetId == initial.Pets[0].Id, "Starter pet created and selected");
    Check(initial.Wallet == new Wallet() && initial.Settings.DailyGoalMinutes == 60, "Initial wallet and settings");
    Check(new ProfileStore(path).LoadOrCreate(now).SelectedPetId == initial.SelectedPetId, "Reopen preserves companion identity");
    store.Update(p => p with { Wallet = p.Wallet with { Coins = 12 }, Settings = p.Settings with { DailyGoalMinutes = 90 } });
    var reopened = new ProfileStore(path).LoadOrCreate(now);
    Check(reopened.Wallet.Coins == 12 && reopened.Settings.DailyGoalMinutes == 90, "Single transaction persists wallet and settings together");
    var before = File.ReadAllBytes(path);
    Throws<InvalidDataException>(() => store.Update(p => p with { Wallet = new Wallet(Coins: -1) }), "Negative balance rejected");
    Check(File.ReadAllBytes(path).SequenceEqual(before), "Rejected transaction does not touch save");
    Throws<InvalidOperationException>(() => store.Update(_ => throw new InvalidOperationException()), "Failed transaction rejected");
    Check(File.ReadAllBytes(path).SequenceEqual(before), "Failed transaction preserves bytes");
    File.WriteAllText(path, "{\"schemaVersion\":99}");
    Throws<InvalidDataException>(() => store.LoadOrCreate(now), "Unknown schema rejected");
    Check(File.ReadAllText(path) == "{\"schemaVersion\":99}", "Unknown version not reset");
    File.WriteAllText(path, "{");
    Throws<JsonException>(() => store.LoadOrCreate(now), "Corrupt JSON rejected");
    Check(File.ReadAllText(path) == "{", "Corrupt save not reset");
    // Each fixture uses a separate save to avoid reward streak and pity contamination.
    FocusSessionService Make(string name, FakeClock clock, Func<int,int>? rng = null, int misses = 0)
    {
        var st = new ProfileStore(Path.Combine(dir, name + ".json"));
        st.LoadOrCreate(clock.GetUtcNow());
        if (misses != 0) st.Update(p => p with { Wallet = p.Wallet with { EggMisses = misses } });
        return new FocusSessionService(st, clock, rng ?? (_ => 0), TimeZoneInfo.Utc);
    }
    foreach (var (seconds, expected) in new[] { (59, SessionStatus.Cancelled), (60, SessionStatus.NoReward),
        (299, SessionStatus.NoReward), (300, SessionStatus.Unclaimed) })
    {
        var clock = new FakeClock(now);
        var svc = Make("boundary-" + seconds, clock);
        svc.Open();
        svc.Start(15, "Homework");
        clock.Advance(TimeSpan.FromSeconds(seconds));
        var result = svc.End();
        var session = result.Profile.Sessions.Single();
        Check(session.Status == expected && session.ActualMinutes == seconds / 60 &&
            session.EndedEarly && result.Profile.ActiveSession is null, $"Early end {seconds}s -> {expected}");
        Check(svc.Summarize(result.Profile).TodayMinutes == seconds / 60, $"Daily time {seconds}s");
        Check(expected == SessionStatus.Unclaimed ? session.Reward == new Reward(1,1,1,false) &&
            result.Profile.Wallet.EggMisses == 1 : session.Reward == new Reward() &&
            result.Profile.Wallet.EggMisses == 0, $"Reward boundary {seconds}s");
    }
    var shortClock = new FakeClock(now);
    var shortService = Make("early-claimed", shortClock);
    shortService.Open(); shortService.Start(15); shortClock.Advance(TimeSpan.FromMinutes(5));
    var earlyPending = shortService.End().Pending!;
    var earlyClaimed = shortService.Claim(earlyPending.Id);
    Check(shortService.Summarize(earlyClaimed.Profile) == new FocusSummary(5,1,1,1,1),
        "Original lifetime XP-based metric is deliberately distinguished from daily actual time");
    var c = new FakeClock(now);
    int draws = 0;
    var service = Make("natural", c, n => {draws++;return n - 1;});
    service.Open();
    var start = service.Start(5, "Natural"); var id = start.Running!.Id;
    Throws<InvalidOperationException>(() => service.Start(15), "Duplicate active start rejected");
    c.Advance(TimeSpan.FromMinutes(5));
    var complete = service.Tick();
    Check(complete.Pending?.Reward == new Reward(5,8,2,false) && complete.Profile.Wallet.Coins == 0, "Natural five-minute rewards, no preclaim grant");
    int beforeClaimDraws = draws;
    var reopenedService = new FocusSessionService(new ProfileStore(Path.Combine(dir,"natural.json")), c,
        _ => throw new Exception("No reroll permitted"), TimeZoneInfo.Utc);
    var preclaim = reopenedService.Open();
    Check(preclaim.Pending?.Id == id && preclaim.Pending?.Reward == complete.Pending?.Reward, "Reload keeps pending reward and ID");
    Throws<InvalidOperationException>(() => reopenedService.Start(5), "New start blocked pending claim");
    var claimed = reopenedService.Claim(id);
    Check(claimed.Profile.Wallet == new Wallet(8,2,0,1,5) &&
        claimed.Profile.Pets.Single().Experience == 5 && claimed.Pending == null, "Claim atomically grants wallet, pet XP and status");
    var second = new FocusSessionService(new ProfileStore(Path.Combine(dir,"natural.json")), c,
        _ => throw new Exception("No reroll permitted"), TimeZoneInfo.Utc);
    second.Open(); var duplicate = second.Claim(id);
    Check(duplicate.Profile.Wallet == claimed.Profile.Wallet && duplicate.Profile.Pets.Single().Experience == 5 &&
        draws == beforeClaimDraws, "Reload and duplicate claim do not grant or reroll");
    Check(second.Summarize(duplicate.Profile) == new FocusSummary(5,5,1,1,1), "Calendar claimed totals");
    var pc = new FakeClock(now.AddHours(23).AddMinutes(58));
    var ps = Make("pause", pc);
    ps.Open(); ps.Start(10); pc.Advance(TimeSpan.FromMinutes(2));
    Check(ps.Pause().RemainingMilliseconds == 480_000, "Pause captures remaining time");
    pc.Advance(TimeSpan.FromHours(4));
    var restored = new FocusSessionService(new ProfileStore(Path.Combine(dir,"pause.json")), pc, _ => 0, TimeZoneInfo.Utc);
    Check(restored.Open().RemainingMilliseconds == 480_000, "Pause survives wall-clock midnight and restart");
    restored.Resume(); pc.Advance(TimeSpan.FromMinutes(3));
    Check(restored.End().Pending?.ActualMinutes == 5, "Resumed focus excludes paused time");
    var rc = new FakeClock(now);
    var rs = Make("restore", rc); rs.Open(); rs.Start(5); rc.Advance(TimeSpan.FromMinutes(2));
    var restoredRunning = new FocusSessionService(new ProfileStore(Path.Combine(dir,"restore.json")), rc, _ => 0, TimeZoneInfo.Utc);
    Check(restoredRunning.Open().RemainingMilliseconds == 180_000, "Running restart recovers deadline");
    rc.Advance(TimeSpan.FromMinutes(3));
    Check(restoredRunning.Tick().Pending?.ActualMinutes == 5, "Restored session completes normally");
    var wc = new FakeClock(now); var ws = Make("wall", wc); ws.Open(); var activeView=ws.Start(5);
    wc.MoveWall(TimeSpan.FromHours(1)); wc.Advance(TimeSpan.FromSeconds(10));
    Check(ws.Remaining(activeView.Profile.ActiveSession) == 290_000, "Live wall clock change does not advance countdown");
    foreach(var (m,chance) in new[] {(24,1),(25,2),(44,2),(45,4),(59,4),(60,6)})
        Check(FocusRewards.EggChance(m,0)==chance,$"Egg probability threshold {m}");
    Check(FocusRewards.EggChance(60,100)==9,"Streak bonus capped at 3");
    Check(FocusRewards.Calculate(5,false,0,9,_=>0) == (new Reward(5,5,1,true),0),"10th qualifying miss guarantees egg");
    Check(FocusRewards.Calculate(5,true,0,9,_=>0) == (new Reward(1,1,1,false),10),"Early session never grants pity egg");
    Check(FocusSessionService.Abbreviate("a👩‍💻b",2)=="a👩‍💻...", "Grapheme-safe label abbreviation");
    Throws<ArgumentOutOfRangeException>(() => service.Start(4),"Duration below minimum rejected");
    Throws<ArgumentOutOfRangeException>(() => service.Start(241),"Duration above maximum rejected");
    Throws<ArgumentException>(() => service.Start(10,new string('x',61)),"Label over 60 rejected");
    // Stage 3: use separate disposable wallet and deterministic time.
    var petPath = Path.Combine(dir,"pets.json");
    var petClock = new FakeClock(now);
    var petStore = new ProfileStore(petPath);
    var initialPets = petStore.LoadOrCreate(now);
    var starter = initialPets.SelectedPetId!.Value;
    var petService = new PetService(petStore, petClock);
    Check(petService.BeginHatch().HatchDraft == null, "Hatch with zero resources not started");
    petStore.Update(p => p with { Wallet = p.Wallet with { Eggs = 1, Essence = 99 } });
    Check(petService.BeginHatch().HatchDraft == null, "Hatch requires all 100 essence");
    petStore.Update(p => p with { Wallet = p.Wallet with { Essence = 100, Coins = 17 },
        OwnedLookKeys = ["mint_star", "unknown_test"] });
    var draftState = petService.BeginHatch();
    var draftId = draftState.HatchDraft!.Id;
    Check(draftState.Pets.Length == 1 && draftState.Wallet.Essence == 100 && draftState.Wallet.Eggs == 1,
        "Initial draft costs nothing and creates no pet");
    Check(petService.BeginHatch().HatchDraft?.Id == draftId, "Repeated begin resumes same draft");
    Throws<ArgumentException>(() => petService.AdvanceName(draftId,"  "),"Blank hatch name rejected");
    Throws<ArgumentException>(() => petService.AdvanceName(draftId,"a\u0001b"),"Control character rejected");
    Throws<ArgumentException>(() => PetService.ValidateName(string.Concat(Enumerable.Repeat("😀",21))),"21 Unicode code points rejected");
    Check(PetService.ValidateName(string.Concat(Enumerable.Repeat("😀",20))).Length == 40,"20 non-BMP code points accepted");
    petService.SaveDraftName(draftId, "Mallow");
    var reopenPetStore = new ProfileStore(petPath);
    var reopenPet = new PetService(reopenPetStore, petClock);
    Check(reopenPetStore.LoadOrCreate(now).HatchDraft?.Name == "Mallow", "Draft text persists after restart");
    var named = reopenPet.AdvanceName(draftId, " Mallow ");
    Check(named.HatchDraft?.Name == "Mallow" && named.HatchDraft.Step == HatchStep.Appearance, "Name trims and advances");
    Check(PetLooks.Available(named).Select(x=>x.Key).SequenceEqual(new[]{"classic_cat","headphones_cat","winter_cat","mint_star"}),
        "Exactly free looks and recognized owned looks are available");
    Throws<ArgumentException>(() => reopenPet.ChooseLook(draftId,"cloud_wings"),"Locked look rejected");
    Throws<ArgumentException>(() => reopenPet.ChooseLook(draftId,"original"),"Original placeholder not selectable");
    reopenPet.ChooseLook(draftId,"mint_star");
    var preview = reopenPet.AdvanceAppearance(draftId);
    Check(preview.HatchDraft?.Step == HatchStep.Preview && preview.Wallet.Essence == 100 && preview.Pets.Length == 1,
        "Preview persists with no currency deduction");
    Check(reopenPet.Back(draftId).HatchDraft?.Step == HatchStep.Appearance &&
        reopenPet.Back(draftId).HatchDraft?.Step == HatchStep.Name, "Back navigation preserves draft");
    petService.AdvanceName(draftId,"Mallow");
    Check(petService.AdvanceAppearance(draftId).HatchDraft?.LookKey == "mint_star","Appearance survives back to name");
    Throws<InvalidOperationException>(() => new FocusSessionService(petStore,petClock,_=>0).Start(5),
        "Focus cannot start during active hatch customization");
    petStore.Update(p=>p with { Wallet = p.Wallet with { Essence = 99 }});
    var unfunded = reopenPet.Confirm(draftId);
    Check(unfunded.Pet == null && unfunded.Profile.HatchDraft?.Id == draftId && unfunded.Profile.Wallet.Eggs == 1,
        "Confirmation rechecks balance, keeps draft on insufficient funds");
    petStore.Update(p=>p with { Wallet = p.Wallet with { Essence = 100 }});
    var hatches = new HatchResult[2];
    Parallel.Invoke(() => hatches[0] = reopenPet.Confirm(draftId), () => hatches[1] = petService.Confirm(draftId));
    var hatched = hatches[0].Pet!;
    var afterHatch = petStore.LoadOrCreate(now);
    Check(hatches[1].Pet?.Id == hatched.Id && afterHatch.Pets.Length == 2 && afterHatch.Wallet == new Wallet(17,0,0),
        "Concurrent final confirms charge exactly 1 egg and 100 essence once");
    Check(hatched.Name == "Mallow" && hatched.Species == "Pet" && hatched.Rarity == "Common" &&
        hatched.LookKey == "mint_star" && hatched.Mood == 100 && hatched.Energy == 100 && hatched.Level == 1 &&
        afterHatch.SelectedPetId == starter, "Hatched pet gets fixed base look and does not replace selected companion");
    Check(afterHatch.HatchDraft == null && afterHatch.LastHatchedPetId == hatched.Id,"Success persisted separately for acknowledgement");
    Check(reopenPet.AcknowledgeHatch(hatched.Id).LastHatchedPetId == null, "Success acknowledgement durable");
    Check(reopenPet.Confirm(draftId).Pet?.Id == hatched.Id && petStore.LoadOrCreate(now).Wallet.Essence == 0,
        "Duplicate confirmation after acknowledgement does not charge/create");
    Throws<ArgumentException>(() => petService.Select(Guid.NewGuid()),"Invalid selection rejected");
    Check(petStore.LoadOrCreate(now).SelectedPetId == starter, "Invalid selection leaves existing companion");
    Check(petService.Select(hatched.Id).SelectedPetId == hatched.Id, "Selected companion persisted");
    var play = petService.Interact(hatched.Id, PetAction.Play);
    Check(play.Result == InteractionResult.Updated && play.Profile.Pets.Single(x=>x.Id==hatched.Id).Energy == 95,
        "Play consumes five energy and clamps mood");
    Check(petService.Interact(hatched.Id, PetAction.Rest).Result == InteractionResult.Cooldown,
        "Immediate rest rejected by cooldown");
    petClock.Advance(TimeSpan.FromSeconds(10));
    Check(reopenPet.Interact(hatched.Id,PetAction.Rest).Profile.Pets.Single(x=>x.Id==hatched.Id).Energy == 100,
        "Rest after exact cooldown clamps to 100");
    petStore.Update(p=>p with { Pets=p.Pets.Select(x=>x.Id==hatched.Id?x with {Mood=40,Energy=4,LastInteraction=null}:x).ToArray() });
    Check(petService.Interact(hatched.Id,PetAction.Play).Result == InteractionResult.LowEnergy,
        "Play below five energy rejected");
    var petted = petService.Interact(hatched.Id,PetAction.Pet);
    Check(petted.Result == InteractionResult.Updated && petted.Profile.Pets.Single(x=>x.Id==hatched.Id).Mood == 45
        && petted.Profile.Wallet == new Wallet(17,0,0), "Pet raises mood by five with no currency/XP");
    Check(petService.Interact(Guid.NewGuid(),PetAction.Play).Result == InteractionResult.NotFound, "Missing pet does not mutate collection");
    var petFocus = new FocusSessionService(petStore,petClock,_=>0,TimeZoneInfo.Utc);
    petFocus.Open(); var petRun = petFocus.Start(5, "Pet focus");
    Check(petRun.Running?.Visual?.PetId == hatched.Id && petRun.Running.Visual.LookKey == "mint_star", "Session snapshots selected pet");
    petClock.Advance(TimeSpan.FromMinutes(5));
    var petPending = petFocus.Tick().Pending!;
    var petClaim = petFocus.Claim(petPending.Id);
    Check(petClaim.Profile.Pets.Single(x=>x.Id==hatched.Id).Experience==5 &&
        petClaim.Profile.Pets.Single(x=>x.Id==starter).Experience==0,"Focus reward XP goes only to selected pet");
    // Stage 4: isolated shop save with two pets and stable request IDs.
    var shopPath=Path.Combine(dir,"shop.json");
    var shopStore=new ProfileStore(shopPath);
    var shopProfile=shopStore.LoadOrCreate(now);
    var first=shopProfile.SelectedPetId!.Value;
    var secondPet=shopProfile.Pets[0] with {Id=Guid.NewGuid(),Name="Second"};
    shopStore.Update(p=>p with {Pets=[..p.Pets,secondPet],Wallet=new Wallet(1000,200,0)});
    var shop=new ShopService(shopStore,petClock);
    Check(ShopCatalog.Products.Count==42&&ShopCatalog.Filter(ShopCategory.All).Count()==39,"Catalog has 39 visible and 3 hidden legacy products");
    Check(ShopCatalog.Filter(ShopCategory.PetLooks).Count()==7&&ShopCatalog.Filter(ShopCategory.Expressions).Count()==8&&
        ShopCatalog.Filter(ShopCategory.Accessories).Count()==10&&ShopCatalog.Filter(ShopCategory.Backgrounds).Count()==14,"Exact category item counts");
    Check(ShopCatalog.Filter(ShopCategory.PetLooks).All(x=>x.Price==67)&&ShopCatalog.Filter(ShopCategory.All).Where(x=>x.Kind!=ProductKind.Look).All(x=>x.Price==50),"Exact original category prices");
    Check(shop.Purchase("egg",1,"egg").Status==PurchaseStatus.InvalidProduct&&shop.Purchase("missing",1,"bad").Status==PurchaseStatus.InvalidProduct,"Eggs and unknown products not sold");
    Check(shop.Purchase("look_mint_star",0,"x").Status==PurchaseStatus.InvalidRequest&&shop.Purchase("look_mint_star",2,"x").Status==PurchaseStatus.InvalidRequest&&shop.Purchase("look_mint_star",1," ").Status==PurchaseStatus.InvalidRequest,"Reject invalid count or request ID");
    var lookPurchase=shop.Purchase("look_mint_star",1,"look");
    Check(lookPurchase.Status==PurchaseStatus.Purchased&&lookPurchase.Profile.Wallet.Coins==933&&PetLooks.CanChoose(lookPurchase.Profile,"mint_star"),"Look purchase unlocks hatching but costs 67");
    Check(lookPurchase.Profile.Pets.All(x=>x.LookKey=="classic_cat"),"Purchase does not change base appearance");
    Check(new ShopService(new ProfileStore(shopPath)).Purchase("look_mint_star",1,"look").Profile.Wallet.Coins==933,"Same receipt after reload does not charge");
    Check(shop.Purchase("look_mint_star",1,"again").Status==PurchaseStatus.AlreadyOwned&&shop.Purchase("look_cloud_wings",1,"look").Status==PurchaseStatus.InvalidRequest,"Duplicate ownership and mismatched receipt rejected");
    var expressionBuy=shop.Purchase("expression_a_curious",3,"exp");
    Check(expressionBuy.Status==PurchaseStatus.Purchased&&expressionBuy.Profile.Wallet.Coins==783&&ShopCatalog.Stock(expressionBuy.Profile,"a_curious")==3,"Expression quantity purchase grants exact stock");
    Check(shop.Purchase("expression_a_curious",2,"exp").Status==PurchaseStatus.InvalidRequest,"Same request with different quantity rejected");
    var repeat=shop.Purchase("expression_a_curious",1,"exp2");
    Check(ShopCatalog.Stock(repeat.Profile,"a_curious")==4&&repeat.Profile.Wallet.Coins==733,"Repeat purchase increments stock");
    Check(shop.Teach(Guid.NewGuid(),"a_curious").Status==TeachStatus.InvalidExpression&&shop.Teach(first,"neutral").Status==TeachStatus.InvalidExpression,"Unknown pet/built-in expression cannot consume stock");
    var taught=shop.Teach(first,"a_curious");
    Check(taught.Status==TeachStatus.Learned&&ShopCatalog.Stock(taught.Profile,"a_curious")==3&&taught.Profile.Pets.Single(x=>x.Id==first).EnabledExpressions!.Contains("a_curious"),"Teach consumes one and enables for that pet");
    Check(shop.Teach(first,"a_curious").Status==TeachStatus.AlreadyLearned&&shopStore.LoadOrCreate(now).ExpressionStock["a_curious"]==3,"Duplicate learning no consumption");
    Check(shop.Teach(secondPet.Id,"a_curious").Status==TeachStatus.Learned&&shopStore.LoadOrCreate(now).ExpressionStock["a_curious"]==2,"Second pet independently learns same expression");
    Check(shop.Enable(first,"a_curious",false).Success&&!shopStore.LoadOrCreate(now).Pets.Single(x=>x.Id==first).EnabledExpressions!.Contains("a_curious")&&shopStore.LoadOrCreate(now).Pets.Single(x=>x.Id==secondPet.Id).EnabledExpressions!.Contains("a_curious"),"Expression enable flag independent between pets");
    Check(!shop.Enable(first,"h_pout",true).Success&&shop.Teach(first,"h_pout").Status==TeachStatus.NoStock,"Unlearned expression cannot enable, missing stock cannot teach");
    Check(!shop.Equip(first,"wings").Success,"Cannot equip unowned accessory");
    shop.Purchase("accessory_wings",1,"wings");shop.Purchase("accessory_flower",1,"flower");
    Check(shop.Equip(first,"wings").Success&&shop.Equip(secondPet.Id,"wings").Success,"Global accessory usable independently on both pets");
    var replaced=shop.Equip(first,"flower").Profile;
    Check(replaced.Pets.Single(x=>x.Id==first).AccessoryKey=="flower"&&replaced.Pets.Single(x=>x.Id==secondPet.Id).AccessoryKey=="wings","One accessory slot replaces without affecting other pet");
    Check(shop.Unequip(first).Profile.Pets.Single(x=>x.Id==first).AccessoryKey==null&&shopStore.LoadOrCreate(now).Pets.Single(x=>x.Id==secondPet.Id).AccessoryKey=="wings","Unequip independent");
    Check(!shop.Background(first,"bg_1").Success&&!shop.Background(Guid.NewGuid(),"plain").Success,"Background rejects unowned or nonexistent pet");
    shop.Purchase("background_bg_1",1,"bg1");shop.Purchase("background_bg_2",1,"bg2");
    shop.Background(first,"bg_1");shop.Background(secondPet.Id,"bg_1");shop.Background(first,"bg_2");
    Check(shopStore.LoadOrCreate(now).Pets.Single(x=>x.Id==first).BackgroundKey=="bg_2"&&shopStore.LoadOrCreate(now).Pets.Single(x=>x.Id==secondPet.Id).BackgroundKey=="bg_1","Backgrounds are globally owned but individually equipped");
    Check(shop.Background(first,"plain").Success&&shopStore.LoadOrCreate(now).Pets.Single(x=>x.Id==first).BackgroundKey=="plain","Default background free");
    var legacy=shop.Purchase("collar",1,"collar");Check(legacy.Status==PurchaseStatus.Purchased&&shop.Equip(first,"collar").Success,"Hidden legacy collar retains domain API");
    Check(shop.Purchase("shirt",1,"shirt").Status==PurchaseStatus.Purchased&&shop.Equip(first,"shirt").Profile.Pets.Single(x=>x.Id==first).LegacyEquipment!["clothing"]=="shirt","Hidden clothing slot preserved");
    Check(shop.Unequip(first,"clothing").Profile.Pets.Single(x=>x.Id==first).LegacyEquipment!.Count==0,"Legacy clothing unequip");
    shopStore.Update(p=>p with {Wallet=p.Wallet with {Coins=50}});
    var race=new PurchaseResult[2];
    Parallel.Invoke(()=>race[0]=shop.Purchase("accessory_eyes",1,"r1"),()=>race[1]=shop.Purchase("accessory_eyes",1,"r2"));
    Check(race.Count(x=>x.Status==PurchaseStatus.Purchased)==1&&race.Count(x=>x.Status==PurchaseStatus.AlreadyOwned)==1&&shopStore.LoadOrCreate(now).Wallet.Coins==0,"Concurrent purchase grants ownership and deducts once");
    Check(shop.Purchase("expression_h_pout",1,"poor").Status==PurchaseStatus.InsufficientResources,"Insufficient balance rejected");
    shopStore.Update(p=>p with {Wallet=p.Wallet with {Coins=int.MaxValue},ExpressionStock=new Dictionary<string,int>(p.ExpressionStock){{"h_pout",int.MaxValue}}});
    Check(shop.Purchase("expression_h_pout",1,"full").Status==PurchaseStatus.InvalidRequest&&ShopCatalog.MaxQuantity(shopStore.LoadOrCreate(now),ShopCatalog.Find("expression_h_pout")!)==0,"Expression inventory overflow rejected");
    Check(shop.Purchase("expression_b_surprised",int.MaxValue,"huge").Status==PurchaseStatus.InsufficientResources,"Overflow-safe price multiplication");
    Check(PetExpressions.ForState(75,21)==PetExpressions.Happy&&PetExpressions.ForState(100,20)==PetExpressions.Tired&&PetExpressions.ForState(74,21)==PetExpressions.Neutral,"Expression base mood / energy thresholds");
    Check(PetExpressions.Choose(PetExpressions.Neutral,["a_curious"],ExpressionContext.Ambient,_=>0).Key=="a_curious"&&
        PetExpressions.Choose(PetExpressions.Happy,["b_surprised"],ExpressionContext.Pet,_=>1)==PetExpressions.Happy,"Context filtering and neutral choice");
    Check(PetExpressions.Choose(PetExpressions.Excited,["b_surprised"],ExpressionContext.Play,n=>n==2?1:0).Key=="b_surprised"&&
        PetExpressions.Choose(PetExpressions.Excited,["b_surprised"],ExpressionContext.Play,_=>0)==PetExpressions.Excited,"50-percent nonneutral learned override");
    Check(PetExpressions.ShouldShowTap(.199)&&!PetExpressions.ShouldShowTap(.20),"Tap bubble probability boundary");
    var bubbles=new PetBubblePolicy();Check(!bubbles.CanShowAmbient(PetExpressions.Neutral,0)&&bubbles.CanShowAmbient(PetExpressions.Happy,0),"Neutral bubble suppressed");
    bubbles.RecordAmbientBubble(0);Check(!bubbles.CanShowAmbient(PetExpressions.Happy,44999)&&bubbles.CanShowAmbient(PetExpressions.Happy,45000),"Ambient cooldown boundary");
    bubbles.RecordAmbientBubble(45000);bubbles.RecordAmbientBubble(90000);
    Check(!bubbles.CanShowAmbient(PetExpressions.Happy,299999)&&bubbles.CanShowAmbient(PetExpressions.Happy,300000),"Three per five minute window boundary");
    // Stage 5 settings and reward visual plan. Reset is tested on the separate shop fixture only.
    var settings=new SettingsService(shopStore,petClock);
    Check(settings.SetDailyGoal(15).Settings.DailyGoalMinutes==15&&settings.SetDailyGoal(240).Settings.DailyGoalMinutes==240,"Save both valid goal boundaries");
    Check(settings.SetDailyGoal(0).Settings.DailyGoalMinutes==15&&settings.SetDailyGoal(999).Settings.DailyGoalMinutes==240,
        "Original store clamps direct goal values");
    Check(new ProfileStore(shopPath).LoadOrCreate(now).Settings.DailyGoalMinutes==240,"Goal remains after reopen");
#if DEBUG
    var debugBefore=shopStore.LoadOrCreate(now);
    var debug=settings.AddDebugResources(10,-100,3);
    Check(debug.Wallet.Coins==int.MaxValue&&debug.Wallet.Essence==debugBefore.Wallet.Essence&&debug.Wallet.Eggs==debugBefore.Wallet.Eggs+3,
        "Debug grants clamp overflow and ignore negative amounts");
#endif
    var reset= settings.Reset();
    Check(reset.Pets.Length==1&&reset.Pets[0].Name=="Toast"&&reset.SelectedPetId!=first&&reset.Wallet==new Wallet(),"Reset creates fresh starter and empty wallet");
    Check(reset.PurchaseReceipts.Length==0&&reset.OwnedAccessoryKeys.Length==0&&reset.OwnedBackgroundKeys.Length==0&&reset.OwnedLookKeys.Length==0&&reset.ExpressionStock.Count==0&&reset.Sessions.Length==0&&reset.Settings.DailyGoalMinutes==60,"Reset clears ownership, inventory, history, settings");
    var resetReopen=new ProfileStore(shopPath).LoadOrCreate(now);
    Check(resetReopen.SelectedPetId==reset.SelectedPetId&&resetReopen.Wallet==new Wallet(),"Reset persists across reopen");
    var pr=RewardParticlePlan.Create(new Reward(240,100,5,true));
    Check(pr.Count==31&&pr.Count(x=>x.Kind==ParticleKind.Coin)==24&&pr.Count(x=>x.Kind==ParticleKind.Essence)==5&&
        pr.Single(x=>x.Kind==ParticleKind.XP).Intensity==1f&&pr.Count(x=>x.Kind==ParticleKind.Egg)==1,"Reward particles respect count, cap and intensity");
    Check(RewardParticlePlan.Create(new Reward()).Count==0&&Math.Abs(RewardParticlePlan.Create(new Reward(120)).Single().Intensity-.8f)<.0001f,"No empty-reward particles and XP intensity curve");
    var lifecycleClock = new FakeClock(now);
    var lifecycle = Make("lifecycle", lifecycleClock);
    lifecycle.Open(); lifecycle.Start(5);
    lifecycleClock.Advance(TimeSpan.FromMinutes(2));
    lifecycleClock.MoveWall(TimeSpan.FromHours(1));
    var checkpoint = lifecycle.EnterBackground();
    Check(checkpoint.RemainingMilliseconds == 180_000 &&
        checkpoint.Profile.ActiveSession!.DeadlineUtc == lifecycleClock.GetUtcNow().AddMinutes(3),
        "Lifecycle checkpoint rebases from monotonic live time, even after wall change");
    lifecycleClock.MoveWall(TimeSpan.FromMinutes(1));
    Check(lifecycle.EnterBackground().RemainingMilliseconds == 120_000,"Repeated pause does not extend deadline");
    lifecycleClock.MoveWall(TimeSpan.FromMinutes(2));
    var sleepFinish=lifecycle.ResumeFromBackground();
    Check(sleepFinish.Pending?.Reward.Xp==5 && sleepFinish.Running==null,"Sleep expiry uses saved UTC even when monotonic clock stopped");
    var samePending=lifecycle.ResumeFromBackground();
    Check(samePending.Pending?.Id==sleepFinish.Pending?.Id&&samePending.Pending?.Reward==sleepFinish.Pending?.Reward,"Duplicate resume cannot reroll");
    lifecycle.Claim(sleepFinish.Pending!.Id);
    lifecycle.Start(5); lifecycleClock.Advance(TimeSpan.FromMinutes(1)); lifecycle.Pause();
    lifecycle.EnterBackground(); lifecycleClock.MoveWall(TimeSpan.FromHours(3));
    Check(lifecycle.ResumeFromBackground().RemainingMilliseconds==240_000,"User pause survives sleep");
    lifecycle.Resume(); lifecycleClock.Advance(TimeSpan.FromMinutes(1)); lifecycleClock.MoveWall(TimeSpan.FromHours(-1));
    var exit=lifecycle.CheckpointForExit();
    var later=new FocusSessionService(new ProfileStore(Path.Combine(dir,"lifecycle.json")),lifecycleClock,_=>0,TimeZoneInfo.Utc);
    Check(later.Open().RemainingMilliseconds==180_000&&exit.RemainingMilliseconds==180_000,"Graceful exit preserves countdown through wall correction");
    var desktopClock = new FakeClock(now);
    var desktopService = new FocusSessionService(new ProfileStore(Path.Combine(dir,"desktop-boot-clock.json")),
        desktopClock,_=>0,TimeZoneInfo.Utc,monotonicIncludesSleep:true);
    desktopService.Open();desktopService.Start(5);
    desktopClock.Advance(TimeSpan.FromMinutes(1));
    desktopService.EnterBackground();
    desktopClock.Advance(TimeSpan.FromMinutes(1));desktopClock.MoveWall(TimeSpan.FromHours(4));
    var desktopResumed=desktopService.ResumeFromBackground();
    Check(desktopResumed.RemainingMilliseconds==180_000&&desktopResumed.Profile.ActiveSession!.DeadlineUtc==desktopClock.GetUtcNow().AddMinutes(3),
        "Suspend-inclusive monotonic clock ignores wall correction on resume");
    desktopClock.Advance(TimeSpan.FromMinutes(3));
    Check(desktopService.Tick().Pending?.Reward.Xp==5,"Suspend-inclusive clock completes even without resume event");
    // Simulated device boot identity and separate service instances. No Android device is implied.
    var bootPath=Path.Combine(dir,"android-boot.json");
    var bootClock=new FakeClock(now);
    bootClock.Advance(TimeSpan.FromHours(6));
    FocusSessionService Boot(FakeClock clock,string? identity)=>new(new ProfileStore(bootPath),clock,_=>0,
        TimeZoneInfo.Utc,monotonicIncludesSleep:true,bootIdentity:identity);
    var boot1=Boot(bootClock,"android:1");
    boot1.Open();
    var bootStarted=boot1.Start(5);
    Check(bootStarted.Profile.ActiveSession!.BootDeadlineMilliseconds==21_900_000,"Android start persists boot deadline");
    bootClock.Advance(TimeSpan.FromMinutes(2)); bootClock.MoveWall(TimeSpan.FromHours(9));
    var sameBoot=Boot(bootClock,"android:1");
    Check(sameBoot.Open().RemainingMilliseconds==180_000,"Same boot process restart ignores wall clock jump");
    var checkpointed=sameBoot.CheckpointForExit();
    Check(checkpointed.Profile.ActiveSession!.BootDeadlineMilliseconds==bootStarted.Profile.ActiveSession!.BootDeadlineMilliseconds,
        "Checkpoint cannot extend same-boot monotonic deadline");
    var afterRebootClock=new FakeClock(bootClock.GetUtcNow().AddMinutes(1));
    var reboot=Boot(afterRebootClock,"android:2");
    var afterReboot=reboot.Open();
    Check(afterReboot.RemainingMilliseconds==120_000&&afterReboot.Profile.ActiveSession!.BootIdentity=="android:2"&&
        afterReboot.Profile.ActiveSession.BootDeadlineMilliseconds==120_000,"Reboot uses UTC once and reanchors to new boot");
    afterRebootClock.Advance(TimeSpan.FromMinutes(1));afterRebootClock.MoveWall(TimeSpan.FromHours(-5));
    Check(Boot(afterRebootClock,"android:2").Open().RemainingMilliseconds==60_000,"New boot restart uses newly anchored monotonic deadline");
    var pauseBoot=Boot(afterRebootClock,"android:2"); pauseBoot.Open();
    var pausedBoot=pauseBoot.Pause();
    Check(pausedBoot.Profile.ActiveSession!.BootIdentity==null&&pausedBoot.Profile.ActiveSession.BootDeadlineMilliseconds==null,"User pause clears boot deadline");
    var pausedRebootClock=new FakeClock(afterRebootClock.GetUtcNow().AddHours(3));
    var pausedReboot=Boot(pausedRebootClock,"android:3");
    Check(pausedReboot.Open().RemainingMilliseconds==60_000,"Paused session survives reboot");
    pausedReboot.Resume(); pausedRebootClock.Advance(TimeSpan.FromMinutes(1));
    var done=Boot(pausedRebootClock,"android:3").Open();
    Check(done.Pending?.Reward.Xp==5&&done.Profile.Wallet.Experience==0,"Process restart at deadline completes without granting reward");
    var claimBoot=Boot(pausedRebootClock,"android:3");
    claimBoot.Claim(done.Pending!.Id);
    var duplicateBoot=Boot(pausedRebootClock,"android:3");
    Check(duplicateBoot.Claim(done.Pending.Id).Profile.Wallet.Experience==5,"Duplicate claim after reboot/restart grants exactly once");
    var noBootClock=new FakeClock(now);
    var old=Boot(noBootClock,null); old.Open(); old.Start(5);
    noBootClock.Advance(TimeSpan.FromMinutes(1));
    Check(Boot(noBootClock,null).Open().RemainingMilliseconds==240_000,"Unavailable boot identity preserves UTC recovery");
    var upgrade=Boot(noBootClock,"android:4").Open();
    Check(upgrade.RemainingMilliseconds==240_000&&upgrade.Profile.ActiveSession!.BootIdentity=="android:4","Legacy UTC profile gains boot deadline without changing remaining time");
    var expiredReboot=new FakeClock(noBootClock.GetUtcNow().AddMinutes(5));
    var expiredAfterReboot=Boot(expiredReboot,"android:5").Open();
    Check(expiredAfterReboot.Pending?.ActualMinutes==5&&expiredAfterReboot.Profile.ActiveSession==null,
        "Reboot after deadline completes through UTC, without old boot ticks");
    var rollbackPath=Path.Combine(dir,"android-rollback.json");
    var rollbackClock=new FakeClock(now);
    var rollbackSource=new FocusSessionService(new ProfileStore(rollbackPath),rollbackClock,_=>0,TimeZoneInfo.Utc,true,"android:1");
    rollbackSource.Open();rollbackSource.Start(5);rollbackClock.Advance(TimeSpan.FromMinutes(1));
    var rollbackReboot=new FakeClock(now.AddHours(-12));
    var bounded=new FocusSessionService(new ProfileStore(rollbackPath),rollbackReboot,_=>0,TimeZoneInfo.Utc,true,"android:2");
    Check(bounded.Open().RemainingMilliseconds==300_000,"Reboot with wall rollback cannot exceed original session duration");
    var reminderClock=new FakeClock(now);
    var reminderSvc=Make("reminder-projection",reminderClock);
    var initialReminder=reminderSvc.Open();
    Check(FocusReminderPlan.From(initialReminder)==null,"No reminder for idle profile");
    var startedReminder=reminderSvc.Start(5);
    var activePlan=FocusReminderPlan.From(startedReminder);
    Check(activePlan?.SessionId==startedReminder.Running!.Id&&activePlan.RemainingMilliseconds==300_000,"Reminder projects committed running session");
    reminderClock.Advance(TimeSpan.FromMinutes(1));
    Check(FocusReminderPlan.From(startedReminder,reminderSvc.Remaining(startedReminder.Profile.ActiveSession))?.RemainingMilliseconds==240_000,
        "Reminder refresh uses live remaining rather than cached view");
    Check(FocusReminderPlan.From(reminderSvc.Pause())==null,"Pause cancels reminder");
    var resumedReminder=reminderSvc.Resume();
    Check(FocusReminderPlan.From(resumedReminder)?.SessionId==activePlan!.SessionId&&
        FocusReminderPlan.From(resumedReminder)?.RemainingMilliseconds==240_000,"Resume uses same session with fresh remaining");
    Check(FocusReminderPlan.From(resumedReminder,0)==null&&FocusReminderPlan.From(resumedReminder,300_001)==null,"Expired or invalid duration cannot schedule");
    var earlyReminder=reminderSvc.End();
    Check(FocusReminderPlan.From(earlyReminder)==null&&earlyReminder.Profile.Wallet.Experience==0,"Early end cancels without granting rewards");
    var completionReminder=reminderSvc.Start(5);
    reminderClock.Advance(TimeSpan.FromMinutes(5));
    var completedReminder=reminderSvc.Tick();
    Check(completedReminder.Pending?.Id==completionReminder.Running!.Id&&FocusReminderPlan.From(completedReminder)==null&&
        completedReminder.Profile.Wallet.Experience==0,"Completion cancels reminder but leaves claim pending");
    var claimedReminder=reminderSvc.Claim(completedReminder.Pending!.Id);
    Check(FocusReminderPlan.From(claimedReminder)==null&&claimedReminder.Profile.Wallet.Experience==5,"Claim is independent of notification delivery or permission");
    Console.WriteLine($"Stage 8: {count} checks passed.");
}
finally
{
    Directory.Delete(dir, recursive: true);
}

sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _utc = start;
    private long _ticks;
    public override DateTimeOffset GetUtcNow() => _utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ticks;
    public void Advance(TimeSpan amount) { _utc += amount; _ticks += amount.Ticks; }
    public void MoveWall(TimeSpan amount) => _utc += amount;
}
