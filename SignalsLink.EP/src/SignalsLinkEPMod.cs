using SignalsLink.EP.src.epmeter;
using SignalsLink.EP.src.epswitch;
using SignalsLink.EP.src.messages;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.Client.NoObf;

[assembly: ModInfo("Signals Link EP", "signalslinkep",
    Description = "Extends Signals mod with control elements for interacting with the Electrical Progressive mod.",
    Website = "",
    Version = "1.0.1",
    Authors = new[] { "fipil" }
)]

namespace SignalsLink.EP.src
{
    public class SignalsLinkEPMod : ModSystem
    {
        public static string MODID = "signalslinkep";
        ICoreAPI api;
        ICoreClientAPI clientApi;

        IServerNetworkChannel serverChannel;
        IClientNetworkChannel clientChannel;

        bool assetsLoaded = false;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            base.Start(api);

            api.RegisterBlockClass("EPSwitch", typeof(EPSwitch));
            api.RegisterBlockClass("EPMeter", typeof(EPMeter));

            api.RegisterBlockEntityClass("BlockEntityEPSwitch", typeof(BlockEntityEPSwitch));
            api.RegisterBlockEntityClass("BlockEntityEPMeter", typeof(BlockEntityEPMeter));

        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            // The index needs Link's fold converter. Tubes supplies the standalone fallback when present.
            if (!api.ModLoader.IsModEnabled("signalslink") && !api.ModLoader.IsModEnabled("signalstubes"))
                handbook.FoldComponent.Register(api);
            SignalsHandbook.WiringComponent.Register(api, "ep-wiring");
            this.clientApi = api;
            api.World.Logger.EntryAdded += OnClientLogEntry;

            clientChannel =
                api.Network.RegisterChannel($"{MODID}")
                .RegisterMessageType<EpSwitchSwitchedMessage>()
                .SetMessageHandler<EpSwitchSwitchedMessage>(OnEpSwitchedMessage);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            base.StartServerSide(api);

            serverChannel =
                api.Network.RegisterChannel($"{MODID}")
                .RegisterMessageType<EpSwitchSwitchedMessage>();
        }

        public override void AssetsLoaded(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Client)
            {
                assetsLoaded = true;
            }
        }

        private void OnEpSwitchedMessage(EpSwitchSwitchedMessage packet)
        {
            if(assetsLoaded)
            {
                try
                {
                    api.World.PlaySoundAt(new AssetLocation($"signalslinkep:sounds/effect/epswitch{(packet.IsOn?"on":"off")}"), packet.Pos.X, packet.Pos.Y, packet.Pos.Z);
                }
                catch (Exception)
                {
                    api.World.Logger.Warning("Error playing EPSwitch sound, ignored.");
                }
            }
        }

        private void OnClientLogEntry(EnumLogType logType, string message, params object[] args)
        {
            if (logType == EnumLogType.VerboseDebug) return;

            // Use a preformatted single string to avoid format parsing on arbitrary log messages.
            System.Diagnostics.Debug.WriteLine($"[Client {logType}] {message}");
        }
    }
}

