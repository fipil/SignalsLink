using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SignalsLink.src.signals.managedchute.transporting;
using SignalsLink.src.signals.paperConditions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace SignalsLink.Tests
{
    /// <summary>
    /// `serve`: servings out of a pot in the source into bowls and crocks in the target. The game's
    /// pouring is behind <see cref="IMealServing"/>; here a table of hand-built pots and vessels
    /// stands in for it, so these test the choosing and the counting, not the game.
    /// </summary>
    public class ServeFillTests
    {
        private static readonly ICoreAPI Api = DispatchProxy.Create<ICoreAPI, ServerTransferRegressionTests.NullApi>();

        // ------------------------------------------------------------------ reading it

        [Fact]
        public void The_directive_is_read_and_stands_with_amount_and_source()
        {
            PaperConditionDirectives d = Directives("game:claypot-*\nserve\namount 4\nsource 2\n");
            Assert.True(d.Serve);
            Assert.Equal(4, d.Amount);
            Assert.Equal(2, d.SourceSlot);
        }

        [Fact]
        public void A_bare_serve_is_a_block_and_needs_no_selector()
        {
            CompiledConditions compiled = PaperConditionsParser.Parse("serve\n");
            Assert.True(Assert.Single(compiled.Blocks).Directives.Serve);
            Assert.DoesNotContain(BlockBehaviorPaperConditions.FindErrors("serve\n", new Host()), e => e.Reason == "noselector");
        }

        [Theory]
        [InlineData("serve 2")]
        [InlineData("serve all")]
        public void A_serve_line_with_more_on_it_is_a_paper_error(string line)
        {
            Assert.Contains(Errors(line + "\n"), e => e.Reason == "serve");
        }

        [Theory]
        [InlineData("serve\nkeep 3\n")]
        [InlineData("serve\ntarget 2\n")]
        [InlineData("serve\ntarget ground\n")]
        [InlineData("serve\ndo seal\n")]
        [InlineData("serve\noutput 3\n")]
        [InlineData("serve\nrecipe game:paper-parchment\n")]
        public void Serve_does_not_mix_with_what_says_where_a_stack_goes(string paper)
        {
            Assert.Contains(Errors(paper), e => e.Reason == "servealone");
            Assert.DoesNotContain(PaperConditionsParser.Parse(paper).Blocks, b => b.Directives.Serve);
        }

        // ------------------------------------------------------------------ pouring

        [Fact]
        public void One_serving_goes_into_a_single_bowl_where_it_lies()
        {
            var source = Quiet(2, Pot("soup", 6));
            var target = Quiet(3, Bowl());

            Assert.Equal(1, Serve("serve\n", source, target));

            Assert.Equal(1, Servings(target[0]));
            Assert.Equal("soup", Dish(target[0]));
            Assert.Equal(5, Servings(source[0]));
        }

        [Fact]
        public void Amount_is_servings_and_a_crock_takes_them_all()
        {
            var source = Quiet(2, Pot("soup", 6));
            var target = Quiet(3, Crock());

            Assert.Equal(4, Serve("serve\namount 4\n", source, target));

            Assert.Equal(4, Servings(target[0]));
            Assert.Equal(2, Servings(source[0]));
        }

        [Fact]
        public void Bowls_come_off_the_stack_one_by_one_into_free_slots_and_the_last_fills_in_place()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(4, Bowl(3));

            Assert.Equal(3, Serve("serve\namount 3\n", source, target));

            Assert.Equal(new[] { "bowl:soup:1", "bowl:soup:1", "bowl:soup:1", "" }, Picture(target));
            Assert.Equal(3, Servings(source[0]));
        }

        [Fact]
        public void A_bowl_off_a_stack_with_no_free_slot_cannot_be_served()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(1, Bowl(3));

            Assert.Equal(0, Serve("serve\n", source, target));
            Assert.Equal(6, Servings(source[0]));
        }

        [Fact]
        public void An_exact_amount_is_all_or_nothing()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(3, Bowl(), Bowl());

            Assert.Equal(0, Serve("serve\namount 3\n", source, target));
            Assert.Equal(6, Servings(source[0]));
            Assert.Equal(0, Servings(target[0]));
        }

        [Fact]
        public void At_most_takes_what_the_vessels_hold()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(3, Bowl(), Bowl());

            Assert.Equal(2, Serve("serve\namount 3-\n", source, target));
            Assert.Equal(4, Servings(source[0]));
        }

        [Fact]
        public void At_least_keeps_pouring_while_there_is_room()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(3, Crock(), Bowl());

            Assert.Equal(5, Serve("serve\namount 2+\n", source, target));
            Assert.Equal(1, Servings(source[0]));
        }

        [Fact]
        public void A_crock_with_the_same_dish_is_topped_up_before_an_empty_vessel()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(3, Bowl(), Crock("soup", 2));

            Assert.Equal(2, Serve("serve\namount 2\n", source, target));

            Assert.Equal(0, Servings(target[0]));
            Assert.Equal(4, Servings(target[1]));
        }

        [Fact]
        public void A_crock_with_another_dish_or_a_seal_is_left_alone()
        {
            var source = Quiet(1, Pot("soup", 6));
            var target = Quiet(3, Crock("porridge", 2), Sealed(Crock("soup", 1)));

            Assert.Equal(0, Serve("serve\n", source, target));
            Assert.Equal(2, Servings(target[0]));
            Assert.Equal(1, Servings(target[1]));
        }

        [Fact]
        public void A_second_pot_finishes_what_the_first_started_when_the_dish_matches()
        {
            var source = Quiet(2, Pot("soup", 1), Pot("soup", 3));
            var target = Quiet(2, Crock());

            Assert.Equal(4, Serve("serve\namount 4\n", source, target));

            Assert.Equal(4, Servings(target[0]));
            Assert.Equal("emptypot", source[0].Itemstack.Collectible.Code.Path);
            Assert.Equal(0, Servings(source[1]));
        }

        [Fact]
        public void An_emptied_pot_becomes_an_empty_one()
        {
            var source = Quiet(1, Pot("soup", 1));
            var target = Quiet(1, Bowl());

            Assert.Equal(1, Serve("serve\n", source, target));
            Assert.Equal("emptypot", source[0].Itemstack.Collectible.Code.Path);
        }

        [Fact]
        public void The_block_conditions_pick_the_pot()
        {
            var source = Quiet(2, Pot("porridge", 6), Pot("soup", 6));
            var target = Quiet(1, Bowl());

            Assert.Equal(1, Serve("game:pot\nrecipeCode=soup\nserve\n", source, target));

            Assert.Equal("soup", Dish(target[0]));
            Assert.Equal(6, Servings(source[0]));
            Assert.Equal(5, Servings(source[1]));
        }

        [Fact]
        public void Nothing_in_the_source_but_pots_is_served_from()
        {
            var source = Quiet(2, Stack("firewood", 8));
            var target = Quiet(1, Bowl());

            Assert.Equal(0, Serve("serve\n", source, target));
            Assert.Equal(8, source[0].StackSize);
        }

        [Fact]
        public void A_serve_block_falls_through_to_the_block_below_it()
        {
            var source = Quiet(2, Pot("soup", 6), Stack("firewood", 8));
            var target = Quiet(2);

            // No vessel anywhere: the serve block does no work, the firewood block carries.
            var transfer = Transfer("serve\n\ngame:firewood\namount 8\n", source, target);
            Assert.Equal(8, transfer.TryMove(Op()).MovedAmount);
            Assert.Equal(6, Servings(source[0]));
        }

        // ------------------------------------------------------------------ helpers

        private static float Serve(string paper, IInventory source, IInventory target)
            => (float)Transfer(paper, source, target).TryMove(Op()).MovedAmount;

        private static InventoryToInventoryTransfer Transfer(string paper, IInventory source, IInventory target)
            => new InventoryToInventoryTransfer(Api, source, target, null, 0, 0, Eval(paper))
            {
                Serving = new TableServing(),
                TargetIsCrate = false,
            };

        private static ItemStackMoveOperation Op() => new(null, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, 1);

        private static string[] Picture(IInventory inventory)
            => Enumerable.Range(0, inventory.Count).Select(i => inventory[i].Empty ? ""
                : inventory[i].Itemstack.Collectible.Code.Path + ":" + (Dish(inventory[i]) ?? "") + ":" + inventory[i].StackSize).ToArray();

        private static float Servings(ItemSlot slot) => slot.Itemstack?.Attributes.GetFloat("quantityServings", 0) ?? 0;
        private static string Dish(ItemSlot slot) => slot.Itemstack?.Attributes.GetString("recipeCode");

        /// <summary>A model of the game's pots and vessels: a pot pours, a vessel takes up to its capacity.</summary>
        private sealed class TableServing : IMealServing
        {
            public bool IsMeal(ItemStack stack) => stack.Collectible.Code.Path == "pot" && Servings(stack) > 0;
            public bool IsVessel(ItemStack stack) => stack.Collectible.Code.Path is "bowl" or "crock";
            public bool IsSealed(ItemStack stack) => stack.Attributes.GetBool("sealed", false);
            public float Servings(ItemStack stack) => stack.Attributes.GetFloat("quantityServings", 0);
            public float Capacity(ItemStack stack) => stack.Collectible.Code.Path == "crock" ? 4 : 1;
            public bool SameMeal(ItemStack a, ItemStack b) => a.Attributes.GetString("recipeCode") == b.Attributes.GetString("recipeCode");

            public bool Pour(ItemSlot vesselSlot, ItemStack meal, float servings)
            {
                ItemStack vessel = vesselSlot.Itemstack;
                if (vessel.StackSize != 1) return false;
                float held = Servings(vessel);
                if (held > 0 && !SameMeal(meal, vessel)) return false;
                if (held + servings > Capacity(vessel) + 0.001f) return false;
                vessel.Attributes.SetString("recipeCode", meal.Attributes.GetString("recipeCode"));
                vessel.Attributes.SetFloat("quantityServings", held + servings);
                vesselSlot.MarkDirty();
                return true;
            }

            public void Take(ItemSlot mealSlot, float servings)
            {
                float left = Servings(mealSlot.Itemstack) - servings;
                if (left > 0.001f) mealSlot.Itemstack.Attributes.SetFloat("quantityServings", left);
                else mealSlot.Itemstack = Stack("emptypot");
                mealSlot.MarkDirty();
            }
        }

        private static ItemStack Pot(string dish, float servings)
        {
            ItemStack pot = Stack("pot");
            pot.Attributes.SetString("recipeCode", dish);
            pot.Attributes.SetFloat("quantityServings", servings);
            return pot;
        }

        private static ItemStack Bowl(int count = 1) => Stack("bowl", count);

        private static ItemStack Crock(string dish = null, float servings = 0)
        {
            ItemStack crock = Stack("crock");
            if (dish != null)
            {
                crock.Attributes.SetString("recipeCode", dish);
                crock.Attributes.SetFloat("quantityServings", servings);
            }
            return crock;
        }

        private static ItemStack Sealed(ItemStack crock) { crock.Attributes.SetBool("sealed", true); return crock; }

        private sealed class CodeItem : Item
        {
            public override bool Equals(ItemStack thisStack, ItemStack otherStack, params string[] ignoreAttributeSubTrees)
                => otherStack?.Collectible?.Code != null && thisStack.Collectible.Code.Equals(otherStack.Collectible.Code);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CodeItem> items = new();

        private static ItemStack Stack(string code, int size = 1)
        {
            CodeItem item = items.GetOrAdd(code, c => new CodeItem { Code = new AssetLocation("game", c), MaxStackSize = 64 });
            return new ItemStack(item, size) { Attributes = new TreeAttribute() };
        }

        private sealed class QuietInventory : InventoryGeneric
        {
            public QuietInventory(int n) : base(n, "test-serve", null, (i, inv) => new QuietSlot(inv)) { }
            public override void DidModifyItemSlot(ItemSlot s, ItemStack extracted = null) { }
        }
        private sealed class QuietSlot : ItemSlot
        {
            public QuietSlot(InventoryBase inv) : base(inv) { }
            public override void OnItemSlotModified(ItemStack s) { }
            public override void MarkDirty() { }
        }

        private static QuietInventory Quiet(int slots, params ItemStack[] stacks)
        {
            var inv = new QuietInventory(slots);
            for (int i = 0; i < stacks.Length && i < slots; i++) inv[i].Itemstack = stacks[i];
            return inv;
        }

        private static PaperConditionsEvaluator Eval(string paper)
        {
            var evaluator = new PaperConditionsEvaluator();
            evaluator.SetConditionsText(paper);
            return evaluator;
        }

        private static PaperConditionDirectives Directives(string paper)
            => Assert.Single(PaperConditionsParser.Parse(paper).Blocks).Directives;

        private static IReadOnlyList<PaperConditionError> Errors(string paper)
        {
            var errors = new List<PaperConditionError>();
            PaperConditionsParser.Parse(paper, errors);
            return errors;
        }

        private sealed class Host : IPaperConditionsHost
        {
            public string ConditionsText { get; set; }
            public int SignalInputsCount => 4;
            public bool SupportsGates => true;
        }
    }
}
