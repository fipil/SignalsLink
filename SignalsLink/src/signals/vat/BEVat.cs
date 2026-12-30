using System;
using SignalsLink.src.signals.managedchute.transporting;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.vat
{
    /// <summary>The vat's one liquid slot and the surface drawn in its open top.</summary>
    public class BEVat : BlockEntityLiquidContainer, ISidedAutomation
    {
        private MeshData contentMesh;

        // Bits of the liquid shader's water flags (shaderincludes/vertexflagbits.ash).
        private const int LiquidWeakFoam = 1 << 28;
        private const int LiquidWeakWave = 1 << 29;

        public override string InventoryClassName => "signalslinkvat";

        public BEVat()
        {
            // The real capacity comes with the block, in Initialize.
            inventory = new InventoryGeneric(1, null, null, (id, self) => new ItemSlotLiquidOnly(self, VatSize.LitresPerBlock));
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);

            if (Block is BlockVat vat && inventory[0] is ItemSlotLiquidOnly slot) slot.CapacityLitres = vat.CapacityLitres;

            if (api.Side == EnumAppSide.Server)
            {
                // A hose changes the slot without telling the entity; the level is drawn from it.
                inventory.SlotModified += _ => MarkDirty(true);
            }
            else
            {
                RegenContentMesh();
            }
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            // Only creative breaks a vat that is not empty; loose liquid is no drop.
            inventory[0].Itemstack = null;
            base.OnBlockBroken(byPlayer);
        }

        /// <summary>Open at the top: nothing is attached there.</summary>
        public bool AllowsAutomation(BlockPos touchedBlock, BlockFacing face) => face != BlockFacing.UP;

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);

            if (Api?.Side == EnumAppSide.Client)
            {
                RegenContentMesh();
                MarkDirty(true);
            }
        }

        private void RegenContentMesh()
        {
            contentMesh = null;

            if (Api is not ICoreClientAPI capi || Block is not BlockVat vat) return;

            ItemStack stack = inventory[0].Itemstack;
            WaterTightContainableProps props = BlockLiquidContainerBase.GetContainableProps(stack);
            if (props?.Texture == null || props.ItemsPerLitre <= 0) return;

            Shape shape = Shape.TryGet(capi, vat.ContentsShape(props.IsOpaque));
            if (shape == null) return;

            var texture = new ContainerTextureSource(capi, stack, props.Texture);
            capi.Tesselator.TesselateShape("signalslinkvat", shape, out MeshData mesh, texture,
                new Vec3f(Block.Shape.rotateX, Block.Shape.rotateY, Block.Shape.rotateZ), props.GlowLevel, 0, 0, null, null);

            float fill = Math.Min(1f, stack.StackSize / props.ItemsPerLitre / vat.CapacityLitres);
            mesh.Translate(0f, fill * vat.LiquidRise, 0f);

            if (props.ClimateColorMap != null)
            {
                // Water takes the colour of the place, as in a barrel.
                byte[] tint = ColorUtil.ToBGRABytes(capi.World.ApplyColorMapOnRgba(props.ClimateColorMap, null, -1, Pos.X, Pos.Y, Pos.Z, false));
                for (int i = 0; i < mesh.Rgba.Length; i++) mesh.Rgba[i] = (byte)(mesh.Rgba[i] * tint[i % 4] / 255);
            }

            // The liquid pass reads these per vertex (chunkliquid.vsh, waterFlagsIn): weak foam as the
            // barrel sets it, plus weak wave, which lets the surface rock gently.
            mesh.CustomInts = new CustomMeshDataPartInt(mesh.FlagsCount) { Count = mesh.FlagsCount };
            mesh.CustomInts.Values.Fill(LiquidWeakFoam | LiquidWeakWave);
            mesh.CustomFloats = new CustomMeshDataPartFloat(mesh.FlagsCount * 2) { Count = mesh.FlagsCount * 2 };

            contentMesh = mesh;
        }

        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
        {
            MeshData mesh = contentMesh;
            if (mesh != null) mesher.AddMeshData(mesh);

            return false;
        }
    }
}
