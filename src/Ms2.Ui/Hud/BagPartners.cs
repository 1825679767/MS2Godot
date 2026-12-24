using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// Port extension, not in the client: the windows that take items from the open bag. On a phone the bag stands beside them, so
/// it opens in the desktop's form while one of them is open; its phone layout covers the whole screen.
/// </summary>
public static class BagPartners
{
    static readonly HashSet<Type> Kinds = new()
    {
        typeof(ShopController), typeof(StoreDialogController), typeof(ObjectStoreDialogController), typeof(TradeDialogController),
        typeof(BlackMarketDialogController), typeof(FittingDollDialogController), typeof(PlayInstrumentDialogController),
        typeof(PetSystemDialogController), typeof(ItemBreakDialogController), typeof(ItemLockDialogController),
        typeof(ItemAutoUseOptionController), typeof(ItemMergeRevertDialogController), typeof(ItemExtractionScrollDialogController),
        typeof(ItemExchangeScrollDialogController), typeof(ItemPetTrainingDialogController), typeof(ItemRemakeScrollDialogController),
        typeof(ItemRepackingScrollDialogController), typeof(ItemSocketScrollDialogController), typeof(EnchantScrollDialogController),
        typeof(PetExtractionScrollDialogController), typeof(MapleSurvivalPassDialogController),
    };

    public static bool Has(Type controller) => controller != null && Kinds.Contains(controller);
}
