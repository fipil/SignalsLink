using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace SignalsLink.YTT.src.trainname
{
    /// <summary>
    /// The wrench on a locomotive: its name, who owns it, and - for the owner - a field to change
    /// it. Anyone else only reads.
    /// </summary>
    public class GuiDialogTrainName : GuiDialog
    {
        private const string InputKey = "name";

        private readonly Action<TrainNameSetPacket> send;
        private TrainNameOpenPacket shown = new TrainNameOpenPacket();

        public GuiDialogTrainName(ICoreClientAPI capi, Action<TrainNameSetPacket> send) : base(capi)
        {
            this.send = send;
        }

        public override string ToggleKeyCombinationCode => null;

        public void Show(TrainNameOpenPacket packet)
        {
            shown = packet ?? new TrainNameOpenPacket();

            Compose();
            if (!IsOpened()) TryOpen();
        }

        private void Compose()
        {
            const int Pad = 12;
            const int Width = 440;
            int top = 40;
            bool named = !string.IsNullOrEmpty(shown.Name);

            ElementBounds label = ElementBounds.Fixed(Pad, top, Width - 2 * Pad, 22);
            ElementBounds input = ElementBounds.Fixed(Pad, top + 26, Width - 2 * Pad, 30);
            ElementBounds ownerText = ElementBounds.Fixed(Pad, top + 68, Width - 2 * Pad, 44);
            ElementBounds hint = ElementBounds.Fixed(Pad, top + 114, Width - 2 * Pad, 48);
            ElementBounds save = ElementBounds.Fixed(Pad, top + 168, 160, 30);
            ElementBounds clear = ElementBounds.Fixed(Pad + 170, top + 168, 180, 30);
            ElementBounds inner = ElementBounds.Fixed(0, 0, Width, shown.CanEdit ? top + 210 : top + 168);

            ElementBounds outer = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            outer.BothSizing = ElementSizing.FitToChildren;
            outer.WithChildren(inner);

            string owner = !shown.CanEdit ? Lang.Get("signalslinkytt:trainname-readonly", shown.OwnerName)
                : !string.IsNullOrEmpty(shown.OwnerName) ? Lang.Get("signalslinkytt:trainname-owner", shown.OwnerName)
                : Lang.Get("signalslinkytt:trainname-noowner");

            GuiComposer composer = capi.Gui.CreateCompo("signalslinkytt-trainname", outer)
                .AddShadedDialogBG(inner)
                .AddDialogTitleBar(Lang.Get("signalslinkytt:trainname-title"), () => TryClose())
                .BeginChildElements(inner)
                    .AddStaticText(Lang.Get("signalslinkytt:trainname-label"), CairoFont.WhiteSmallText(), label);

            if (shown.CanEdit)
            {
                composer.AddTextInput(input, null, CairoFont.WhiteSmallText(), InputKey);
            }
            else
            {
                composer.AddStaticText(named ? shown.Name : "-", CairoFont.WhiteMediumText(), input);
            }

            composer
                .AddStaticText(owner, CairoFont.WhiteSmallText(), ownerText)
                .AddStaticText(Lang.Get("signalslinkytt:trainname-hint"), CairoFont.WhiteDetailText(), hint);

            if (shown.CanEdit)
            {
                composer.AddSmallButton(Lang.Get("signalslinkytt:trainname-save"), OnSave, save);
                if (named) composer.AddSmallButton(Lang.Get("signalslinkytt:trainname-clear"), OnClear, clear);
            }

            SingleComposer = composer.EndChildElements().Compose();

            if (shown.CanEdit) SingleComposer.GetTextInput(InputKey).SetValue(shown.Name ?? "");
        }

        private bool OnSave()
        {
            string name = SingleComposer.GetTextInput(InputKey)?.GetText() ?? "";

            send?.Invoke(new TrainNameSetPacket { LocomotiveId = shown.LocomotiveId, Name = name });
            TryClose();
            return true;
        }

        private bool OnClear()
        {
            send?.Invoke(new TrainNameSetPacket { LocomotiveId = shown.LocomotiveId, Name = "" });
            TryClose();
            return true;
        }
    }
}
