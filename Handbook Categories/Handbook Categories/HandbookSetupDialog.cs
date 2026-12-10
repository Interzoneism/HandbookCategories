using System;
using Vintagestory.API.Client;

namespace Enhanced_Handbook
{
    /// <summary>
    /// The Enhanced Handbook panel: one switch per feature, a one-line explanation under each, and
    /// an Options drawer for the few features that have sub-settings. Opened from the Customize
    /// button at the bottom of the handbook, or with .setupbook. Every change applies immediately.
    /// </summary>
    internal sealed class HandbookSetupDialog : GuiDialogGeneric
    {
        private const string DialogKey = "handbookcategories-setup-dialog";
        private const double ContentWidth = 500.0;
        private const double TextX = 40.0;
        private const double OptionsButtonWidth = 80.0;

        private static readonly double[] DescriptionColor = { 0.78, 0.74, 0.68, 1.0 };
        private static readonly double[] SectionColor = GuiStyle.ActiveButtonTextColor;
        private static readonly double[] NewColor = GuiStyle.WarningTextColor;

        private readonly Action runDefaultCategoriesAction;
        private readonly Action openTipsAction;
        private HandbookCategoriesConfig config;
        private string expandedFeatureId;
        private bool recomposeQueued;

        internal HandbookSetupDialog(ICoreClientAPI capi, HandbookCategoriesConfig config, Action runDefaultCategoriesAction, Action openTipsAction)
            : base(HandbookCategoryManager.GetSetupDialogTitle(), capi)
        {
            this.config = config ?? HandbookCategoriesConfig.CreateDefault();
            this.runDefaultCategoriesAction = runDefaultCategoriesAction;
            this.openTipsAction = openTipsAction;
        }

        // Same layering as the create-category prompt, so the panel sits on top of an open handbook.
        public override double DrawOrder => 2.5;

        public override double InputOrder => 0.1;

        public override bool TryOpen()
        {
            config = LoadConfig();
            expandedFeatureId = null;
            ComposeDialog();
            return base.TryOpen();
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();

            // Everything listed has now been seen: drop the "new" markers here and on the Customize button.
            HandbookCategoriesConfig latest = LoadConfig();
            if (HandbookFeatures.MarkAllSeen(latest))
            {
                capi.StoreModConfig(latest, HandbookCategoriesConfig.ConfigFileName);
                HandbookCategoryManager.RememberConfigFileTimes();
            }

            if (HandbookCategoryManager.HasUnseenFeatures)
            {
                HandbookCategoryManager.SetHasUnseenFeatures(false);
                HandbookCategoryManager.RequestTabsRebuild();
            }
        }

        internal void UpdateFromConfig(HandbookCategoriesConfig updatedConfig)
        {
            config = updatedConfig ?? HandbookCategoriesConfig.CreateDefault();

            if (IsOpened())
            {
                ComposeDialog();
            }
        }

        private HandbookCategoriesConfig LoadConfig()
        {
            return capi?.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();
        }

        private void ComposeDialog()
        {
            if (capi == null)
            {
                return;
            }

            SingleComposer?.Dispose();

            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog
                .WithAlignment(EnumDialogArea.CenterMiddle);

            ElementBounds backgroundBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            backgroundBounds.BothSizing = ElementSizing.FitToChildren;

            GuiComposer composer = capi.Gui.CreateCompo(DialogKey, dialogBounds)
                .AddShadedDialogBG(backgroundBounds, true)
                .AddDialogTitleBar(HandbookCategoryManager.GetSetupDialogTitle(), OnTitleBarClose)
                .BeginChildElements(backgroundBounds);

            double y = 30.0;

            composer.AddStaticText(
                HandbookFeatures.Text("panel-intro", "Switch features on or off. Changes apply right away."),
                CairoFont.WhiteDetailText().WithColor(DescriptionColor),
                ElementBounds.Fixed(0.0, y, ContentWidth, 20.0));
            y += 30.0;

            y = AddSection(composer, HandbookFeatures.Text("panel-section-recommended", "Improvements (on by default)"), y);
            foreach (HandbookFeature feature in HandbookFeatures.Recommended)
            {
                y = AddFeatureRow(composer, feature, y);
            }

            y += 6.0;
            y = AddSection(composer, HandbookFeatures.Text("panel-section-optional", "Optional features"), y);
            foreach (HandbookFeature feature in HandbookFeatures.Optional)
            {
                y = AddFeatureRow(composer, feature, y);
            }

            y += 12.0;
            composer
                .AddSmallButton(HandbookFeatures.Text("panel-tips", "Tips"), OnTipsClicked, ElementBounds.Fixed(0.0, y, 90.0, 26.0))
                .AddSmallButton(HandbookFeatures.Text("panel-recommended", "Recommended settings"), OnRecommendedClicked, ElementBounds.Fixed(110.0, y, 210.0, 26.0))
                .AddHoverText(
                    HandbookFeatures.Text("panel-recommended-tooltip", "Puts every switch back to how the mod starts out. Your tabs and groups are kept."),
                    CairoFont.WhiteSmallText(), 360, ElementBounds.Fixed(110.0, y, 210.0, 26.0))
                .AddSmallButton(HandbookCategoryManager.GetSetupDialogOkText(), OnCloseClicked, ElementBounds.Fixed(ContentWidth - 90.0, y, 90.0, 26.0))
                .EndChildElements();

            SingleComposer = composer.Compose();

            foreach (HandbookFeature feature in HandbookFeatures.All)
            {
                SingleComposer.GetSwitch(SwitchKey(feature))?.SetValue(feature.Get(config));

                if (feature.Id == expandedFeatureId)
                {
                    foreach (HandbookFeatureOption option in feature.Options)
                    {
                        SingleComposer.GetSwitch(OptionSwitchKey(feature, option))?.SetValue(option.Get(config));
                    }
                }
            }
        }

        private static double AddSection(GuiComposer composer, string text, double y)
        {
            composer.AddStaticText(text, CairoFont.WhiteSmallText().WithColor(SectionColor).WithWeight(Cairo.FontWeight.Bold), ElementBounds.Fixed(0.0, y, ContentWidth, 22.0));
            return y + 28.0;
        }

        private double AddFeatureRow(GuiComposer composer, HandbookFeature feature, double y)
        {
            bool on = feature.Get(config);
            bool expanded = on && feature.HasDetails && feature.Id == expandedFeatureId;

            composer.AddSwitch(value => OnFeatureToggled(feature, value), ElementBounds.Fixed(0.0, y, 26.0, 26.0), SwitchKey(feature), 26.0, 3.0);

            double nameWidth = ContentWidth - TextX - OptionsButtonWidth - 70.0;
            ElementBounds nameBounds = ElementBounds.Fixed(TextX, y + 1.0, nameWidth, 22.0);
            composer.AddStaticText(feature.Name, CairoFont.WhiteSmallText().WithWeight(Cairo.FontWeight.Bold), nameBounds);

            if (HandbookFeatures.IsUnseen(config, feature))
            {
                composer.AddStaticText(
                    HandbookFeatures.Text("panel-new", "New"),
                    CairoFont.WhiteDetailText().WithColor(NewColor).WithWeight(Cairo.FontWeight.Bold),
                    ElementBounds.Fixed(TextX + nameWidth + 4.0, y + 3.0, 60.0, 20.0));
            }

            if (on && feature.HasDetails)
            {
                string label = expanded
                    ? HandbookFeatures.Text("panel-options-hide", "Hide")
                    : HandbookFeatures.Text("panel-options", "Options");
                composer.AddSmallButton(label, () => OnOptionsClicked(feature), ElementBounds.Fixed(ContentWidth - OptionsButtonWidth, y, OptionsButtonWidth, 24.0), EnumButtonStyle.Small);
            }

            ElementBounds descriptionBounds = ElementBounds.Fixed(TextX, y + 24.0, ContentWidth - TextX, 20.0);
            composer.AddStaticText(feature.Description, CairoFont.WhiteDetailText().WithColor(DescriptionColor), descriptionBounds);

            string tooltip = feature.Tooltip;
            if (!string.IsNullOrWhiteSpace(tooltip))
            {
                composer.AddHoverText(tooltip, CairoFont.WhiteSmallText(), 420, ElementBounds.Fixed(TextX, y, nameWidth, 44.0));
            }

            y += 50.0;

            if (!expanded)
            {
                return y;
            }

            foreach (HandbookFeatureOption option in feature.Options)
            {
                composer.AddSwitch(value => OnOptionToggled(option, value), ElementBounds.Fixed(TextX, y, 20.0, 20.0), OptionSwitchKey(feature, option), 20.0, 2.0);
                ElementBounds labelBounds = ElementBounds.Fixed(TextX + 30.0, y + 1.0, ContentWidth - TextX - 30.0, 20.0);
                composer.AddStaticText(option.Label, CairoFont.WhiteDetailText(), labelBounds);

                string optionTooltip = option.Tooltip;
                if (!string.IsNullOrWhiteSpace(optionTooltip))
                {
                    composer.AddHoverText(optionTooltip, CairoFont.WhiteSmallText(), 360, labelBounds.FlatCopy());
                }

                y += 28.0;
            }

            if (feature.HasAction)
            {
                ElementBounds actionBounds = ElementBounds.Fixed(TextX, y, 220.0, 24.0);
                composer.AddSmallButton(feature.ActionText, () => OnActionClicked(feature), actionBounds, EnumButtonStyle.Small);

                string actionTooltip = feature.ActionTooltip;
                if (!string.IsNullOrWhiteSpace(actionTooltip))
                {
                    composer.AddHoverText(actionTooltip, CairoFont.WhiteSmallText(), 360, actionBounds.FlatCopy());
                }

                y += 32.0;
            }

            return y + 6.0;
        }

        private static string SwitchKey(HandbookFeature feature) => $"{DialogKey}-feature-{feature.Id}";

        private static string OptionSwitchKey(HandbookFeature feature, HandbookFeatureOption option) => $"{DialogKey}-option-{feature.Id}-{option.Key}";

        private void OnFeatureToggled(HandbookFeature feature, bool on)
        {
            UpdateSetting(latest =>
            {
                if (feature.Get(latest) == on)
                {
                    return false;
                }

                feature.Set(latest, on);
                return true;
            });

            // Switching a feature on opens its options right away so the player sees what it can do.
            expandedFeatureId = on && feature.HasDetails ? feature.Id : (expandedFeatureId == feature.Id ? null : expandedFeatureId);
            QueueRecompose();
        }

        private void OnOptionToggled(HandbookFeatureOption option, bool on)
        {
            UpdateSetting(latest =>
            {
                if (option.Get(latest) == on)
                {
                    return false;
                }

                option.Set(latest, on);
                return true;
            });
        }

        private bool OnOptionsClicked(HandbookFeature feature)
        {
            expandedFeatureId = expandedFeatureId == feature.Id ? null : feature.Id;
            QueueRecompose();
            return true;
        }

        private bool OnActionClicked(HandbookFeature feature)
        {
            if (feature.Id == HandbookFeatures.CategoriesId)
            {
                runDefaultCategoriesAction?.Invoke();
                config = LoadConfig();
            }

            return true;
        }

        private bool OnTipsClicked()
        {
            openTipsAction?.Invoke();
            return true;
        }

        private bool OnRecommendedClicked()
        {
            UpdateSetting(latest =>
            {
                HandbookFeatures.ApplyRecommended(latest);
                return true;
            });

            expandedFeatureId = null;
            QueueRecompose();
            return true;
        }

        private void OnTitleBarClose()
        {
            TryClose();
        }

        private bool OnCloseClicked()
        {
            TryClose();
            return true;
        }

        /// <summary>
        /// Recomposing disposes the element whose event is still running, so wait until the event is done.
        /// </summary>
        private void QueueRecompose()
        {
            if (recomposeQueued || capi?.Event == null)
            {
                return;
            }

            recomposeQueued = true;
            capi.Event.EnqueueMainThreadTask(() =>
            {
                recomposeQueued = false;
                if (IsOpened())
                {
                    ComposeDialog();
                }
            }, "enhancedhandbook-panel-recompose");
        }

        private void UpdateSetting(Func<HandbookCategoriesConfig, bool> applyChange)
        {
            if (capi == null)
            {
                return;
            }

            // Re-read the file: drag and drop, groups and the handbook's own buttons also write it.
            HandbookCategoriesConfig latest = LoadConfig();

            if (!applyChange(latest))
            {
                config = latest;
                return;
            }

            capi.StoreModConfig(latest, HandbookCategoriesConfig.ConfigFileName);
            config = latest;
            HandbookCategoryManager.ReloadConfiguration();
            HandbookCategoryManager.RequestTabsRebuild();
        }    }
}
