using System.Collections.Generic;
using SignalsLink.src.signals.managedchute.transporting;

namespace SignalsLink.src.signals.link
{
    /// <summary>One junction the head of a sorting bus may offer its cargo to.</summary>
    public interface ISortStop
    {
        /// <summary>False for a junction that cannot take part this tick: no paper, no host, a shut door.</summary>
        bool Ready { get; }

        /// <summary>One attempt to carry something from the head into this junction's host.</summary>
        TransferOperationResult TryMove();
    }

    /// <summary>
    /// The one rule of a sorting bus: the stops are tried in line order and the first that takes
    /// something ends the tick. A stop whose paper refuses what is offered, or whose host is full,
    /// is passed over and the next one is asked - which is what makes a last stop with a paper of
    /// <c>*</c> the overflow. When none takes anything, nothing leaves the head.
    /// </summary>
    public static class SortBus
    {
        /// <returns>The index of the stop that took something, or -1.</returns>
        public static int Dispatch(IReadOnlyList<ISortStop> stops, out TransferOperationResult result)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                if (!stops[i].Ready) continue;

                result = stops[i].TryMove();
                if (result.Success) return i;
            }

            result = TransferOperationResult.None;
            return -1;
        }
    }
}
