namespace Ms2Godot.Net;

/// <summary>
/// A layer of the server's objects that keeps effects in the field's effect service (<see cref="World.RegionSkills"/>). A full
/// load frees the service with the field; a channel change that keeps the map does not, so the layer ends them before it goes.
/// </summary>
interface IKeepsFieldEffects
{
    /// <summary>Stops every effect the layer keeps in the field; called while the layer is still under the field.</summary>
    void EndFieldEffects();
}
