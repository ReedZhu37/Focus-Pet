using Godot;
using FocusPet.Core;
using System;
using System.Linq;

namespace FocusPet.Presentation;

public partial class Main
{
    private ShopService _shopService = null!;
    private ShopCategory _category;
    private enum CustomizeSection { Accessories, Expressions, Backgrounds }
    private CustomizeSection _customizeSection;
    private PetScreen? _shopReturn;
    private ShopCategory? _shopReturnCategory;
    private string _shopFeedback = "", _customizeFeedback = "";
    private ConfirmationDialog? _purchaseDialog, _teachDialog;

    private void OpenShop(ShopCategory category, PetScreen? returnTo=null)
    {
        _category=category;_shopReturn=returnTo;_shopReturnCategory=returnTo.HasValue?category:null;_shopFeedback="";
        Render();_tabs.CurrentTab=2;
    }

    private static string CategoryLabel(ShopCategory category)=>category==ShopCategory.PetLooks?"Pet Looks":category.ToString();
    private void RenderShop()
    {
        Clear(_shop);
        Action(_shop,"BackShop","Back to collection",()=>{_shopReturn=null;_shopReturnCategory=null;_petScreen=PetScreen.List;Render();_tabs.CurrentTab=1;});
        if(_shopReturn.HasValue)
            Action(_shop,"BackShopReturn","Back to customization",ReturnFromShop);
        Say(_shop,"Shop",24);
        Say(_shop,$"Coins: {_view.Profile.Wallet.Coins}",20,"ShopBalance");
        var filter=new OptionButton{Name="ShopFilter"};
        foreach(var category in Enum.GetValues<ShopCategory>())filter.AddItem(CategoryLabel(category),(int)category);
        filter.Select((int)_category);
        _shop.AddChild(filter);
        filter.ItemSelected+=index=>Run(()=>{_category=(ShopCategory)filter.GetItemId((int)index);_shopFeedback="";RenderShop();});
        if(_shopFeedback.Length>0)Say(_shop,_shopFeedback,16,"ShopFeedback");
        var grid=new GridContainer{Columns=2,SizeFlagsHorizontal=SizeFlags.ExpandFill};
        grid.AddThemeConstantOverride("h_separation",8);grid.AddThemeConstantOverride("v_separation",8);_shop.AddChild(grid);
        foreach(var item in ShopCatalog.Filter(_category))
        {
            var panel=new PanelContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};
            grid.AddChild(panel);
            var card=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};panel.AddChild(card);
            var repeat=item.Repeatable;
            var owned=ShopCatalog.Owns(_view.Profile,item);
            var max=ShopCatalog.MaxQuantity(_view.Profile,item);
            var name=item.Kind==ProductKind.Expression?item.Key[..1].ToUpperInvariant()+" · "+item.Name+" expression":item.Name;
            if(!repeat)
            {
                var look=item.Kind==ProductKind.Look?item.Key:"classic_cat";
                var visual=new PetVisual(null,item.Name,"Pet",look,look,item.Kind==ProductKind.Accessory?item.Key:null,
                    item.Kind==ProductKind.Background?item.Key:"plain");
                Art(card,"ProductArt_"+item.Id,visual,backgroundOnly:item.Kind==ProductKind.Background,height:95);
            }
            Say(card,$"{name}  ·  {item.Price} Coins",16);
            if(repeat)
            {
                Say(card, PetExpressions.Learnable.Single(x=>x.Key==item.Key).Text+
                    $"  |  Stock: {ShopCatalog.Stock(_view.Profile,item.Key)}",16);
            }
            var buy=Action(card,"Buy_"+item.Id,owned?"Owned":max>0?"Buy":repeat&&_view.Profile.Wallet.Coins>=item.Price?"Inventory full":"Not enough Coins",
                ()=>ConfirmPurchase(item));
            buy.Disabled=max<=0;
        }
    }

    private void ReturnFromShop()
    {
        _petScreen=_shopReturn??PetScreen.List;
        _shopReturn=null;_shopReturnCategory=null;
        Render();_tabs.CurrentTab=1;
    }

    private void ConfirmPurchase(ShopProduct item)
    {
        int max=ShopCatalog.MaxQuantity(_view.Profile,item);
        if(max<=0)return;
        string requestId=Guid.NewGuid().ToString("N"); // generated once for this confirmation
        var dialog=new ConfirmationDialog{Name="PurchaseDialog",Title="Buy "+item.Name+"?",OkButtonText="Buy"};
        var box=new VBoxContainer{Name="PurchaseDetails"};
        var benefit=item.Kind switch
        {
            ProductKind.Look=>"This appearance will be available when hatching a pet.",
            ProductKind.Expression=>"Each item teaches one pet this expression.",
            _=>"Permanently unlock for your pets."
        };
        Say(box,benefit,16);
        SpinBox? quantity=null;
        if(item.Repeatable)
        {
            quantity=new SpinBox{Name="Quantity",MinValue=1,MaxValue=max,Step=1,Value=1,AllowGreater=false,AllowLesser=false};
            box.AddChild(quantity);
        }
        var total=Say(box,$"Total: {item.Price} Coins",20,"PurchaseTotal");
        if(quantity!=null)quantity.ValueChanged+=value=>total.Text=$"Total: {(long)item.Price*(long)value} Coins";
        dialog.AddChild(box);_purchaseDialog=dialog;AddChild(dialog);
        void Close(){if(dialog.GetParent()==this)RemoveChild(dialog);dialog.QueueFree();_purchaseDialog=null;}
        dialog.Canceled+=Close;
        dialog.Confirmed+=()=>Run(()=>
        {
            int count=quantity==null?1:(int)quantity.Value;
            var result=_shopService.Purchase(item.Id,count,requestId);Adopt(result.Profile);
            _shopFeedback=result.Status switch
            {
                PurchaseStatus.Purchased=>$"Purchased {item.Name} ×{count}.",
                PurchaseStatus.AlreadyOwned=>"You already own this item.",
                PurchaseStatus.InsufficientResources=>"Not enough resources.",
                _=>"Purchase could not be saved. Please try again."
            };
            Close();
            var purchasedCategory=item.Kind switch
            {
                ProductKind.Expression=>ShopCategory.Expressions,ProductKind.Accessory=>ShopCategory.Accessories,
                ProductKind.Background=>ShopCategory.Backgrounds,ProductKind.Look=>ShopCategory.PetLooks,_=>ShopCategory.All
            };
            if(result.Status==PurchaseStatus.Purchased&&_shopReturn.HasValue&&purchasedCategory==_shopReturnCategory)ReturnFromShop();
            else {Render();_tabs.CurrentTab=2;}
        });
        dialog.PopupCentered(new Vector2I(420,250));
    }

    private void RenderCustomize()
    {
        var pet=_view.Profile.Pets.FirstOrDefault(x=>x.Id==_detailId);
        if(pet==null){_petScreen=PetScreen.List;RenderPetList();return;}
        Action(_collection,"BackCustomize","Back to pet",()=>{_petScreen=PetScreen.Detail;Render();});
        Say(_collection,$"Customize {pet.Name}",24);
        Art(_collection,"CustomizeArt",Snapshot(pet),pet,height:170);
        Say(_collection,$"Base look: {pet.LookKey}  ·  Wearing: {pet.AccessoryKey??"None"}\nBackground: {pet.BackgroundKey}");
        var row=new HBoxContainer();_collection.AddChild(row);
        foreach(var section in Enum.GetValues<CustomizeSection>())
        {
            var button=Action(row,"Customize"+section,section.ToString(),()=>{_customizeSection=section;_customizeFeedback="";Render();});
            button.Disabled=_customizeSection==section;
        }
        if(_customizeFeedback.Length>0)Say(_collection,_customizeFeedback,16);
        switch(_customizeSection)
        {
            case CustomizeSection.Accessories:
                foreach(var item in ShopCatalog.Accessories.Where(x=>_view.Profile.OwnedAccessoryKeys.Contains(x.Key)))
                {
                    bool equipped=pet.AccessoryKey==item.Key;
                    Action(_collection,"Equip_"+item.Key,item.Name+(equipped?" · Unequip":" · Equip"),()=>
                    {
                        var result=equipped?_shopService.Unequip(pet.Id):_shopService.Equip(pet.Id,item.Key);
                        Adopt(result.Profile);_customizeFeedback=result.Success?"Saved.":"Not available.";Render();
                    });
                }
                Action(_collection,"AccessoriesShop","Accessories shop",()=>OpenShop(ShopCategory.Accessories,PetScreen.Customize));
                break;
            case CustomizeSection.Backgrounds:
                foreach(var item in ShopCatalog.Backgrounds.Where(x=>x.Key=="plain"||_view.Profile.OwnedBackgroundKeys.Contains(x.Key)))
                {
                    var b=Action(_collection,"Background_"+item.Key,item.Name+(pet.BackgroundKey==item.Key?" · Equipped":" · Use"),()=>
                    {
                        var result=_shopService.Background(pet.Id,item.Key);Adopt(result.Profile);_customizeFeedback=result.Success?"Saved.":"Not available.";Render();
                    });
                    b.Disabled=pet.BackgroundKey==item.Key;
                }
                Action(_collection,"BackgroundsShop","Backgrounds shop",()=>OpenShop(ShopCategory.Backgrounds,PetScreen.Customize));
                break;
            case CustomizeSection.Expressions:
                Action(_collection,"OpenExpressionInventory","Expression inventory",()=>{_petScreen=PetScreen.ExpressionInventory;Render();});
                foreach(var expr in PetExpressions.Learnable.Where(x=>(pet.LearnedExpressions??[]).Contains(x.Key)))
                {
                    var check=new CheckBox{Name="Use_"+expr.Key,Text=expr.Name+"  "+expr.Text,
                        ButtonPressed=(pet.EnabledExpressions??[]).Contains(expr.Key)};
                    check.Toggled+=enabled=>Run(()=>
                    {
                        var result=_shopService.Enable(pet.Id,expr.Key,enabled);Adopt(result.Profile);Render();
                    });
                    _collection.AddChild(check);
                }
                if((pet.LearnedExpressions??[]).Length==0)Say(_collection,"No learned expressions.");
                break;
        }
    }

    private void RenderExpressionInventory()
    {
        var pet=_view.Profile.Pets.FirstOrDefault(x=>x.Id==_detailId);
        if(pet==null){_petScreen=PetScreen.List;RenderPetList();return;}
        Action(_collection,"BackExpressions","Back to expressions",()=>{_petScreen=PetScreen.Customize;_customizeSection=CustomizeSection.Expressions;Render();});
        Say(_collection,$"Expression inventory · {pet.Name}",24);
        var available=PetExpressions.Learnable.Where(x=>ShopCatalog.Stock(_view.Profile,x.Key)>0).ToArray();
        if(available.Length==0)Say(_collection,"No expression items in inventory.");
        foreach(var expr in available)
        {
            var learned=(pet.LearnedExpressions??[]).Contains(expr.Key);
            Say(_collection,$"{expr.Name}  {expr.Text} · Stock: {ShopCatalog.Stock(_view.Profile,expr.Key)}");
            var button=Action(_collection,"Teach_"+expr.Key,learned?"Learned":"Teach",()=>ConfirmTeach(pet,expr));
            button.Disabled=learned;
        }
        if(_customizeFeedback.Length>0)Say(_collection,_customizeFeedback,16);
        Action(_collection,"ExpressionsShop","Expression shop",()=>OpenShop(ShopCategory.Expressions,PetScreen.ExpressionInventory));
    }

    private void ConfirmTeach(Pet pet,PetExpression expr)
    {
        var dialog=new ConfirmationDialog{Name="TeachDialog",Title=$"Teach {expr.Name} to {pet.Name}?",
            DialogText="Consumes one expression item and enables it for this pet.",OkButtonText="Teach"};
        _teachDialog=dialog;AddChild(dialog);
        void Close(){if(dialog.GetParent()==this)RemoveChild(dialog);dialog.QueueFree();_teachDialog=null;}
        dialog.Canceled+=Close;
        dialog.Confirmed+=()=>Run(()=>
        {
            var result=_shopService.Teach(pet.Id,expr.Key);Adopt(result.Profile);
            _customizeFeedback=result.Status switch{TeachStatus.Learned=>"Expression taught.",
            TeachStatus.AlreadyLearned=>"Already learned.",TeachStatus.NoStock=>"No stock.",_=>"Could not teach expression."};
            Close();Render();
        });
        dialog.PopupCentered(new Vector2I(420,180));
    }

    private void RunShopSmoke(ProfileStore store)
    {
        T Find<T>(Node root,string name) where T:Node=>root.FindChild(name,true,false) as T??throw new Exception("Missing Shop UI node "+name);
        void Press(Node root,string name)=>Find<Button>(root,name).EmitSignal(Button.SignalName.Pressed);
        void Check(bool c,string s){if(!c)throw new Exception("Shop UI: "+s);GD.Print("PASS SHOP UI: "+s);}
        Adopt(store.Update(p=>p with {Wallet=p.Wallet with {Coins=500}}));Render();
        _tabs.CurrentTab=1;_petScreen=PetScreen.List;Render();Press(_collection,"OpenShop");
        Check(_tabs.CurrentTab==2&&_shop.FindChild("Buy_collar",true,false)==null&&Find<Button>(_shop,"Buy_look_mint_star")!=null,"visible catalog excludes hidden legacy items");
        Press(_shop,"Buy_look_mint_star");_purchaseDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(_view.Profile.Wallet.Coins==433&&_view.Profile.OwnedLookKeys.Contains("mint_star")&&Find<Button>(_shop,"Buy_look_mint_star").Disabled,"buy look and disable duplicate");
        var filter=Find<OptionButton>(_shop,"ShopFilter");filter.Select((int)ShopCategory.Expressions);filter.EmitSignal(OptionButton.SignalName.ItemSelected,(long)ShopCategory.Expressions);
        Check(_shop.FindChild("Buy_look_mint_star",true,false)==null,"filter expression products");
        Press(_shop,"Buy_expression_a_curious");Find<SpinBox>(_purchaseDialog!,"Quantity").Value=2;
        _purchaseDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(ShopCatalog.Stock(_view.Profile,"a_curious")==2&&_view.Profile.Wallet.Coins==333,"quantity purchase correct cost");
        Press(_shop,"BackShop");var pet=_view.Profile.Pets.Last();Press(_collection,"Pet_"+pet.Id.ToString("N"));Press(_collection,"Customize");
        Press(_collection,"AccessoriesShop");Press(_shop,"Buy_accessory_wings");_purchaseDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(_tabs.CurrentTab==1&&Find<Button>(_collection,"Equip_wings")!=null,"buy accessory returns to wardrobe");
        Press(_collection,"Equip_wings");
        Check(_view.Profile.Pets.Single(x=>x.Id==pet.Id).AccessoryKey=="wings"&&_view.Profile.Pets.First().AccessoryKey==null,"accessory equips only current pet");
        Press(_collection,"CustomizeBackgrounds");Press(_collection,"BackgroundsShop");Press(_shop,"Buy_background_bg_1");_purchaseDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Press(_collection,"Background_bg_1");
        Check(_view.Profile.Pets.Single(x=>x.Id==pet.Id).BackgroundKey=="bg_1"&&_view.Profile.Pets.First().BackgroundKey=="plain","background equipped independently");
        Press(_collection,"CustomizeExpressions");Press(_collection,"OpenExpressionInventory");Press(_collection,"Teach_a_curious");_teachDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(ShopCatalog.Stock(_view.Profile,"a_curious")==1&&Find<Button>(_collection,"Teach_a_curious").Disabled,"teach consumes one and prevents duplicate");
        Press(_collection,"BackExpressions");var use=Find<CheckBox>(_collection,"Use_a_curious");Check(use.ButtonPressed,"learned expression enabled by default");
        use.SetPressedNoSignal(false);use.EmitSignal(CheckBox.SignalName.Toggled,false);
        Check(!(_view.Profile.Pets.Single(x=>x.Id==pet.Id).EnabledExpressions??[]).Contains("a_curious"),"disable expression persists");
    }
}
