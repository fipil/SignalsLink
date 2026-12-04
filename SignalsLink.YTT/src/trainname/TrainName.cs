using System;
using System.Collections.Generic;
using SignalsLink.YTT.src.train;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>
    /// A locomotive's name and owner, written on the entity and on the item it becomes when picked
    /// up. The same tree in both places, so carrying it over is a copy. The name is what a paper
    /// header addresses with <c>#name</c>; the owner is the only one allowed to change it.
    /// </summary>
    public static class TrainName
    {
        public const string TreeKey = "signalslinkTrain";
        public const string NameKey = "name";
        public const string OwnerKey = "owner";
        public const string OwnerNameKey = "ownerName";

        public const int MaxLength = 24;
        public const char HeaderMark = '#';
        public const char Wildcard = '*';

        /// <summary>Only a standard-gauge locomotive carries a name; wagons come and go.</summary>
        public static bool IsLocomotive(Entity entity)
        {
            AssetLocation code = entity?.Code;

            return code?.Domain == TrainCargoHolderFinder.Domain
                && code.Path.StartsWith("sglocomotive", StringComparison.Ordinal);
        }

        /// <summary>Letters, digits, <c>-</c>, <c>_</c> and <c>.</c>; nothing a header splits on or reads as a mark.</summary>
        public static bool IsValid(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxLength) return false;

            foreach (char c in name)
            {
                if (!IsNameChar(c)) return false;
            }

            return true;
        }

        /// <summary>A valid name, or one cut short with a single trailing <c>*</c>.</summary>
        public static bool IsValidPattern(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return false;

            if (pattern[pattern.Length - 1] == Wildcard)
            {
                string head = pattern.Substring(0, pattern.Length - 1);

                return head.Length == 0 || IsValid(head);
            }

            return IsValid(pattern);
        }

        private static bool IsNameChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.';
        }

        /// <summary>Case does not count: <c>#expres</c> finds "Expres".</summary>
        public static bool Matches(string pattern, string name)
        {
            if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(name)) return false;

            if (pattern[pattern.Length - 1] == Wildcard)
            {
                return name.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase);
            }

            return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Does any locomotive of this convoy answer to the pattern?</summary>
        public static bool ConvoyHas(IReadOnlyList<Entity> convoy, string pattern)
        {
            if (convoy == null) return false;

            foreach (Entity entity in convoy)
            {
                if (IsLocomotive(entity) && Matches(pattern, NameOf(entity))) return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ on the entity

        public static ITreeAttribute TreeOf(Entity entity) => entity?.WatchedAttributes?.GetTreeAttribute(TreeKey);

        public static string NameOf(Entity entity) => TreeOf(entity)?.GetString(NameKey);

        public static string OwnerOf(Entity entity) => TreeOf(entity)?.GetString(OwnerKey);

        public static string OwnerNameOf(Entity entity) => TreeOf(entity)?.GetString(OwnerNameKey);

        public static void Write(Entity entity, string name, string ownerUid, string ownerName)
        {
            ITreeAttribute tree = entity.WatchedAttributes.GetOrAddTreeAttribute(TreeKey);

            tree.SetString(NameKey, name);
            tree.SetString(OwnerKey, ownerUid ?? "");
            tree.SetString(OwnerNameKey, ownerName ?? "");

            entity.WatchedAttributes.MarkPathDirty(TreeKey);
        }

        /// <summary>The whole tree at once, as carried over from an item.</summary>
        public static void Write(Entity entity, ITreeAttribute tree)
        {
            if (entity?.WatchedAttributes == null || tree == null) return;

            entity.WatchedAttributes[TreeKey] = tree.Clone();
            entity.WatchedAttributes.MarkPathDirty(TreeKey);
        }

        public static void Clear(Entity entity)
        {
            if (entity?.WatchedAttributes == null) return;

            entity.WatchedAttributes.RemoveAttribute(TreeKey);
            entity.WatchedAttributes.MarkAllDirty();
        }

        // ------------------------------------------------------------------ on the item

        public static ITreeAttribute TreeOf(ItemStack stack) => stack?.Attributes?.GetTreeAttribute(TreeKey);

        public static void Write(ItemStack stack, ITreeAttribute tree)
        {
            if (stack?.Attributes == null || tree == null) return;

            stack.Attributes[TreeKey] = tree.Clone();
        }

        public static ITreeAttribute Copy(ITreeAttribute tree) => tree?.Clone() as ITreeAttribute;
    }
}
