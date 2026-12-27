using System;
using HarmonyLib;
using Vintagestory.API.Client;

namespace Enhanced_Handbook
{
    /// <summary>
    /// A small "Fetch" button that sits right after a grid recipe in a handbook page.
    /// Adapted from ShowCraftable's ButtonFetch (same author).
    /// </summary>
    internal sealed class FetchButtonComponent : RichTextComponentBase
    {
        private const double UnscaledSize = 24.0;
        private const double LabelOffsetX = -1.0;
        private const double LabelOffsetY = -5.0;
        private const double HoverDelaySeconds = 0.6;

        private readonly Action onClick;
        private readonly GuiElementTextButton button;
        private readonly GuiElementHoverText hover;
        private readonly ElementBounds bounds;
        private double timeInside;

        internal FetchButtonComponent(ICoreClientAPI api, Action onClick) : base(api)
        {
            this.onClick = onClick;
            Float = EnumFloat.Inline;
            VerticalAlign = EnumVerticalAlign.FixedOffset;

            double size = Math.Ceiling(GuiElement.scaled(UnscaledSize));
            bounds = new GlobalBounds(0.0, 0.0, size, size);

            CairoFont font = CairoFont.ButtonText();
            CairoFont fontDown = CairoFont.ButtonPressedText();
            font.UnscaledFontsize = fontDown.UnscaledFontsize = GuiElement.scaled(22.0);

            button = new GuiElementTextButton(api, "#", font, fontDown, OnClicked, bounds, EnumButtonStyle.Small)
            {
                PlaySound = false
            };

            Traverse traverse = Traverse.Create(button);
            AdjustOffsets(traverse.Field<GuiElementStaticText>("normalText").Value);
            AdjustOffsets(traverse.Field<GuiElementStaticText>("pressedText").Value);
            button.ComposeElements(null, null);

            string tooltip = HandbookFeatures.Text("fetch-tooltip", "Fetch the missing ingredients from nearby containers");
            hover = new GuiElementHoverText(api, tooltip, CairoFont.WhiteSmallText(), 220, bounds);
            hover.SetAutoDisplay(false);
        }

        private static void AdjustOffsets(GuiElementStaticText text)
        {
            if (text == null)
            {
                return;
            }

            text.offsetX = GuiElement.scaled(GuiElement.scaled(LabelOffsetX));
            text.offsetY = GuiElement.scaled(GuiElement.scaled(LabelOffsetY));
        }

        private bool OnClicked()
        {
            onClick?.Invoke();
            return true;
        }

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            double size = GuiElement.scaled(UnscaledSize);
            BoundsPerLine = new[] { new LineRectangled(offsetX - GuiElement.scaled(3.0), lineY, size, size) };
            bounds.fixedWidth = bounds.fixedHeight = size;
            nextOffsetX = offsetX;
            return EnumCalcBoundsResult.Continue;
        }

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            SetBounds(renderX, renderY);
            button.RenderInteractiveElements(deltaTime);

            timeInside = bounds.PointInside(api.Input.MouseX, api.Input.MouseY) ? timeInside + deltaTime : 0.0;
            hover.SetVisible(timeInside > HoverDelaySeconds);
            hover.RenderInteractiveElements(deltaTime);
        }

        private void SetBounds(double xOffset = 0.0, double yOffset = 0.0)
        {
            if (BoundsPerLine == null || BoundsPerLine.Length == 0)
            {
                return;
            }

            LineRectangled line = BoundsPerLine[0];
            bounds.absInnerWidth = line.Width;
            bounds.absInnerHeight = line.Height;
            bounds.absFixedX = xOffset + line.X;
            bounds.absFixedY = yOffset + line.Y;
        }

        public override void OnMouseDown(MouseEvent args)
        {
            SetBounds();
            button.OnMouseDown(api, args);
        }

        public override void OnMouseUp(MouseEvent args)
        {
            SetBounds();
            button.OnMouseUp(api, args);
        }

        public override void OnMouseMove(MouseEvent args)
        {
            button.PlaySound = true;
            button.OnMouseMove(api, args);
            button.PlaySound = false;
        }

        public override void Dispose()
        {
            button.Dispose();
            hover.Dispose();
        }

        /// <summary>Bounds placed directly in screen space, since rich text components have no parent bounds.</summary>
        private sealed class GlobalBounds : ElementBounds
        {
            internal GlobalBounds(double x, double y, double width, double height)
            {
                absFixedX = x;
                absFixedY = y;
                absInnerWidth = fixedWidth = width;
                absInnerHeight = fixedHeight = height;
                BothSizing = ElementSizing.Fixed;
                ParentBounds = new ElementBounds();
            }

            public override double bgDrawX => absFixedX;

            public override double bgDrawY => absFixedY;

            public override double renderX => absFixedX + renderOffsetX;

            public override double renderY => absFixedY + renderOffsetY;

            public override double absX => absFixedX;

            public override double absY => absFixedY;
        }
    }
}
