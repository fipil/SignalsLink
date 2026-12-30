using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace SignalsLink.src.signals.link
{
    /// <summary>
    /// The paper of a junction and nothing more. It runs on the head's tick: the head builds a
    /// transfer from its own container into this junction's host and runs it on this paper, as if
    /// the junction were a damper or valve pulling from the head. Shared by both line kinds.
    /// </summary>
    public class BELinkJunction : BlockEntity, IPaperConditionsHost, ILinkJunctionHost
    {
        private string conditionsText;
        private readonly PaperConditionsEvaluator conditions = new PaperConditionsEvaluator();

        public string ConditionsText
        {
            get => conditionsText;
            set
            {
                conditionsText = value;
                conditions.SetConditionsText(value);
                MarkDirty();
            }
        }

        /// <summary>The two line anchors come first in the selection boxes; the body is the third.</summary>
        public int SignalInputsCount => 2;

        // A sleeve junction picks out of the head's chest, so its blocks must say what; a hose
        // junction has one liquid offered to it and needs no selector, like a valve.
        public bool RequiresTransferSelector => (Block as ILinkAnchor)?.AcceptedLinkKind != LinkKind.Hose;

        public PaperConditionsEvaluator Conditions => conditions;

        public bool HasPaper => conditions.HasConditions;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            conditions.SetConditionsText(conditionsText);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            ConditionsText = tree.GetString("conditionsText", null);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetString("conditionsText", ConditionsText);
        }
    }
}
