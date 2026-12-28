namespace FocusPet.Core;

public enum ProductKind { Look, Expression, Accessory, Background, LegacyCosmetic }
public enum ShopCategory { All, PetLooks, Expressions, Accessories, Backgrounds }
public record ShopProduct(string Id, string Key, string Name, ProductKind Kind, int Price, string? Slot = null)
{
    public bool Repeatable => Kind == ProductKind.Expression;
}
public record AccessoryDefinition(string Key, string Name, float CenterX, float CenterY, float WidthFraction,
    float ContentLeft, float ContentTop, float ContentRight, float ContentBottom, bool Behind = false);
public record BackgroundDefinition(string Key, string Name);

public static class ShopCatalog
{
    public static IReadOnlyList<AccessoryDefinition> Accessories { get; } = Array.AsReadOnly<AccessoryDefinition>([
        new("wings","Mint Star Wings",.50f,.76f,.84f,.014f,.313f,.984f,.723f),
        new("white_wing","Cloud Wing",.81f,.78f,.40f,.118f,.270f,.883f,.730f),
        new("waterdrop","Waterdrop",.90f,.30f,.18f,.348f,.129f,.630f,.888f),
        new("tooth","Pierced Tooth",.20f,.78f,.32f,.302f,.263f,.700f,.739f),
        new("tape","Polka-dot Tape",.50f,.56f,1f,.005f,.005f,.996f,.989f),
        new("rain","Rain Drops",.50f,.57f,.72f,.197f,.085f,.805f,.917f),
        new("flower","Flower",.25f,.78f,.44f,0,0,1,1),
        new("eyes","Googly Eyes",.50f,.34f,.74f,.064f,.322f,.951f,.681f),
        new("exploding","Color Burst",.50f,.80f,.72f,0,0,1,1),
        new("apple_star","Starry Apple",.78f,.78f,.30f,.201f,.256f,.762f,.709f)
    ]);
    public static IReadOnlyList<BackgroundDefinition> Backgrounds { get; } = Array.AsReadOnly<BackgroundDefinition>([
        new("plain","Plain"), new("bg_1","Dotted Wings"), new("bg_2","Cloud Wings"), new("bg_3","Starburst"),
        new("bg_4","Olive Stars"), new("bg_5","Blue Dots"), new("bg_6","Silver Stars"), new("bg_7","Lavender Burst"),
        new("bg_8","Prism Waves"), new("bg_9","Cloud Glow"), new("bg_10","Aqua Burst"), new("bg_11","Icy Abstract"),
        new("bg_12","Starlight Spiral"), new("bg_13","Blue Flow"), new("bg_14","Aqua Splash")
    ]);
    public static IReadOnlyList<ShopProduct> Products { get; } = Array.AsReadOnly<ShopProduct>([
        // Legacy seed entries are available to the domain API but intentionally absent from every visible shop filter.
        new("collar","collar","Simple collar",ProductKind.LegacyCosmetic,25,"accessory"),
        new("shirt","shirt","Simple shirt",ProductKind.LegacyCosmetic,50,"clothing"),
        new("decoration","decoration","Simple decoration",ProductKind.LegacyCosmetic,75,"decoration"),
        .. PetLooks.All.Where(x=>!x.Free).Select(x=>new ShopProduct("look_"+x.Key,x.Key,x.Name,ProductKind.Look,67)),
        .. PetExpressions.Learnable.Select(x=>new ShopProduct("expression_"+x.Key,x.Key,x.Name,ProductKind.Expression,50)),
        .. Accessories.Select(x=>new ShopProduct("accessory_"+x.Key,x.Key,x.Name,ProductKind.Accessory,50,"accessory")),
        .. Backgrounds.Where(x=>x.Key!="plain").Select(x=>new ShopProduct("background_"+x.Key,x.Key,x.Name,ProductKind.Background,50,"background"))
    ]);
    public static ShopProduct? Find(string? id) => Products.FirstOrDefault(x=>x.Id==id);
    public static IEnumerable<ShopProduct> Filter(ShopCategory category) => Products.Where(x=>category switch
    {
        ShopCategory.All => x.Kind!=ProductKind.LegacyCosmetic,
        ShopCategory.PetLooks => x.Kind==ProductKind.Look,
        ShopCategory.Expressions => x.Kind==ProductKind.Expression,
        ShopCategory.Accessories => x.Kind==ProductKind.Accessory,
        ShopCategory.Backgrounds => x.Kind==ProductKind.Background,
        _ => false
    });
    public static bool Owns(Profile p, ShopProduct product) => product.Kind switch
    {
        ProductKind.Look => p.OwnedLookKeys.Contains(product.Key),
        ProductKind.Accessory or ProductKind.LegacyCosmetic => p.OwnedAccessoryKeys.Contains(product.Key),
        ProductKind.Background => p.OwnedBackgroundKeys.Contains(product.Key),
        _ => false
    };
    public static int Stock(Profile p, string key) => PetExpressions.Learnable.Any(x=>x.Key==key)
        ? p.ExpressionStock.GetValueOrDefault(key) : 0;
    public static int MaxQuantity(Profile p, ShopProduct product) => product.Repeatable
        ? Math.Min(p.Wallet.Coins/product.Price,int.MaxValue-Stock(p,product.Key))
        : Owns(p,product)||p.Wallet.Coins<product.Price?0:1;
}
