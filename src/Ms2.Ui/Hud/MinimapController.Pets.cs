using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>The pets' marks: one per pet proxy the server listed (packet ProxyGameObj, modes 9 to 11), a wild pet to tame among them.</summary>
public sealed partial class MinimapController
{
    /// <summary>A pet's proxy (CProxyGameObject, FUN_1416c21c0) as the minimap reads it.</summary>
    public sealed class Pet
    {
        /// <summary>The proxy's object id, m_proxies' key.</summary>
        public int ObjectId;
        /// <summary>The proxy's name, the entity's m_text: its tooltip.</summary>
        public string Name = "";
        public Func<Vec3> Position;
        /// <summary>The entity the movie made for it.</summary>
        public AsObject Clip { get; internal set; }
        internal bool Visible;
        internal Func<object[], object> UserFunction;
    }

    readonly List<Pet> pets = new();                     // m_proxies' pets, in the order they were added

    /// <summary>The pets the minimap holds.</summary>
    public IReadOnlyList<Pet> Pets => pets;

    /// <summary>vfunc_3 -> AddProxy (uiminimapentity.cpp:3572-3576) for a pet: nothing for one it holds; before the movie it is only kept and
    /// BuildEntities makes its entity.</summary>
    public void AddPet(Pet p)
    {
        if (p == null || FindPet(p.ObjectId) >= 0) return;
        pets.Add(p);
        if (Host?.Entity != null && fieldLoaded) CreatePet(p);
    }

    /// <summary>vfunc_4 -> RemoveProxy (uiminimapentity.cpp:3632): removeEntity(clip, ""), then the proxy leaves m_proxies.</summary>
    public void RemovePet(int objectId)
    {
        int i = FindPet(objectId);
        if (i < 0) return;
        var p = pets[i];
        pets.RemoveAt(i);
        if (p.Clip != null && Host?.Entity != null) Host.Invoke("removeEntity", p.Clip, "");
        p.Clip = null;
    }

    int FindPet(int objectId)
    {
        for (int i = 0; i < pets.Count; i++)
            if (pets[i].ObjectId == objectId) return i;
        return -1;
    }

    /// <summary>Whether the minimap's entity of the pet shows; null without the pet or before its entity is made.</summary>
    public bool? PetMarkShown(int objectId) => FindPet(objectId) is var i and >= 0 && pets[i].Clip is { } c ? ClipVisible(c) : null;

    /// <summary>AddProxy's pet half and UpdatePet @0x141a43ac0 (uiminimapentity.cpp:2413): taming_pet / alive / taming_pet, shown, no guide.
    /// UIMinimapEntityProxy::GetText (@0x141a33080, :716) answers the name.</summary>
    void CreatePet(Pet p)
    {
        var e = MinimapIcons.TamingPet;
        var pet = p;
        p.Visible = true;
        p.UserFunction ??= a => OnUserFunction(a, () => BuildTooltip(Host.Obj(), pet.Name));
        p.Clip = Create(e.Icon, e.Frame, e.Layer, p.Name ?? "", false, false, false, p.Position(), true, userFunction: p.UserFunction);
    }

    /// <summary>RefreshPet @0x141a422c0 (uiminimapentity.cpp:2260): UpdatePet makes it shown again, then a point that does not project
    /// hides it.</summary>
    void RefreshPet(Pet p)
    {
        p.Visible = ProjectClip(p.Position(), p.Clip);
        if (!p.Visible) Show(p.Clip, false);
    }
}
