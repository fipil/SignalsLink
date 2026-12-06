using System;
using System.Collections.Generic;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace SignalsLink.src.signals.managedchute.transporting
{
    /// <summary>
    /// What the serving needs to know about pots and vessels; the game's meal code in play, a
    /// hand-built table in tests.
    /// </summary>
    public interface IMealServing
    {
        /// <summary>A pot or crock that holds a meal it can pour out.</summary>
        bool IsMeal(ItemStack stack);

        /// <summary>A bowl, crock or pot that a meal can be poured into.</summary>
        bool IsVessel(ItemStack stack);

        bool IsSealed(ItemStack stack);

        float Servings(ItemStack stack);

        float Capacity(ItemStack stack);

        /// <summary>Both hold the same dish, so one may top the other up.</summary>
        bool SameMeal(ItemStack a, ItemStack b);

        /// <summary>Pours that many servings of the meal into the single vessel in the slot.</summary>
        bool Pour(ItemSlot vesselSlot, ItemStack meal, float servings);

        /// <summary>Takes that many servings out of the pot; an emptied pot becomes an empty one.</summary>
        void Take(ItemSlot mealSlot, float servings);
    }

    /// <summary>
    /// `serve`: pours servings out of a pot in the source into bowls and crocks in the target, as the
    /// player does with the pot in hand. A vessel already holding the same dish is topped up first;
    /// an empty one is filled next, in slot order. One vessel is taken off a stack at a time and the
    /// filled one goes into a free slot of the target. Planned dry first, so `amount N` is N servings
    /// or nothing.
    /// </summary>
    public static class ServeFill
    {
        public const float DefaultServings = 1;
        private const float Epsilon = 0.001f;

        public sealed class Step
        {
            public ItemSlot Meal;
            public int Vessel;
            /// <summary>Slot the filled vessel goes to; -1 fills it where it lies.</summary>
            public int Into = -1;
            public float Servings;
        }

        public sealed class Plan
        {
            public List<Step> Steps = new List<Step>();
            public float Servings
            {
                get { float n = 0; foreach (Step s in Steps) n += s.Servings; return n; }
            }
        }

        private sealed class VesselState
        {
            public int Index;
            public ItemStack Stack;
            public ItemStack Meal;      // the dish it holds, by the pot that filled it in this plan
            public float Servings;
            public int Left;            // vessels still on the stack
        }

        public static Plan Prepare(IMealServing serving, IEnumerable<ItemSlot> mealSlots, IInventory target, PaperConditionDirectives directives)
        {
            if (serving == null || mealSlots == null || target == null || directives == null || !directives.Serve) return null;

            float want = directives.Amount.HasValue ? (float)directives.Amount.Value : DefaultServings;
            if (want <= 0) return null;
            float cap = directives.AmountMode == AmountMode.AtLeast ? float.MaxValue : want;

            List<VesselState> vessels = new List<VesselState>();
            List<int> free = new List<int>();
            for (int i = 0; i < target.Count; i++)
            {
                ItemSlot slot = target[i];
                if (slot == null) continue;
                if (slot.Empty) { free.Add(i); continue; }
                ItemStack stack = slot.Itemstack;
                if (!serving.IsVessel(stack) || serving.IsSealed(stack)) continue;
                float held = serving.Servings(stack);
                if (held >= serving.Capacity(stack) - Epsilon) continue;
                vessels.Add(new VesselState { Index = i, Stack = stack, Meal = held > 0 ? stack : null, Servings = held, Left = stack.StackSize });
            }
            if (vessels.Count == 0) return null;

            Plan plan = new Plan();
            float total = 0;

            foreach (ItemSlot mealSlot in mealSlots)
            {
                if (total >= cap - Epsilon) break;
                ItemStack meal = mealSlot?.Itemstack;
                if (meal == null || !serving.IsMeal(meal)) continue;
                float left = serving.Servings(meal);

                while (left > Epsilon && total < cap - Epsilon)
                {
                    VesselState vessel = TopUp(serving, vessels, meal) ?? Empty(vessels);
                    if (vessel == null) break;

                    int into = -1;
                    if (vessel.Left > 1)
                    {
                        // Off a stack: the filled one needs a place of its own.
                        into = FreeFor(target, free, vessel.Stack);
                        if (into < 0) { vessels.Remove(vessel); continue; }
                    }

                    float capacity = serving.Capacity(vessel.Stack);
                    float room = into < 0 ? capacity - vessel.Servings : capacity;
                    float pour = Math.Min(Math.Min(room, left), cap - total);
                    if (pour <= Epsilon) { vessels.Remove(vessel); continue; }

                    plan.Steps.Add(new Step { Meal = mealSlot, Vessel = vessel.Index, Into = into, Servings = pour });
                    total += pour;
                    left -= pour;

                    if (into < 0)
                    {
                        vessel.Meal = meal;
                        vessel.Servings += pour;
                        if (vessel.Servings >= capacity - Epsilon) vessels.Remove(vessel);
                    }
                    else
                    {
                        free.Remove(into);
                        vessel.Left--;
                        // What went into the free slot may take more later, if the dish matches.
                        if (pour < capacity - Epsilon) vessels.Add(new VesselState { Index = into, Stack = vessel.Stack, Meal = meal, Servings = pour, Left = 1 });
                    }
                }
            }

            if (plan.Steps.Count == 0) return null;
            switch (directives.AmountMode)
            {
                case AmountMode.AtMost: return plan;
                case AmountMode.AtLeast: return total >= want - Epsilon ? plan : null;
                default: return Math.Abs(total - want) <= Epsilon ? plan : null;
            }
        }

        private static VesselState TopUp(IMealServing serving, List<VesselState> vessels, ItemStack meal)
        {
            foreach (VesselState v in vessels)
            {
                if (v.Meal == null || v.Left != 1) continue;
                if (serving.SameMeal(meal, v.Meal)) return v;
            }
            return null;
        }

        private static VesselState Empty(List<VesselState> vessels)
        {
            foreach (VesselState v in vessels) if (v.Meal == null) return v;
            return null;
        }

        private static int FreeFor(IInventory target, List<int> free, ItemStack vessel)
        {
            ItemStack one = vessel.Clone();
            one.StackSize = 1;
            DummySlot probe = new DummySlot(one);
            foreach (int i in free)
            {
                if (target[i].CanHold(probe)) return i;
            }
            return -1;
        }

        public static float Execute(Plan plan, IMealServing serving, IInventory target)
        {
            if (plan == null || serving == null || target == null) return 0;
            float total = 0;

            foreach (Step step in plan.Steps)
            {
                ItemStack meal = step.Meal?.Itemstack;
                ItemSlot vesselSlot = target[step.Vessel];
                if (meal == null || vesselSlot == null || vesselSlot.Empty) continue;

                if (step.Into < 0)
                {
                    if (!serving.Pour(vesselSlot, meal, step.Servings)) continue;
                }
                else
                {
                    ItemStack one = vesselSlot.Itemstack.Clone();
                    one.StackSize = 1;
                    DummySlot bowl = new DummySlot(one);
                    if (!serving.Pour(bowl, meal, step.Servings)) continue;
                    vesselSlot.TakeOut(1);
                    vesselSlot.MarkDirty();
                    target[step.Into].Itemstack = bowl.Itemstack;
                    target[step.Into].MarkDirty();
                }

                serving.Take(step.Meal, step.Servings);
                total += step.Servings;
            }

            return total;
        }
    }

    /// <summary>The game's own serving: the pot pours as it does from the player's hand.</summary>
    public sealed class WorldMealServing : IMealServing
    {
        private readonly IWorldAccessor world;

        public WorldMealServing(IWorldAccessor world) { this.world = world; }

        public bool IsMeal(ItemStack stack)
            => stack?.Collectible is BlockCookedContainerBase pot && pot.GetQuantityServings(world, stack) > 0;

        public bool IsVessel(ItemStack stack)
            => stack?.Collectible?.Attributes?["mealContainer"].AsBool(false) == true
               && stack.Collectible.Attributes["mealBlockCode"].AsString(null) != null;

        public bool IsSealed(ItemStack stack) => stack?.Attributes?.GetBool("sealed", false) == true;

        public float Servings(ItemStack stack)
        {
            if (stack?.Collectible is IBlockMealContainer meal) return meal.GetQuantityServings(world, stack);
            return (float)(stack?.Attributes?.GetDecimal("quantityServings", 0) ?? 0);
        }

        public float Capacity(ItemStack stack) => stack?.Collectible?.Attributes?["servingCapacity"].AsFloat(1) ?? 1;

        public bool SameMeal(ItemStack a, ItemStack b)
        {
            if (a?.Collectible is not IBlockMealContainer ma || b?.Collectible is not IBlockMealContainer mb) return false;
            if (!string.Equals(ma.GetRecipeCode(world, a), mb.GetRecipeCode(world, b), StringComparison.Ordinal)) return false;

            ItemStack[] ca = ma.GetNonEmptyContents(world, a) ?? Array.Empty<ItemStack>();
            ItemStack[] cb = mb.GetNonEmptyContents(world, b) ?? Array.Empty<ItemStack>();
            if (ca.Length != cb.Length) return false;
            for (int i = 0; i < ca.Length; i++)
            {
                if (!ca[i].Equals(world, cb[i], GlobalConstants.IgnoredStackAttributes)) return false;
            }
            return true;
        }

        public bool Pour(ItemSlot vesselSlot, ItemStack meal, float servings)
        {
            if (meal?.Collectible is not BlockCookedContainerBase pot) return false;

            // A pot with exactly that many servings, so the game pours no more than asked.
            ItemStack measure = meal.Clone();
            pot.SetQuantityServings(world, measure, servings);
            return pot.ServeIntoStack(vesselSlot, new DummySlot(measure), world);
        }

        public void Take(ItemSlot mealSlot, float servings)
        {
            ItemStack meal = mealSlot?.Itemstack;
            if (meal?.Collectible is not BlockCookedContainerBase pot) return;

            float left = pot.GetQuantityServings(world, meal) - servings;
            if (left > Epsilon)
            {
                pot.SetQuantityServings(world, meal, left);
                meal.Attributes.RemoveAttribute("sealed");
            }
            else
            {
                string emptied = pot.Attributes?["emptiedBlockCode"].AsString(null);
                Block empty = emptied == null ? null : world.GetBlock(new AssetLocation(emptied));
                if (empty != null) mealSlot.Itemstack = new ItemStack(empty, 1);
                else
                {
                    pot.SetQuantityServings(world, meal, 0);
                    meal.Attributes.RemoveAttribute("sealed");
                }
            }
            mealSlot.MarkDirty();
        }

        private const float Epsilon = 0.001f;
    }
}
