namespace Ms2.Ui;

public sealed partial class GameTables
{
    Ms2.Ui.Skills.CostumeSetTable costumeSets;

    /// <summary>CostumeSetTable (Table/CostumeSet.xml, unit_140535bc0_costumesettable.cpp:169), read on first use.</summary>
    public Ms2.Ui.Skills.CostumeSetTable CostumeSets => Once(ref costumeSets, () => packs == null
        ? Ms2.Ui.Skills.CostumeSetTable.Empty
        : Ms2.Ui.Skills.CostumeSetTable.Load(packs, FeatureElements.Constants(packs)));
}
