using SignalsLink.src.signals.cargo;
using SignalsLink.YTT.src.train;
using SignalsLink.YTT.src.trainname;

namespace SignalsLink.Tests
{
    /// <summary>
    /// A locomotive's name, as a header addresses it: `unload train #Expres`. The name has to be
    /// something a header can carry in one token, and the match has to forgive case, because a
    /// paper is typed and a name is typed, and nobody types the same way twice.
    /// </summary>
    public class TrainNameTests
    {
        [Theory]
        [InlineData("Expres")]
        [InlineData("Fipil-1")]
        [InlineData("uhli_2.den")]
        [InlineData("Příbram")]
        public void Letters_digits_and_a_few_marks_make_a_name(string name)
        {
            Assert.True(TrainName.IsValid(name));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("two words")]
        [InlineData("#tag")]
        [InlineData("any*")]
        [InlineData("a-name-that-is-far-too-long-for-anybody")]
        public void Spaces_marks_and_length_are_refused(string name)
        {
            Assert.False(TrainName.IsValid(name));
        }

        [Fact]
        public void A_pattern_may_end_with_one_star()
        {
            Assert.True(TrainName.IsValidPattern("Fipil-*"));
            Assert.True(TrainName.IsValidPattern("*"));
            Assert.False(TrainName.IsValidPattern("Fi*pil"));
            Assert.False(TrainName.IsValidPattern("**"));
        }

        [Fact]
        public void Case_does_not_count()
        {
            Assert.True(TrainName.Matches("expres", "Expres"));
            Assert.True(TrainName.Matches("EXPRES", "expres"));
            Assert.False(TrainName.Matches("expres", "expres1"));
        }

        [Fact]
        public void A_star_matches_every_name_with_that_beginning()
        {
            Assert.True(TrainName.Matches("fipil-*", "Fipil-1"));
            Assert.True(TrainName.Matches("fipil-*", "fipil-uhli"));
            Assert.True(TrainName.Matches("*", "anything"));
            Assert.False(TrainName.Matches("fipil-*", "fipil"));
            Assert.False(TrainName.Matches("*", ""));
        }

        [Fact]
        public void The_header_carries_the_name_after_a_hash()
        {
            TrainCargoHolderFinder finder = new TrainCargoHolderFinder();

            Assert.True(finder.TryParseHeader(new[] { "north", "#Expres", "boxcar" }, null, out ICargoSelector selector));

            TrainSelector train = Assert.IsType<TrainSelector>(selector);
            Assert.Equal("Expres", train.Name);
            Assert.Equal(TrainVehicleKind.Boxcar, train.Kind);
        }

        [Fact]
        public void A_header_without_a_hash_names_no_train()
        {
            TrainCargoHolderFinder finder = new TrainCargoHolderFinder();

            Assert.True(finder.TryParseHeader(new[] { "boxcar" }, null, out ICargoSelector selector));
            Assert.Null(((TrainSelector)selector).Name);
        }

        [Theory]
        [InlineData("#")]
        [InlineData("#two words")]
        [InlineData("#a*b")]
        public void A_bad_name_is_a_header_error(string token)
        {
            TrainCargoHolderFinder finder = new TrainCargoHolderFinder();

            Assert.False(finder.TryParseHeader(new[] { token }, null, out _));
        }
    }
}
