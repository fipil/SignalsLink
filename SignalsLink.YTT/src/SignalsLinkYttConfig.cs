using System;
using System.Reflection;
using Newtonsoft.Json;
using Vintagestory.API.Common;

namespace SignalsLink.YTT.src
{
    /// <summary>
    /// Server settings of the bridge an admin may want to change without rebuilding it. Its own
    /// file, signalslinkytt.json, so the bridge needs nothing new from Signals Link for one. The
    /// same shape as signalslink.json: every setting is preceded by a <c>-description</c> key with
    /// its explanation, in English, because a config file is read by whoever runs the server.
    /// </summary>
    public class SignalsLinkYttConfig
    {
        [JsonProperty("TrainMapMarkers-description")]
        public string TrainMapMarkersDescription =
            "Set to false to keep named locomotives off the world map. With true every player sees "
            + "their own named locomotives, loaded or off-screen, in the map layer \"My trains\"; "
            + "nobody sees another player's.";

        public bool TrainMapMarkers = true;
    }

    public class SignalsLinkYttConfigLoader : ModSystem
    {
        public const string FileName = "signalslinkytt.json";

        /// <summary>Never null after Start: a missing or broken file falls back to the defaults.</summary>
        public static SignalsLinkYttConfig Current { get; private set; } = new SignalsLinkYttConfig();

        public override double ExecuteOrder() => 0.001;

        public override void Start(ICoreAPI api)
        {
            base.Start(api);
            if (api.Side != EnumAppSide.Server) return;

            try
            {
                Current = api.LoadModConfig<SignalsLinkYttConfig>(FileName) ?? new SignalsLinkYttConfig();
            }
            catch (Exception e)
            {
                // A typo in the file must not stop the mod loading; it falls back and says so.
                api.Logger.Error("[SignalsLink.YTT] " + FileName + " could not be read (" + e.Message
                    + "). Using the built-in settings.");

                Current = new SignalsLinkYttConfig();
            }

            RefreshDescriptions(Current);

            // Written back every start, so a setting added by a newer build turns up in the file.
            try { api.StoreModConfig(Current, FileName); }
            catch (Exception e) { api.Logger.Warning("[SignalsLink.YTT] Could not write config: " + e.Message); }
        }

        /// <summary>The current wording over whatever the file had; every string field here IS a description.</summary>
        private static void RefreshDescriptions(SignalsLinkYttConfig config)
        {
            SignalsLinkYttConfig fresh = new SignalsLinkYttConfig();

            foreach (FieldInfo field in typeof(SignalsLinkYttConfig).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.FieldType == typeof(string)) field.SetValue(config, field.GetValue(fresh));
            }
        }
    }
}
