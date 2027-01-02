using signals.src;
using signals.src.signalNetwork;
using SignalsLink.src.signals.behaviours;
using SignalsLink.src.signals.blocksensor;
using SignalsLink.src.signals.entitysensor;
using SignalsLink.src.signals.hose;
using SignalsLink.src.signals.managedchute;
using SignalsLink.src.signals.managedchute.transporting;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using SignalsLink.src.signals.link;

[assembly: ModInfo("Signals Link", "signalslink",
    Description = "Extends Signals mod with sensors and control elements for interacting with other mods and vanilla blocks.",
    Website = "",
    Version = "1.1.5",
    Authors = new[] { "fipil" }
)]

namespace SignalsLink.src
{
    public class SignalsLinkMod : ModSystem
    {
        ICoreAPI api;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            base.Start(api);

            api.RegisterBlockBehaviorClass("BlockBehaviorTemporalCharge", typeof(BlockBehaviorTemporalCharge));
            api.RegisterBlockBehaviorClass("BlockBehaviorPaperConditions", typeof(BlockBehaviorPaperConditions));
            api.RegisterBlockBehaviorClass("BlockBehaviorPlaceOnBusyBlock", typeof(BlockBehaviorPlaceOnBusyBlock));
            api.RegisterBlockBehaviorClass("BlockBehaviorLinkCover", typeof(SignalsLink.src.signals.link.BlockBehaviorLinkCover));
            api.RegisterCollectibleBehaviorClass("LinkCutterBehavior", typeof(SignalsLink.src.signals.link.LinkCutterBehavior));
            api.RegisterCollectibleBehaviorClass("WrenchActions", typeof(SignalsLink.src.signals.WrenchActionsBehavior));

            api.RegisterBlockEntityBehaviorClass("SignalsLinkFruitPressDrive", typeof(FruitPressDrive));
            if (api.Side == EnumAppSide.Server) FruitPressMash.CheckCompatibility(api.Logger);

            // The vanilla forge is reached through its own end, never as a plain container.
            api.ModLoader.GetModSystem<TransferEndRegistry>()?.Register(new ForgeEndProvider());

            api.RegisterBlockClass("BlockSensor", typeof(BlockSensor));
            api.RegisterBlockClass("EntitySensor", typeof(EntitySensor));
            api.RegisterBlockClass("ManagedChute", typeof(ManagedChute));
            api.RegisterBlockEntityClass("SignalsLinkTestChest", typeof(SignalsLink.src.signals.testchest.BETestChest));
            api.RegisterBlockClass("ManagedWallChute", typeof(ManagedWallChute));

            // ManagedHose — řízená hadice (kapaliny)
            api.RegisterBlockClass("HoseValve", typeof(BlockHoseValve));
            api.RegisterBlockClass("HoseCoupling", typeof(BlockHoseCoupling));
            api.RegisterBlockClass("HoseIntake", typeof(BlockHoseIntake));

            // Managed Igniter - zapalovac
            api.RegisterBlockClass("Igniter", typeof(SignalsLink.src.signals.igniter.BlockIgniter));
            api.RegisterBlockEntityClass("BlockEntityIgniter", typeof(SignalsLink.src.signals.igniter.BEIgniter));

            // Vat - big open multiblock tub for liquid
            api.RegisterBlockClass("SignalsLinkVat", typeof(SignalsLink.src.signals.vat.BlockVat));
            api.RegisterBlockEntityClass("SignalsLinkVat", typeof(SignalsLink.src.signals.vat.BEVat));

            // ManagedSleeve - rukav (predmety a bloky)
            api.RegisterBlockClass("SleeveDamper", typeof(SignalsLink.src.signals.sleeve.BlockSleeveDamper));
            api.RegisterBlockClass("RefractoryDamper", typeof(SignalsLink.src.signals.sleeve.BlockRefractoryDamper));
            api.RegisterBlockClass("SleeveCoupling", typeof(SignalsLink.src.signals.sleeve.BlockSleeveCoupling));
            api.RegisterBlockClass("SleeveWallCoupling", typeof(SignalsLink.src.signals.sleeve.BlockSleeveWallCoupling));
            api.RegisterBlockEntityClass("SleeveWallCoupling", typeof(SignalsLink.src.signals.sleeve.BESleeveWallCoupling));
            api.RegisterBlockClass("SleeveJunction", typeof(SignalsLink.src.signals.sleeve.BlockSleeveJunction));
            api.RegisterBlockClass("HoseJunction", typeof(BlockHoseJunction));
            api.RegisterBlockEntityClass("BlockEntityLinkJunction", typeof(SignalsLink.src.signals.link.BELinkJunction));


            // Skladova plocha - dlazdice a cedule se jmenem
            api.RegisterBlockClass("ManagedDock", typeof(SignalsLink.src.signals.manageddock.BlockManagedDock));
            api.RegisterBlockEntityClass("BlockEntityManagedDock", typeof(SignalsLink.src.signals.manageddock.BEManagedDock));
            api.RegisterBlockEntityClass("BlockEntityChunkAnchor", typeof(SignalsLink.src.signals.chunkanchor.BEChunkAnchor));
            api.RegisterBlockClass("ChunkAnchor", typeof(SignalsLink.src.signals.chunkanchor.BlockChunkAnchor));
            api.RegisterBlockClass("YardTile", typeof(SignalsLink.src.signals.yard.BlockYardTile));
            api.RegisterBlockClass("YardSign", typeof(SignalsLink.src.signals.yard.BlockYardSign));
            api.RegisterBlockClass("Clock", typeof(SignalsLink.src.signals.clock.BlockClock));
            api.RegisterBlockEntityClass("BlockEntityClock", typeof(SignalsLink.src.signals.clock.BEClock));
            api.RegisterBlockEntityClass("YardSign", typeof(SignalsLink.src.signals.yard.BEYardSign));

            // Transceiver - wireless signal on a cast channel
            api.RegisterBlockClass("Transceiver", typeof(SignalsLink.src.signals.transceiver.BlockTransceiver));
            api.RegisterBlockEntityClass("BlockEntityTransceiver", typeof(SignalsLink.src.signals.transceiver.BETransceiver));
            api.RegisterBlockClass("RingMold", typeof(SignalsLink.src.signals.transceiver.BlockRingMold));
            api.RegisterBlockEntityClass("RingMold", typeof(SignalsLink.src.signals.transceiver.BERingMold));
            api.RegisterItemClass("ItemModulatorRing", typeof(SignalsLink.src.signals.transceiver.ItemModulatorRing));
            api.RegisterItemClass("ItemHadrabaDiary", typeof(SignalsLink.src.signals.transceiver.ItemHadrabaDiary));

            api.RegisterBlockEntityClass("BlockEntitySleeveDamper", typeof(SignalsLink.src.signals.sleeve.BlockEntitySleeveDamper));
            api.RegisterBlockEntityClass("BlockEntityHoseValve", typeof(BlockEntityHoseValve));
            api.RegisterBlockEntityClass("BlockEntityBlockSensor", typeof(BEBlockSensor));
            api.RegisterBlockEntityClass("BlockEntityEntitySensor", typeof(BEEntitySensor));
            api.RegisterBlockEntityClass("BlockEntityManagedChute", typeof(BEManagedChute));

            // The kinds of the other party a device can exchange goods with. Registered rather
            // than switched on, so that another mod adds a vehicle without either side knowing
            // about the other.
            var holders = api.ModLoader.GetModSystem<SignalsLink.src.signals.cargo.CargoHolderRegistry>();
            holders?.Register(new SignalsLink.src.signals.yard.YardCargoHolderFinder());
            holders?.Register(SignalsLink.src.signals.vehicle.HungCargoHolderFinder.Boats());
            holders?.Register(SignalsLink.src.signals.vehicle.HungCargoHolderFinder.Elks());
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            api.World.Logger.EntryAdded += OnClientLogEntry;
            SignalsLink.src.signals.handbook.CodeBlockComponent.Register(api);
            SignalsLink.src.signals.handbook.SortDiagramComponent.Register(api);
            SignalsHandbook.WiringComponent.Register(api, "sl-wiring");
            SignalsLink.src.signals.handbook.ImageComponent.Register(api);
            SignalsLink.src.signals.handbook.BlockImagesComponent.Register(api);
            SignalsLink.src.signals.handbook.FoldComponent.Register(api);
            SignalsLink.src.signals.handbook.SvgIconComponent.Register(api);
            SignalsLink.src.signals.handbook.HandbookIndexDialog.Register(api);
        }

        private void OnClientLogEntry(EnumLogType logType, string message, params object[] args)
        {
            if (logType == EnumLogType.VerboseDebug) return;

            // Use a preformatted single string to avoid format parsing on arbitrary log messages.
            System.Diagnostics.Debug.WriteLine($"[Client {logType}] {message}");
        }
    }
}

