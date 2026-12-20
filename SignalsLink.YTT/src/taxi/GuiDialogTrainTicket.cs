using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace SignalsLink.YTT.src.taxi
{
    /// <summary>
    /// The ticket's dialog: a switch to wait at the destination, the stations as a scrolling list
    /// in alphabetical order, and a button to go; during a ride two more, to stop here with or
    /// without waiting; on a train waiting for its holder one to let it go. Escape or the cross
    /// closes it and nothing happens. On a server divided into regions the list holds the
    /// player's own region first; "More" adds the rest, each with its region's name in front.
    /// </summary>
    public class GuiDialogTrainTicket : GuiDialog
    {
        private const int Pad = 12;
        private const int Width = 460;
        private const int RowHeight = 28;
        private const int VisibleRows = 10;
        private const int ScrollbarWidth = 20;

        private readonly Action<TaxiOrderPacket> order;
        private readonly Action<TaxiStopPacket> stop;
        private readonly Action<TaxiReleasePacket> release;

        private TaxiStationsPacket data = new TaxiStationsPacket();
        private int selected = -1;
        private bool wait;
        private bool expanded;
        private ElementBounds rows;

        /// <summary>The station index behind each row shown.</summary>
        private readonly List<int> shown = new List<int>();

        public GuiDialogTrainTicket(ICoreClientAPI capi, Action<TaxiOrderPacket> order, Action<TaxiStopPacket> stop, Action<TaxiReleasePacket> release) : base(capi)
        {
            this.order = order;
            this.stop = stop;
            this.release = release;
        }

        public override string ToggleKeyCombinationCode => null;

        /// <summary>
        /// An answer from the server: show it, opening the dialog if need be. While the dialog is
        /// open, a second answer (the reachable stations once the other mod knows them) must not
        /// undo what the player did: their pick stays picked, by hash, and the list stays where
        /// they scrolled it.
        /// </summary>
        public void Show(TaxiStationsPacket packet)
        {
            bool refresh = IsOpened();
            bool hasPick = refresh && selected >= 0 && selected < data.Hashes.Length;
            long picked = hasPick ? data.Hashes[selected] : 0;

            data = packet ?? new TaxiStationsPacket();

            if (refresh)
            {
                selected = hasPick ? Array.IndexOf(data.Hashes, picked) : -1;
                if (selected < 0 && data.HasRide) selected = Array.IndexOf(data.Hashes, data.ActiveHash);
            }
            else
            {
                wait = data.ActiveWait;
                selected = data.HasRide ? Array.IndexOf(data.Hashes, data.ActiveHash) : -1;
                scroll = -1;
                expanded = false;
            }

            Compose();
            if (!IsOpened()) TryOpen();
        }

        private void Compose()
        {
            // Taken before anything else: the scrollbar's SetHeights below reports position 0 through
            // OnScroll, which would overwrite the place to go back to.
            float scrollTo = scroll;

            List<int> away = Arrange();

            int top = 40;
            int listWidth = Width - 2 * Pad - ScrollbarWidth - 4;
            int listHeight = RowHeight * VisibleRows;
            int count = Math.Max(1, shown.Count);
            int contentHeight = Math.Max(listHeight, RowHeight * count);

            ElementBounds status = ElementBounds.Fixed(Pad, top, Width - 2 * Pad, 44);
            ElementBounds switchBounds = ElementBounds.Fixed(Pad, top + 54, 30, 22);
            ElementBounds switchLabel = ElementBounds.Fixed(Pad + 38, top + 57, Width - 2 * Pad - 38, 24);
            ElementBounds listLabel = ElementBounds.Fixed(Pad, top + 92, Width - 2 * Pad - 120, 24);
            ElementBounds more = ElementBounds.Fixed(Width - Pad - 110, top + 86, 110, 26);
            ElementBounds clip = ElementBounds.Fixed(Pad, top + 118, listWidth, listHeight);
            ElementBounds scrollbar = ElementBounds.Fixed(Pad + listWidth + 4, top + 118, ScrollbarWidth, listHeight);
            int buttons = top + 118 + listHeight + 16;
            ElementBounds go = ElementBounds.Fixed(Pad, buttons, 120, 30);
            ElementBounds stopHere = ElementBounds.Fixed(Pad + 130, buttons, 130, 30);
            ElementBounds stopWait = ElementBounds.Fixed(Pad + 270, buttons, 166, 30);
            ElementBounds inner = ElementBounds.Fixed(0, 0, Width, buttons + 44);

            ElementBounds outer = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            outer.BothSizing = ElementSizing.FitToChildren;
            outer.WithChildren(inner);

            rows = ElementBounds.Fixed(0, 0, listWidth, contentHeight);

            GuiComposer composer = capi.Gui.CreateCompo("signalslinkytt-ticket", outer)
                .AddShadedDialogBG(inner)
                .AddDialogTitleBar(Lang.Get("signalslinkytt:ticket-title"), () => TryClose())
                .BeginChildElements(inner)
                    .AddStaticText(StatusText(), CairoFont.WhiteSmallText(), status)
                    .AddSwitch(v => wait = v, switchBounds, "wait")
                    .AddStaticText(Lang.Get("signalslinkytt:ticket-wait"), CairoFont.WhiteSmallText(), switchLabel)
                    .AddStaticText(Lang.Get("signalslinkytt:ticket-pick"), CairoFont.WhiteSmallText(), listLabel)
                    .AddInset(clip, 3)
                    .BeginClip(clip)
                        .BeginChildElements(rows);

            if (data.Names.Length == 0)
            {
                composer.AddStaticText(Lang.Get("signalslinkytt:ticket-nostations"), CairoFont.WhiteSmallText(),
                    ElementBounds.Fixed(6, 4, listWidth - 12, RowHeight));
            }

            // A plain list, not a column of buttons: left-aligned text, a stripe behind the chosen
            // row, and an invisible button under each row to take the click. Everything in a row is
            // an interactive element: static ones are baked into the dialog and neither scroll nor clip.
            // The button comes first, as the first element under the mouse swallows the click.
            CairoFont plain = CairoFont.WhiteSmallText();

            for (int i = 0; i < shown.Count; i++)
            {
                int index = shown[i];
                ElementBounds row = ElementBounds.Fixed(0, i * RowHeight, listWidth, RowHeight);

                composer.AddSmallButton("", () => Select(index), row, EnumButtonStyle.None, "row" + i);

                if (index == selected) composer.AddRowHighlight(ElementBounds.Fixed(0, i * RowHeight, listWidth, RowHeight));

                composer.AddDynamicText(Label(index, away.Contains(index)), plain, ElementBounds.Fixed(8, i * RowHeight + 5, listWidth - 16, RowHeight));
            }

            composer
                        .EndChildElements()
                    .EndClip()
                    .AddVerticalScrollbar(OnScroll, scrollbar, "scrollbar")
                    .AddSmallButton(Lang.Get("signalslinkytt:ticket-go"), OnGo, go);

            if (away.Count > 0)
            {
                composer.AddSmallButton(expanded ? Lang.Get("signalslinkytt:ticket-less") : Lang.Get("signalslinkytt:ticket-more", away.Count), OnMore, more);
            }

            if (data.HasRide)
            {
                composer
                    .AddSmallButton(Lang.Get("signalslinkytt:ticket-stop"), () => OnStop(false), stopHere)
                    .AddSmallButton(Lang.Get("signalslinkytt:ticket-stopwait"), () => OnStop(true), stopWait);
            }
            else if (data.CanRelease)
            {
                composer.AddSmallButton(Lang.Get("signalslinkytt:ticket-release"), OnRelease, stopHere);
            }

            SingleComposer = composer.EndChildElements().Compose();

            SingleComposer.GetSwitch("wait").SetValue(wait);
            SingleComposer.GetScrollbar("scrollbar").SetHeights(listHeight, contentHeight);

            // Back where the list was, or to the current destination when it would be out of view.
            int selectedRow = shown.IndexOf(selected);
            if (scrollTo < 0 && selectedRow > VisibleRows - 1) scrollTo = (selectedRow - VisibleRows / 2) * RowHeight;

            if (scrollTo > 0)
            {
                float value = Math.Min(Math.Max(0, contentHeight - listHeight), scrollTo);
                SingleComposer.GetScrollbar("scrollbar").CurrentYPosition = value;
                OnScroll(value);
            }
        }

        /// <summary>
        /// Which stations to show, in which order: the player's own region first, as the server
        /// sorted them; the rest, sorted by their label, only when expanded. Ground in no region is
        /// a region of its own ("outside"), for stations and the player alike. Without any regions
        /// everything is home. Returns the stations of other regions.
        /// </summary>
        private List<int> Arrange()
        {
            List<int> away = new List<int>();
            shown.Clear();

            bool filter = data.Regions.Length == data.Names.Length;

            for (int i = 0; i < data.Names.Length; i++)
            {
                string region = filter ? data.Regions[i] ?? "" : "";
                if (!filter || region == (data.PlayerRegion ?? "")) shown.Add(i);
                else away.Add(i);
            }

            // The pick must stay in view, wherever it is.
            if (selected >= 0 && away.Contains(selected)) expanded = true;

            away.Sort((a, b) => string.Compare(Label(a, true), Label(b, true), StringComparison.CurrentCultureIgnoreCase));
            if (expanded) shown.AddRange(away);

            return away;
        }

        private string Label(int index, bool withRegion)
        {
            if (!withRegion) return data.Names[index];

            string region = data.Regions[index];
            if (string.IsNullOrEmpty(region)) region = Lang.Get("signalslinkytt:ticket-region-none");

            return Lang.Get("signalslinkytt:ticket-region-station", region, data.Names[index]);
        }

        private bool OnMore()
        {
            expanded = !expanded;
            scroll = SingleComposer?.GetScrollbar("scrollbar")?.CurrentYPosition ?? 0;
            Compose();
            return true;
        }

        /// <summary>Negative until the list has been scrolled: then the first compose picks the place.</summary>
        private float scroll = -1;

        /// <summary>A click on a row: remember it and redraw the list with that row highlighted.</summary>
        private bool Select(int index)
        {
            selected = index;
            scroll = SingleComposer?.GetScrollbar("scrollbar")?.CurrentYPosition ?? 0;
            Compose();
            return true;
        }

        private void OnScroll(float value)
        {
            if (rows == null) return;

            scroll = value;
            rows.fixedY = -value;
            rows.CalcWorldBounds();
        }

        private string StatusText()
        {
            string reach = data.Reach switch
            {
                1 => Lang.Get("signalslinkytt:ticket-status-pending"),
                2 => Lang.Get("signalslinkytt:ticket-status-unavailable"),
                _ => Lang.Get("signalslinkytt:ticket-status-ready"),
            };

            return data.HasRide ? Lang.Get("signalslinkytt:ticket-status-ride", data.ActiveName) + "\n" + reach : reach;
        }

        private bool OnGo()
        {
            if (selected < 0 || selected >= data.Hashes.Length) return true;

            order?.Invoke(new TaxiOrderPacket
            {
                LocomotiveId = data.LocomotiveId,
                Hash = data.Hashes[selected],
                Dimension = data.Dimensions[selected],
                Wait = wait,
            });

            TryClose();
            return true;
        }

        private bool OnStop(bool andWait)
        {
            stop?.Invoke(new TaxiStopPacket { LocomotiveId = data.LocomotiveId, Wait = andWait });
            TryClose();
            return true;
        }

        private bool OnRelease()
        {
            release?.Invoke(new TaxiReleasePacket { LocomotiveId = data.LocomotiveId });
            TryClose();
            return true;
        }
    }
}
