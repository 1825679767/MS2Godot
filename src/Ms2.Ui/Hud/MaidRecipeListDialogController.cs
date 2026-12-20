using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMaidRecipeListDialog (ms2/client/ms2/uimaidrecipelistdialog.cpp; UI id 0x4ecb, "MaidRecipeListDialog"): the list of what a
/// maid makes. The shop's recipe button (UIShopDialog onClickRecipe, uishopdialog.cpp:1123-1146) sets the maid id and the
/// position (FUN_1412db660) and opens it, or refreshes an open one at the new position (FUN_1412db6c0). Each row is a recipe of
/// the maid's recipe group with the product's name and the affinity level it needs, and the product's item slot.
/// </summary>
public sealed class MaidRecipeListDialogController : UiController
{
    public const int UiId = 0x4ecb;

    public override string Movie => "uimaidrecipelistdialog";
    protected override bool TweenEnabled => true;   // UIMaidRecipeListDialog ctor: SetTweenEnabled(1) (uimaidrecipelistdialog.cpp:196)
    protected override string EntityMethod => "resetList";
    public override string TypeName => "MaidRecipeListDialog";

    /// <summary>m_178: the maid id (the recipe group and the desc row).</summary>
    public int MaidId { get; private set; }
    /// <summary>m_17c: where the dialog sits.</summary>
    public double X { get; private set; }
    public double Y { get; private set; }

    public Func<int, string> Common = MessageBoxData.Common;

    /// <summary>m_188: the item slot keys FillRecipeList made.</summary>
    readonly List<string> binds = new();

    /// <summary>FUN_1412db660 (@0x1412db660): the maid id and the position.</summary>
    public void SetBook(int maidId, double x, double y)
    {
        MaidId = maidId;
        X = x;
        Y = y;
    }

    /// <summary>FUN_1412db6c0 (@0x1412db6c0): the clip moved to the position, then FillRecipeList.</summary>
    public void Refresh()
    {
        if (Host?.Entity is { } e)
        {
            Host.Set(e, "x", X);
            Host.Set(e, "y", Y);
        }
        FillRecipeList();
    }

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>OnLoadComplete: UIDialog's, then FillRecipeList.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        FillRecipeList();
    }

    /// <summary>
    /// FillRecipeList (@0x1412dac40): needs the maid id, its recipe group and its desc. m_txtTitle gets 0x7c7 with the desc's
    /// specialty; m_scrollList is emptied and gets, for each group entry i with a recipe, {id i+1, itemName (the product's
    /// name), recipeID, require (0x7ab above MaidAffinityMax, else 0x7aa, with the level)}; the product (its rank, the count
    /// clamped) gets the slot "MaidRecipeListDialog.{i+1}" (index i, type 0x415, 0x800), which the row renderer binds. Then the
    /// list is validated with index 1 selected and "resetList" runs.
    /// </summary>
    void FillRecipeList()
    {
        if (Host?.Entity is not { } e || MaidId == 0 || Model?.Tables is not { } t) return;
        if (t.MaidRecipeGroup(MaidId) is not { } group) return;
        if (t.MaidDesc(MaidId) is not { } desc) return;
        // SetChildText(entity, "m_txtTitle"): the dialog's own title member (a deep search would find a row's field of the name)
        if (Host.Get(e, "m_txtTitle") is AsObject title) Host.Set(title, "text", F(0x7c7, desc.Specialty));
        if (Host.Child("m_scrollList") is AsObject list)
        {
            if (Host.Get(list, "dataProvider") is AsObject dp0) Host.Invoke(dp0, "cleanUp");
            for (int i = 0; i < group.Count; i++)
            {
                var r = group[i];
                if (t.MaidRecipe(r.RecipeId) is not { } recipe) continue;
                var row = Host.Obj(("id", i + 1), ("itemName", t.ItemName(recipe.ProductItemId) ?? ""), ("recipeID", r.RecipeId),
                    ("require", F(r.RequireLevel > t.MaidAffinityMax ? 0x7ab : 0x7aa, r.RequireLevel)));
                if (Host.Get(list, "dataProvider") is AsObject dp) Host.Invoke(dp, "push", row);
                var item = Item.Create(t.Items, recipe.ProductItemId, recipe.ProductRank);
                if (item == null) continue;
                item.SetCountClamped(recipe.ProductCount);
                string key = $"{TypeName}.{i + 1}";
                Model.ItemSlots[key] = new ItemInfoSlot(key, item, i, 0x415, 0x800);
                // the client then invokes "bind"(key, i + 1, icon) on the movie, which has no such method (its Invoke does
                // nothing); the row renderer binds its slot by slotBindName + "." + id, the key made here
                if (!binds.Contains(key)) binds.Add(key);
            }
            Host.Invoke(list, "invalidate");
            Host.Invoke(list, "validateNow");
            Host.Set(list, "selectedIndex", 1);
        }
        Host.Invoke(e, "resetList");
    }

    /// <summary>vfunc_43 (@0x1412db5c0): align 5 at the kept position.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 5, (int)X, (int)Y);
    }

    /// <summary>vfunc_28: OnClose closes. The movie's OnSelectedList is not answered by the client either.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("OnClose", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        return false;
    }

    /// <summary>vfunc_67: the maid id reset and the item slots destroyed, then UIDialog's close.</summary>
    public override void Close()
    {
        if (IsClosed) return;
        MaidId = 0;
        foreach (var b in binds) Model?.UnregisterItemSlot(b);
        binds.Clear();
        base.Close();
    }
}
