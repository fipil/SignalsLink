using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Hadraba's diary: the one place the modulator casting is written down. A vanilla book that reads its pages from
/// language keys (the item type's <c>textCodes</c>), so every language gets its own copy; signed, so it is read
/// only and can be transcribed like any signed book. Sold rarely by the treasure hunter, found now and then in ruins.
/// </summary>
public class ItemHadrabaDiary : ItemBook
{
    private const string NameKey = "signalslink:item-hadrabadiary";
    private const string AuthorKey = "signalslink:hadrabadiary-author";

    /// <summary>The pages and the signature go onto the stack the first time it is opened; the item type holds the keys.</summary>
    private void Prepare(ItemStack stack)
    {
        if (stack == null || stack.Attributes.HasAttribute("textCodes")) return;
        string[] codes = Attributes?["textCodes"]?.AsArray<string>() ?? new string[0];
        stack.Attributes["textCodes"] = new StringArrayAttribute(codes);
        stack.Attributes.SetString("signedby", Lang.Get(AuthorKey));
        stack.Attributes.SetString("title", Lang.Get(NameKey));
    }

    public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
    {
        Prepare(slot?.Itemstack);
        base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
    }

    public override string GetHeldItemName(ItemStack itemStack) => Lang.Get(NameKey);

    public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
    {
        base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
        // an unopened copy has no signature yet; say the same thing the opened one will
        if (inSlot?.Itemstack != null && !inSlot.Itemstack.Attributes.HasAttribute("signedby"))
            dsc.AppendLine(Lang.Get("Written by {0}", Lang.Get(AuthorKey)));
    }
}
