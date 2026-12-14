using System;
using Vintagestory.API.Client;

namespace Enhanced_Handbook
{
    /// <summary>
    /// The small menu the handbook's "Category" button opens: create a new tab, or modify or
    /// delete the tab that is open. Modify and Delete are greyed out when the open tab isn't
    /// one of the player's own (vanilla tabs, the auto-built tabs, or a group view).
    /// </summary>
    internal sealed class CategoryMenuDialog : GuiDialogGeneric
    {
        private const string DialogKey = "handbookcategories-categorymenu";
        private const string CreateButtonKey = "handbookcategories-categorymenu-create";
        private const string ModifyButtonKey = "handbookcategories-categorymenu-modify";
        private const string DeleteButtonKey = "handbookcategories-categorymenu-delete";
        private const double ButtonWidth = 240.0;
        private const double ButtonHeight = 30.0;
        private const double ButtonSpacing = 8.0;

        private readonly string currentTabName;
        private readonly bool canEditCurrent;
        private readonly Action onCreate;
        private readonly Action onModify;
        private readonly Action onDelete;

        public override double DrawOrder => 2.5;

        public override double InputOrder => 0.1;

        internal CategoryMenuDialog(
            ICoreClientAPI capi,
            string currentTabName,
            bool canEditCurrent,
            Action onCreate,
            Action onModify,
            Action onDelete)
            : base(HandbookCategoryManager.GetCategoryMenuTitle(), capi)
        {
            this.currentTabName = currentTabName;
            this.canEditCurrent = canEditCurrent;
            this.onCreate = onCreate;
            this.onModify = onModify;
            this.onDelete = onDelete;
            ComposeDialog();
        }

        private void ComposeDialog()
        {
            SingleComposer?.Dispose();

            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog
                .WithAlignment(EnumDialogArea.CenterMiddle)
                .WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0.0);

            ElementBounds backgroundBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            backgroundBounds.BothSizing = ElementSizing.FitToChildren;

            const double contentTopPadding = 18.0;
            string subtitle = canEditCurrent && !string.IsNullOrWhiteSpace(currentTabName)
                ? string.Format(HandbookCategoryManager.GetCategoryMenuCurrentTabText(), currentTabName)
                : HandbookCategoryManager.GetCategoryMenuNoEditableTabText();

            CairoFont subtitleFont = CairoFont.WhiteSmallText();
            ElementBounds subtitleBounds = ElementBounds.Fixed(0.0, contentTopPadding, ButtonWidth, 0.0);
            double subtitleHeight = new TextDrawUtil().GetMultilineTextHeight(subtitleFont, subtitle, subtitleBounds.fixedWidth);
            subtitleBounds.fixedHeight = Math.Max(20.0, subtitleHeight);

            ElementBounds createBounds = subtitleBounds.BelowCopy(0.0, 10.0).WithFixedSize(ButtonWidth, ButtonHeight);
            ElementBounds modifyBounds = createBounds.BelowCopy(0.0, ButtonSpacing).WithFixedSize(ButtonWidth, ButtonHeight);
            ElementBounds deleteBounds = modifyBounds.BelowCopy(0.0, ButtonSpacing).WithFixedSize(ButtonWidth, ButtonHeight);

            SingleComposer = capi.Gui.CreateCompo(DialogKey, dialogBounds)
                .AddShadedDialogBG(backgroundBounds, false)
                .AddDialogTitleBar(HandbookCategoryManager.GetCategoryMenuTitle(), () => TryClose())
                .BeginChildElements(backgroundBounds)
                    .AddStaticText(subtitle, subtitleFont, subtitleBounds)
                    .AddSmallButton(HandbookCategoryManager.GetCategoryMenuCreateText(), OnCreateClicked, createBounds, EnumButtonStyle.Normal, CreateButtonKey)
                    .AddSmallButton(HandbookCategoryManager.GetCategoryMenuModifyText(), OnModifyClicked, modifyBounds, EnumButtonStyle.Normal, ModifyButtonKey)
                    .AddSmallButton(HandbookCategoryManager.GetCategoryMenuDeleteText(), OnDeleteClicked, deleteBounds, EnumButtonStyle.Normal, DeleteButtonKey)
                .EndChildElements()
                .Compose();

            GuiElementTextButton modifyButton = SingleComposer.GetButton(ModifyButtonKey);
            if (modifyButton != null)
            {
                modifyButton.Enabled = canEditCurrent;
            }

            GuiElementTextButton deleteButton = SingleComposer.GetButton(DeleteButtonKey);
            if (deleteButton != null)
            {
                deleteButton.Enabled = canEditCurrent;
            }
        }

        private bool OnCreateClicked()
        {
            TryClose();
            onCreate?.Invoke();
            return true;
        }

        private bool OnModifyClicked()
        {
            if (!canEditCurrent)
            {
                return false;
            }

            TryClose();
            onModify?.Invoke();
            return true;
        }

        private bool OnDeleteClicked()
        {
            if (!canEditCurrent)
            {
                return false;
            }

            TryClose();
            onDelete?.Invoke();
            return true;
        }
    }
}
