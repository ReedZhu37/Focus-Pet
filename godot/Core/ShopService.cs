namespace FocusPet.Core;

public enum PurchaseStatus { Purchased, AlreadyOwned, InsufficientResources, InvalidProduct, InvalidRequest, Busy }
public enum TeachStatus { Learned, AlreadyLearned, NoStock, InvalidExpression, Busy }
public record PurchaseResult(Profile Profile,PurchaseStatus Status);
public record TeachResult(Profile Profile,TeachStatus Status);
public record EquipResult(Profile Profile,bool Success);

/// <summary>Atomic purchases, global ownership, per-pet equipment and learned expressions.</summary>
public sealed class ShopService(ProfileStore store,TimeProvider? clock=null)
{
    private readonly TimeProvider _clock=clock??TimeProvider.System;
    private static bool Busy(Profile p)=>p.ActiveSession!=null||p.HatchDraft!=null||p.Sessions.Any(s=>s.Status==SessionStatus.Unclaimed);
    public PurchaseResult Purchase(string? productId,int count,string? requestId)
    {
        PurchaseStatus status=PurchaseStatus.InvalidRequest;
        var profile=store.Update(p=>
        {
            var item=ShopCatalog.Find(productId);
            if(item==null){status=PurchaseStatus.InvalidProduct;return p;}
            if(count<1||string.IsNullOrWhiteSpace(requestId))return p;
            var receipt=p.PurchaseReceipts.FirstOrDefault(x=>x.RequestId==requestId);
            if(receipt!=null)
            {
                status=receipt.ProductId==item.Id&&receipt.Quantity==count?PurchaseStatus.Purchased:PurchaseStatus.InvalidRequest;
                return p;
            }
            if(Busy(p)){status=PurchaseStatus.Busy;return p;}
            if(!item.Repeatable&&count!=1)return p;
            if(!item.Repeatable&&ShopCatalog.Owns(p,item)){status=PurchaseStatus.AlreadyOwned;return p;}
            if(item.Repeatable&&(long)ShopCatalog.Stock(p,item.Key)+count>int.MaxValue)return p;
            var price=(long)item.Price*count;
            if(p.Wallet.Coins<price){status=PurchaseStatus.InsufficientResources;return p;}
            var next=p with
            {
                Wallet=p.Wallet with {Coins=p.Wallet.Coins-(int)price},
                PurchaseReceipts=[..p.PurchaseReceipts,new PurchaseReceipt(requestId,item.Id,count,item.Price,_clock.GetUtcNow())]
            };
            status=PurchaseStatus.Purchased;
            return item.Kind switch
            {
                ProductKind.Look=>next with {OwnedLookKeys=[..p.OwnedLookKeys,item.Key]},
                ProductKind.Accessory or ProductKind.LegacyCosmetic=>next with {OwnedAccessoryKeys=[..p.OwnedAccessoryKeys,item.Key]},
                ProductKind.Background=>next with {OwnedBackgroundKeys=[..p.OwnedBackgroundKeys,item.Key]},
                ProductKind.Expression=>next with {ExpressionStock=new Dictionary<string,int>(p.ExpressionStock,StringComparer.Ordinal)
                    {[item.Key]=ShopCatalog.Stock(p,item.Key)+count}},
                _=>throw new InvalidOperationException("Unsupported product type.")
            };
        });
        return new(profile,status);
    }
    public TeachResult Teach(Guid petId,string key)
    {
        var status=TeachStatus.InvalidExpression;
        var profile=store.Update(p=>
        {
            if(Busy(p)){status=TeachStatus.Busy;return p;}
            var pet=p.Pets.FirstOrDefault(x=>x.Id==petId);
            if(pet==null||!PetExpressions.Learnable.Any(x=>x.Key==key))return p;
            var learned=pet.LearnedExpressions??[];
            if(learned.Contains(key)){status=TeachStatus.AlreadyLearned;return p;}
            int stock=ShopCatalog.Stock(p,key);
            if(stock<=0){status=TeachStatus.NoStock;return p;}
            status=TeachStatus.Learned;
            return Replace(p,pet with {LearnedExpressions=[..learned,key],EnabledExpressions=[..(pet.EnabledExpressions??[]),key]})
                with {ExpressionStock=new Dictionary<string,int>(p.ExpressionStock,StringComparer.Ordinal){[key]=stock-1}};
        });
        return new(profile,status);
    }
    public EquipResult Enable(Guid petId,string key,bool enable)=>ChangePet(petId,(p,pet)=>
    {
        if(!PetExpressions.Learnable.Any(x=>x.Key==key)||!(pet.LearnedExpressions??[]).Contains(key))return null;
        var keys=(pet.EnabledExpressions??[]).ToHashSet(StringComparer.Ordinal);
        if(enable)keys.Add(key);else keys.Remove(key);
        return pet with {EnabledExpressions=keys.ToArray()};
    });
    public EquipResult Background(Guid petId,string key)=>ChangePet(petId,(p,pet)=>
        ShopCatalog.Backgrounds.Any(x=>x.Key==key)&&(key=="plain"||p.OwnedBackgroundKeys.Contains(key))?pet with {BackgroundKey=key}:null);
    public EquipResult Equip(Guid petId,string key)=>ChangePet(petId,(p,pet)=>
    {
        if(!p.OwnedAccessoryKeys.Contains(key))return null;
        var product=ShopCatalog.Products.FirstOrDefault(x=>x.Key==key&&x.Kind is ProductKind.Accessory or ProductKind.LegacyCosmetic);
        if(product==null)return null;
        if(product.Slot=="accessory")return pet with {AccessoryKey=key};
        return pet with {LegacyEquipment=new Dictionary<string,string>(pet.LegacyEquipment??new(),StringComparer.Ordinal){[product.Slot!]=key}};
    });
    public EquipResult Unequip(Guid petId,string slot="accessory")=>ChangePet(petId,(p,pet)=>
    {
        if(slot=="accessory")return pet with {AccessoryKey=null};
        if(slot is not ("clothing" or "decoration"))return null;
        var items=new Dictionary<string,string>(pet.LegacyEquipment??new(),StringComparer.Ordinal);
        items.Remove(slot);
        return pet with {LegacyEquipment=items};
    });
    private EquipResult ChangePet(Guid id,Func<Profile,Pet,Pet?> change)
    {
        bool success=false;
        var profile=store.Update(p=>
        {
            if(Busy(p))return p;
            var pet=p.Pets.FirstOrDefault(x=>x.Id==id);
            if(pet==null)return p;
            var next=change(p,pet);
            if(next==null)return p;
            success=true;return Replace(p,next);
        });
        return new(profile,success);
    }
    private static Profile Replace(Profile p,Pet pet)=>p with {Pets=p.Pets.Select(x=>x.Id==pet.Id?pet:x).ToArray()};
}
