using System;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The house layout plan the player loaded from a file (our feature, <see cref="HouseBlueprintPlan"/>): one for the
/// session, kept across field changes and character switches (the house is the account's), drawn by the field's cube layer
/// (<see cref="FieldCubes"/>) while the player is in their own house. Set and cleared by the options' house layout buttons
/// (<see cref="Ui.HouseLayoutFiles"/>); the session's end (a logout, an account switch) clears it (Net.LiveSession).
/// </summary>
public static class HouseLayout
{
    public static HouseBlueprintPlan Plan { get; private set; }

    /// <summary>The plan was replaced or cleared.</summary>
    public static event Action PlanChanged;

    public static void Set(HouseBlueprintPlan plan)
    {
        if (ReferenceEquals(plan, Plan)) return;
        Plan?.Unbind();
        Plan = plan;
        PlanChanged?.Invoke();
    }

    public static void Clear() => Set(null);
}
