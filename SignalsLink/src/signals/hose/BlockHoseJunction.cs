using SignalsLink.src.signals.link;

namespace SignalsLink.src.signals.hose
{
    /// <summary>Sorting Junction for hoses: a stop on a sorting bus, mounted on a liquid container.</summary>
    public class BlockHoseJunction : BlockLinkJunctionBase
    {
        public override byte AcceptedLinkKind => LinkKind.Hose;

        protected override string AnchorLangKey => "signalslink:con-hose";
    }
}
