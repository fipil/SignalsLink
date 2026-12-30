using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.vat
{
    /// <summary>
    /// A big open tub for liquid, several blocks in one: a barrel's worth for every block it
    /// takes up. Filled and emptied by hand like a barrel, and by valves on its sides and bottom.
    /// The controller block carries the entity; the rest are the game's own multiblock fillers.
    /// </summary>
    public class BlockVat : BlockLiquidContainerBase
    {
        public VatSize Size { get; private set; } = new VatSize(1, 1, 1);

        /// <summary>The way the placing player looked; the vat's depth runs along it.</summary>
        public BlockFacing Away { get; private set; } = BlockFacing.NORTH;

        public override float CapacityLitres => Size.CapacityLitres;

        public override bool AllowHeldLiquidTransfer => false;

        /// <summary>The liquid surface; an opaque liquid has its own, outside the liquid pass.</summary>
        public AssetLocation ContentsShape(bool opaque)
            => new AssetLocation(Code.Domain, "shapes/block/vat/contents-" + (opaque ? "opaque-" : "") + Variant["size"] + ".json");

        /// <summary>How far the surface climbs from empty to full, in blocks.</summary>
        public float LiquidRise => (Size.Height * 16 - 4) / 16f;

        public override void OnLoaded(ICoreAPI api)
        {
            if (VatSize.TryParse(Variant["size"], Variant["height"], out VatSize size)) Size = size;
            Away = BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;
            capacityLitresFromAttributes = Size.CapacityLitres;

            base.OnLoaded(api);

            capacityLitresFromAttributes = Size.CapacityLitres;
        }

        #region Multiblock

        public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref string failureCode)
        {
            if (!base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            foreach (Vec3i cell in VatGeometry.Cells(Size, Away))
            {
                if (cell.X == 0 && cell.Y == 0 && cell.Z == 0) continue;

                BlockPos pos = blockSel.Position.AddCopy(cell.X, cell.Y, cell.Z);
                if (!world.BlockAccessor.GetBlock(pos).IsReplacableBy(this))
                {
                    failureCode = "notenoughspace";
                    return false;
                }
            }

            return true;
        }

        public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(world, blockPos, byItemStack);

            foreach (Vec3i cell in VatGeometry.Cells(Size, Away))
            {
                if (cell.X == 0 && cell.Y == 0 && cell.Z == 0) continue;

                Block filler = world.GetBlock(new AssetLocation(VatGeometry.FillerPath(cell)));
                if (filler != null) world.BlockAccessor.SetBlock(filler.Id, blockPos.AddCopy(cell.X, cell.Y, cell.Z));
            }
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos)
        {
            foreach (Vec3i cell in VatGeometry.Cells(Size, Away))
            {
                if (cell.X == 0 && cell.Y == 0 && cell.Z == 0) continue;

                BlockPos part = pos.AddCopy(cell.X, cell.Y, cell.Z);
                if (world.BlockAccessor.GetBlock(part) is BlockMultiblock) world.BlockAccessor.SetBlock(0, part);
            }

            base.OnBlockRemoved(world, pos);
        }

        #endregion

        #region A vat with liquid in it stays where it is

        private bool Stays(BlockPos pos, IPlayer player)
            => player?.WorldData?.CurrentGameMode != EnumGameMode.Creative && GetCurrentLitres(pos) > 0;

        public override float OnGettingBroken(IPlayer player, BlockSelection blockSel, ItemSlot itemslot, float remainingResistance, float dt, int counter)
        {
            if (Stays(blockSel.Position, player))
            {
                if (counter % 30 == 0) (api as ICoreClientAPI)?.TriggerIngameError(this, "vatnotempty", Lang.Get("signalslink:vat-notempty"));
                return remainingResistance;
            }

            return base.OnGettingBroken(player, blockSel, itemslot, remainingResistance, dt, counter);
        }

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            if (Stays(pos, byPlayer)) return;

            base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }

        #endregion

        /// <summary>
        /// The vat whose block, controller or filler, stands at <paramref name="pos"/>, as a valve
        /// at <paramref name="valvePos"/> reaches it; null for anything else and for the open top.
        /// </summary>
        public static BEVat HostAt(IBlockAccessor ba, BlockPos pos, BlockPos valvePos)
        {
            if (ba == null || pos == null) return null;

            BlockPos control = ba.GetBlock(pos) is IMultiblockOffset part ? part.GetControlBlockPos(pos) ?? pos : pos;
            if (ba.GetBlockEntity(control) is not BEVat vat) return null;

            return valvePos == null || vat.AllowsAutomation(pos, AutomationAccess.FaceTowards(pos, valvePos)) ? vat : null;
        }
    }
}
