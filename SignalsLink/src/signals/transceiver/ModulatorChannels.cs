using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace SignalsLink.src.signals.transceiver;

/// <summary>
/// Server: who owns which channel, saved with the world, judged when a modulator alloy is first poured into a
/// ring mold. Admins see and move claims with <c>/slchannels</c> behind a privilege no role gets by itself.
/// </summary>
public class ModulatorChannels : ModSystem
{
    /// <summary>Never change: saved games hold the claims under this key.</summary>
    public const string SaveKey = "signalslinkModulatorChannels";
    public const string Privilege = "signalslink-channels";

    private ICoreServerAPI sapi;
    private ChannelClaims claims = new();
    private bool readOnly;   // saved by a newer build: never write over it

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        api.Event.SaveGameLoaded += Restore;
        api.Event.GameWorldSave += Store;
        RegisterCommand(api);
    }

    public override void Dispose()
    {
        if (sapi != null)
        {
            sapi.Event.SaveGameLoaded -= Restore;
            sapi.Event.GameWorldSave -= Store;
        }
        base.Dispose();
    }

    public int Limit => SignalsLinkConfigLoader.Current.ModulatorChannelsPerPlayer;

    public ChannelClaims.Claim Owner(Channel channel) => claims.Of(channel);

    /// <summary>The first pour decides a mold's fate, for the player who laid the last pigment. Nobody known means refused.</summary>
    public ChannelClaims.Verdict Claim(Channel channel, string playerUid, string playerName)
    {
        if (string.IsNullOrEmpty(playerUid)) return ChannelClaims.Verdict.Taken;
        var verdict = claims.TryClaim(channel, playerUid, playerName, Limit, sapi.World.Calendar.TotalHours);
        if (verdict == ChannelClaims.Verdict.Granted)
            sapi.Logger.Audit("{0} claimed transceiver channel {1}", playerName, channel.Code);
        return verdict;
    }

    /// <summary>Whether the bed should turn grey for this player: the channel is somebody else's, or one too many.</summary>
    public bool WouldRefuse(Channel channel, string playerUid)
    {
        if (string.IsNullOrEmpty(playerUid)) return true;
        var verdict = claims.Preview(channel, playerUid, Limit);
        return verdict is ChannelClaims.Verdict.Taken or ChannelClaims.Verdict.OverLimit;
    }

    private void Restore()
    {
        var loaded = ChannelClaims.FromBytes(sapi.WorldManager.SaveGame.GetData(SaveKey));
        if (loaded == null)
        {
            sapi.Logger.Error("[SignalsLink] the saved transceiver channels were written by a newer version of SignalsLink. They are not loaded and will not be saved over; update the mod to get them back.");
            readOnly = true;
            return;
        }
        claims = loaded;
    }

    private void Store()
    {
        if (readOnly) return;
        sapi.WorldManager.SaveGame.StoreData(SaveKey, claims.ToBytes());
    }

    // ---------------------------------------------------------------- /slchannels

    private void RegisterCommand(ICoreServerAPI api)
    {
        api.Permissions.RegisterPrivilege(Privilege, "Signals Link: list, release and assign transceiver channels", adminAutoGrant: false);
        var parsers = api.ChatCommands.Parsers;
        api.ChatCommands.Create("slchannels").WithDescription("Signals Link transceiver channels").RequiresPrivilege(Privilege)
            .BeginSubCommand("list").WithDescription("Claimed channels: all, or one player's")
            .WithArgs(parsers.OptionalWord("player"))
            .HandleWith(args => List((string)args[0]))
            .EndSubCommand()
            .BeginSubCommand("release").WithDescription("Free a channel (r-g-b); rings and transceivers already made keep working")
            .WithArgs(parsers.Word("channel"))
            .HandleWith(args => Release((string)args[0]))
            .EndSubCommand()
            .BeginSubCommand("claim").WithDescription("Give a channel (r-g-b) to a player, over the limit if need be")
            .WithArgs(parsers.Word("channel"), parsers.Word("player"))
            .HandleWith(args => Assign((string)args[0], (string)args[1]))
            .EndSubCommand()
            .BeginSubCommand("give").WithDescription("Put modulator rings of a channel (r-g-b) in your hand, for testing; claims nothing")
            .WithArgs(parsers.Word("channel"), parsers.OptionalInt("count", 1)).RequiresPlayer()
            .HandleWith(args => Give((IServerPlayer)args.Caller.Player, (string)args[0], (int)args[1]))
            .EndSubCommand();
    }

    private TextCommandResult List(string playerName)
    {
        var rows = claims.All;
        if (!string.IsNullOrEmpty(playerName))
        {
            var data = FindPlayer(playerName);
            if (data == null) return TextCommandResult.Error("Unknown player: " + playerName);
            rows = claims.OfPlayer(data.PlayerUID);
        }
        var list = rows.ToList();
        if (list.Count == 0) return TextCommandResult.Success("No channels claimed.");
        var sb = new StringBuilder();
        sb.AppendLine(list.Count + " channel(s) claimed (limit " + Limit + " per player):");
        foreach (var (channel, claim) in list)
            sb.AppendLine("  " + channel.Code + "  " + claim.PlayerName + "  (day " + (int)(claim.ClaimedAtHours / sapi.World.Calendar.HoursPerDay) + ")");
        return TextCommandResult.Success(sb.ToString().TrimEnd());
    }

    private TextCommandResult Release(string code)
    {
        if (!Channel.TryParse(code, out var channel)) return TextCommandResult.Error("Not a channel: " + code + " (expected r-g-b, each 0-6)");
        var owner = claims.Of(channel);
        if (owner == null) return TextCommandResult.Success("Channel " + channel.Code + " is free already.");
        claims.Release(channel);
        sapi.Logger.Audit("transceiver channel {0} released from {1} by command", channel.Code, owner.PlayerName);
        return TextCommandResult.Success("Channel " + channel.Code + " released from " + owner.PlayerName + ".");
    }

    private TextCommandResult Assign(string code, string playerName)
    {
        if (!Channel.TryParse(code, out var channel)) return TextCommandResult.Error("Not a channel: " + code + " (expected r-g-b, each 0-6)");
        var data = FindPlayer(playerName);
        if (data == null) return TextCommandResult.Error("Unknown player: " + playerName);
        var before = claims.Of(channel);
        claims.Assign(channel, data.PlayerUID, data.LastKnownPlayername, sapi.World.Calendar.TotalHours);
        sapi.Logger.Audit("transceiver channel {0} assigned to {1} by command (was {2})", channel.Code, data.LastKnownPlayername, before?.PlayerName ?? "free");
        return TextCommandResult.Success("Channel " + channel.Code + " is now " + data.LastKnownPlayername + "'s" + (before == null ? "." : " (was " + before.PlayerName + ")."));
    }

    private TextCommandResult Give(IServerPlayer player, string code, int count)
    {
        if (!Channel.TryParse(code, out var channel)) return TextCommandResult.Error("Not a channel: " + code + " (expected r-g-b, each 0-6)");
        var ring = sapi.World.GetItem(new AssetLocation(Modulator.RingCode));
        if (ring == null) return TextCommandResult.Error("Ring item missing.");
        var stack = new ItemStack(ring, System.Math.Clamp(count, 1, 64));
        stack.Attributes.SetString(Modulator.ChannelAttr, channel.Code);
        if (!player.InventoryManager.TryGiveItemstack(stack)) sapi.World.SpawnItemEntity(stack, player.Entity.Pos.XYZ);
        return TextCommandResult.Success(stack.StackSize + "x modulator ring " + channel.Code);
    }

    private IServerPlayerData FindPlayer(string name)
    {
        var online = sapi.World.AllOnlinePlayers.FirstOrDefault(p => p.PlayerName.Equals(name, System.StringComparison.OrdinalIgnoreCase));
        if (online != null) return sapi.PlayerData.GetPlayerDataByUid(online.PlayerUID);
        return sapi.PlayerData.GetPlayerDataByLastKnownName(name);
    }
}
