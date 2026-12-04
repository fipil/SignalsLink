using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Vintagestory.API.Server;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>
    /// Which player owns which name, for the whole world. A name a dock addresses has to mean one
    /// player's trains, so nobody else may give it to a locomotive of theirs. One owner may use a
    /// name on several locomotives; the name is released when the owner clears it.
    /// </summary>
    public sealed class TrainNameRegistry
    {
        public const string SaveKey = "signalslinkytt-trainnames";

        public sealed class Entry
        {
            public string Name = "";
            public string Owner = "";
            public string OwnerName = "";
        }

        private readonly Dictionary<string, Entry> byName = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private ICoreServerAPI api;

        public int Count => byName.Count;

        public void Start(ICoreServerAPI api)
        {
            this.api = api;
            api.Event.SaveGameLoaded += Load;
            api.Event.GameWorldSave += Store;
        }

        public void Stop()
        {
            if (api == null) return;

            api.Event.SaveGameLoaded -= Load;
            api.Event.GameWorldSave -= Store;
        }

        /// <summary>The owner's uid, or null for a free name.</summary>
        public string OwnerOf(string name)
        {
            return !string.IsNullOrEmpty(name) && byName.TryGetValue(name, out Entry entry) ? entry.Owner : null;
        }

        public void Claim(string name, string ownerUid, string ownerName)
        {
            if (string.IsNullOrEmpty(name)) return;

            byName[name] = new Entry { Name = name, Owner = ownerUid ?? "", OwnerName = ownerName ?? "" };
        }

        /// <summary>Frees the name, but only from its owner's hand.</summary>
        public void Release(string name, string ownerUid)
        {
            if (string.IsNullOrEmpty(name) || !byName.TryGetValue(name, out Entry entry)) return;
            if (entry.Owner != ownerUid) return;

            byName.Remove(name);
        }

        private void Load()
        {
            byName.Clear();

            try
            {
                byte[] data = api.WorldManager.SaveGame.GetData(SaveKey);
                if (data == null || data.Length == 0) return;

                List<Entry> entries = JsonConvert.DeserializeObject<List<Entry>>(Encoding.UTF8.GetString(data));
                if (entries == null) return;

                foreach (Entry entry in entries)
                {
                    if (!string.IsNullOrEmpty(entry?.Name)) byName[entry.Name] = entry;
                }
            }
            catch (Exception e)
            {
                api.Logger.Error("[SignalsLink.YTT] train names could not be read from the save: " + e.Message);
            }
        }

        private void Store()
        {
            try
            {
                List<Entry> entries = new List<Entry>(byName.Values);
                api.WorldManager.SaveGame.StoreData(SaveKey, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(entries)));
            }
            catch (Exception e)
            {
                api.Logger.Error("[SignalsLink.YTT] train names could not be written to the save: " + e.Message);
            }
        }
    }
}
