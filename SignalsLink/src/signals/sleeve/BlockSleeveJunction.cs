using SignalsLink.src.signals.link;

namespace SignalsLink.src.signals.sleeve
{
    /// <summary>Sorting Junction for sleeves: a stop on a sorting bus, mounted on a container.</summary>
    public class BlockSleeveJunction : BlockLinkJunctionBase
    {
        public override byte AcceptedLinkKind => LinkKind.Sleeve;

        protected override string AnchorLangKey => "signalslink:con-sleeve";
    }
}
