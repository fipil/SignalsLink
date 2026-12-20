using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>
    /// Which region (a continent, say) a position lies in, asked of whatever mod cares to answer
    /// over the engine's event bus; nothing links to anything. The contract is the event name and
    /// three keys: "signalslinkytt:regions" carries a tree with "count" and, per index i, the ints
    /// "x{i}" and "z{i}"; an answering mod writes the region's name into "name{i}". No answer, no
    /// regions.
    /// </summary>
    public static class RegionLookup
    {
        public const string EventName = "signalslinkytt:regions";

        /// <summary>A name per position, empty where nobody claims it.</summary>
        public static string[] NamesAt(ICoreAPI api, IReadOnlyList<(int x, int z)> positions)
        {
            string[] names = new string[positions.Count];
            for (int i = 0; i < names.Length; i++) names[i] = "";
            if (positions.Count == 0) return names;

            TreeAttribute tree = new TreeAttribute();
            tree.SetInt("count", positions.Count);

            for (int i = 0; i < positions.Count; i++)
            {
                tree.SetInt("x" + i, positions[i].x);
                tree.SetInt("z" + i, positions[i].z);
            }

            api.Event.PushEvent(EventName, tree);

            for (int i = 0; i < names.Length; i++) names[i] = tree.GetString("name" + i, "") ?? "";
            return names;
        }
    }
}
