using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    internal static class HandbookPageDragManager
    {
        // Use a very high render order so the dragged icon appears above every GUI layer.
        private const double DragIconRenderOrder = 9999.0;

        // Rendering GUI elements in Vintage Story relies on a large positive Z offset to
        // layer visuals correctly (see GuiElementPassiveItemSlot and HudMouseTools). Use a
        // value that comfortably exceeds the in-hand mouse tooltip depth so our drag icon
        // is never occluded by dialog elements.
        private const double DragIconRenderDepth = 4000.0;

        private enum GroupClickModifierAction
        {
            None,
            Shift,
            Ctrl,
            ShiftCtrl
        }

        private sealed class DragIconRenderer : IRenderer
        {
            private readonly ICoreClientAPI api;

            internal DragIconRenderer(ICoreClientAPI api)
            {
                this.api = api;
            }

            public double RenderOrder => DragIconRenderOrder;

            public int RenderRange => 0;

            public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
            {
                if (stage != EnumRenderStage.Ortho)
                {
                    return;
                }

                UpdateDragState();

                if (!isDragging || draggingSlot?.Itemstack == null)
                {
                    return;
                }

                int mouseX = api.Input?.MouseX ?? 0;
                int mouseY = api.Input?.MouseY ?? 0;

                float iconSize = (float)GuiElement.scaled(25.0);
                api.Render.RenderItemstackToGui(draggingSlot, mouseX, mouseY, DragIconRenderDepth, iconSize, -1, true, false, false);
            }

            public void Dispose()
            {
            }
        }

        private sealed class DragState
        {
            internal DragState(GuiDialogHandbook dialog)
            {
                Dialog = dialog;
            }

            internal GuiDialogHandbook Dialog { get; }

            internal GuiComposer Overview { get; set; }

            internal GuiComposer Detail { get; set; }

            internal GuiElementFlatList SearchList { get; set; }

            internal GuiElementVerticalTabs OverviewTabsElement { get; set; }

            internal GuiElementVerticalTabs DetailTabsElement { get; set; }

            internal GuiElementRichtext DetailRichtext { get; set; }

            internal float? PendingScrollPosition { get; set; }
        }

        private static readonly Dictionary<GuiDialogHandbook, DragState> trackedDialogs = new();

        private enum DragOrigin
        {
            None,
            SearchList,
            DetailPage
        }

        private static readonly FieldInfo TabsField = AccessTools.Field(typeof(GuiElementVerticalTabs), "tabs");
        private static readonly FieldInfo TabWidthsField = AccessTools.Field(typeof(GuiElementVerticalTabs), "tabWidths");
        private static readonly FieldInfo TabHeightField = AccessTools.Field(typeof(GuiElementVerticalTabs), "tabHeight");
        private static readonly FieldInfo UnscaledTabSpacingField = AccessTools.Field(typeof(GuiElementVerticalTabs), "unscaledTabSpacing");

        private static readonly FieldInfo PageNumberByPageCodeField = AccessTools.Field(typeof(GuiDialogHandbook), "pageNumberByPageCode");
        private static readonly FieldInfo AllPagesField = AccessTools.Field(typeof(GuiDialogHandbook), "allHandbookPages");
        private static readonly FieldInfo BrowseHistoryField = AccessTools.Field(typeof(GuiDialogHandbook), "browseHistory");

        private static readonly FieldInfo ItemstackTextComponentSlotField = AccessTools.Field(typeof(ItemstackTextComponent), "slot");
        private static readonly FieldInfo SlideshowItemstackSlotField = AccessTools.Field(typeof(SlideshowItemstackTextComponent), "slot");
        private static readonly FieldInfo MealstackSlotField = AccessTools.Field(typeof(MealstackTextComponent), "dummySlot");
        private static readonly FieldInfo GridRecipeSizeField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "size");
        private static readonly FieldInfo GridRecipeSecondCounterField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "secondCounter");
        private static readonly FieldInfo GridRecipeVariantSequenceField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "variantDisplaySequence");

        private static ICoreClientAPI capi;
        private static DragIconRenderer renderer;

        private static DragState pendingState;
        private static GuiHandbookPage pendingPage;
        private static DummySlot pendingSlot;
        private static int pendingStartX;
        private static int pendingStartY;
        private static string pendingCategoryCode;
        private static DragOrigin pendingOrigin;
        private static GroupHandbookPage pendingGroupPage;

        private static DragState draggingState;
        private static GuiHandbookPage draggingPage;
        private static DummySlot draggingSlot;
        private static string draggingCategoryCode;
        private static DragOrigin draggingOrigin;
        private static GroupHandbookPage draggingGroupPage;
        private static bool isDragging;
        private static bool wasLeftDown;
        private static bool suppressListClick;
        private static GuiDialogHandbook suppressedGroupPageDialog;
        private static bool dropHandledByMouseUp;
        private static bool featureEnabled = true;

        internal static void Initialize(ICoreClientAPI api)
        {
            if (!featureEnabled || api == null)
            {
                Clear();
                return;
            }

            if (capi == api && renderer != null)
            {
                return;
            }

            Clear();

            capi = api;
            renderer = new DragIconRenderer(api);
            capi.Event.RegisterRenderer(renderer, EnumRenderStage.Ortho, "handbookpagedrag");
        }

        internal static void SetEnabled(ICoreClientAPI api, bool enabled)
        {
            featureEnabled = enabled;
            Initialize(api);
        }

        internal static void Clear()
        {
            var previousApi = capi;

            ResetDrag();
            trackedDialogs.Clear();

            if (renderer != null && previousApi != null)
            {
                previousApi.Event.UnregisterRenderer(renderer, EnumRenderStage.Ortho);
                renderer.Dispose();
            }

            renderer = null;
            capi = null;
        }

        internal static void RegisterOverview(GuiDialogHandbook dialog, GuiComposer overview)
        {
            if (!featureEnabled || dialog == null || overview == null)
            {
                return;
            }

            if (!trackedDialogs.TryGetValue(dialog, out DragState state))
            {
                state = new DragState(dialog);
                trackedDialogs[dialog] = state;
            }

            state.Overview = overview;
            state.SearchList = overview.GetFlatList("stacklist");
            state.OverviewTabsElement = overview.GetVerticalTab("verticalTabs");

            TryRestorePendingScroll(state);
        }

        internal static void RegisterDetail(GuiDialogHandbook dialog, GuiComposer detail)
        {
            if (!featureEnabled || dialog == null)
            {
                return;
            }

            if (!trackedDialogs.TryGetValue(dialog, out DragState state))
            {
                state = new DragState(dialog);
                trackedDialogs[dialog] = state;
            }

            state.Detail = detail;
            state.DetailRichtext = detail?.GetRichtext("richtext");
            state.DetailTabsElement = detail?.GetVerticalTab("verticalTabs");
        }

        internal static bool TryConsumeClickSuppression()
        {
            if (!featureEnabled)
            {
                return false;
            }

            if (!suppressListClick)
            {
                return false;
            }

            suppressListClick = false;
            return true;
        }

        internal static bool TryConsumeGroupPageRelease(GuiDialogHandbook dialog)
        {
            if (!featureEnabled || dialog == null)
            {
                return false;
            }

            if (!ReferenceEquals(dialog, suppressedGroupPageDialog))
            {
                return false;
            }

            suppressedGroupPageDialog = null;
            return true;
        }

        private static void SuppressNextGroupPageRelease(GuiDialogHandbook dialog)
        {
            if (!featureEnabled || dialog == null)
            {
                return;
            }

            suppressedGroupPageDialog = dialog;
        }

        internal static bool TryHandleCtrlClick(GuiDialogHandbook dialog, int index)
        {
            if (!featureEnabled || dialog == null || index < 0)
            {
                return false;
            }

            if (!HandbookCategoryManager.GroupCreationHotkeysEnabled)
            {
                return false;
            }

            if (capi?.Input == null || GetCurrentGroupClickModifierAction() != GroupClickModifierAction.Ctrl)
            {
                return false;
            }

            if (!trackedDialogs.TryGetValue(dialog, out DragState state))
            {
                return false;
            }

            GuiComposer overview = state.Overview;
            GuiElementFlatList searchList = state.SearchList ?? overview?.GetFlatList("stacklist");

            if (overview == null || searchList == null)
            {
                return false;
            }

            List<IFlatListItem> elements = searchList.Elements;
            if (elements == null || index < 0 || index >= elements.Count)
            {
                return false;
            }

            if (elements[index] is not GuiHandbookPage page)
            {
                return false;
            }

            state.SearchList = searchList;

            return HandbookCategoryManager.TryHandleGroupCtrlClick(dialog, overview, searchList, page);
        }

        internal static bool TryHandleShiftCtrlClick(GuiDialogHandbook dialog, int index)
        {
            if (!featureEnabled || dialog == null || index < 0)
            {
                return false;
            }

            if (!HandbookCategoryManager.GroupCreationHotkeysEnabled)
            {
                return false;
            }

            if (capi?.Input == null || GetCurrentGroupClickModifierAction() != GroupClickModifierAction.ShiftCtrl)
            {
                return false;
            }

            if (!trackedDialogs.TryGetValue(dialog, out DragState state))
            {
                return false;
            }

            GuiComposer overview = state.Overview;
            GuiElementFlatList searchList = state.SearchList ?? overview?.GetFlatList("stacklist");

            if (overview == null || searchList == null)
            {
                return false;
            }

            List<IFlatListItem> elements = searchList.Elements;
            if (elements == null || index < 0 || index >= elements.Count)
            {
                return false;
            }

            if (elements[index] is not GuiHandbookPage page)
            {
                return false;
            }

            state.SearchList = searchList;

            return HandbookCategoryManager.TryHandleSinglePageGroupClick(dialog, overview, searchList, page);
        }

        internal static bool TryHandleShiftClick(GuiDialogHandbook dialog, int index)
        {
            if (!featureEnabled || dialog == null || index < 0)
            {
                return false;
            }

            if (!HandbookCategoryManager.GroupCreationHotkeysEnabled)
            {
                return false;
            }

            if (capi?.Input == null || GetCurrentGroupClickModifierAction() != GroupClickModifierAction.Shift)
            {
                return false;
            }

            if (!trackedDialogs.TryGetValue(dialog, out DragState state))
            {
                return false;
            }

            GuiComposer overview = state.Overview;
            GuiElementFlatList searchList = state.SearchList ?? overview?.GetFlatList("stacklist");

            if (overview == null || searchList == null)
            {
                return false;
            }

            List<IFlatListItem> elements = searchList.Elements;
            if (elements == null || index < 0 || index >= elements.Count)
            {
                return false;
            }

            if (elements[index] is not GuiHandbookPage page)
            {
                return false;
            }

            state.SearchList = searchList;

            return HandbookCategoryManager.TryHandleGroupShiftClick(dialog, overview, searchList, page);
        }

        private static void UpdateDragState()
        {
            if (!featureEnabled)
            {
                ResetDrag();
                return;
            }

            if (capi?.Input == null)
            {
                ResetDrag();
                return;
            }

            if (HandbookCategoryManager.IsCreateCategoryPromptOpen())
            {
                ResetDrag();
                return;
            }

            RemoveClosedDialogs();

            bool leftDown = capi.Input.MouseButton?.Left == true;
            int mouseX = capi.Input.MouseX;
            int mouseY = capi.Input.MouseY;

            if (!leftDown)
            {
                if (wasLeftDown)
                {
                    OnLeftMouseReleased(mouseX, mouseY);
                }

                wasLeftDown = false;
            }
            else
            {
                if (!wasLeftDown)
                {
                    OnLeftMousePressed(mouseX, mouseY);
                }
                else if (!isDragging)
                {
                    EvaluateDragThreshold(mouseX, mouseY);
                }

                wasLeftDown = true;
            }

            
        }

        private static void RemoveClosedDialogs()
        {
            if (capi?.Gui?.OpenedGuis == null)
            {
                return;
            }

            var openDialogs = new HashSet<GuiDialogHandbook>(capi.Gui.OpenedGuis.OfType<GuiDialogHandbook>());

            foreach (GuiDialogHandbook dialog in trackedDialogs.Keys.ToList())
            {
                if (!openDialogs.Contains(dialog))
                {
                    if (draggingState?.Dialog == dialog)
                    {
                        ResetDrag();
                    }

                    if (pendingState?.Dialog == dialog)
                    {
                        pendingState = null;
                        pendingPage = null;
                        pendingSlot = null;
                    }

                    if (ReferenceEquals(suppressedGroupPageDialog, dialog))
                    {
                        suppressedGroupPageDialog = null;
                    }

                    trackedDialogs.Remove(dialog);
                }
            }
        }

        private static void OnLeftMousePressed(int mouseX, int mouseY)
        {
            ResetPending();

            if (capi?.Gui?.OpenedGuis == null)
            {
                return;
            }

            bool shiftHeld = IsShiftKeyHeld();
            bool ctrlHeld = IsCtrlKeyHeld();

            foreach (GuiDialog dialog in Enumerable.Reverse(capi.Gui.OpenedGuis))
            {
                if (dialog is GuiDialogHandbook handbookDialog)
                {
                    if (!trackedDialogs.TryGetValue(handbookDialog, out DragState state))
                    {
                        continue;
                    }

                    if (!IsFrontmostHandbookDialog(handbookDialog))
                    {
                        continue;
                    }

                    if (IsHandbookObscured(state, mouseX, mouseY))
                    {
                        return;
                    }

                    if (!shiftHeld && !ctrlHeld && TryHandleGroupPageMouseDown(state, mouseX, mouseY))
                    {
                        suppressListClick = true;
                        SuppressNextGroupPageRelease(handbookDialog);
                        break;
                    }

                    if (!shiftHeld && (TryBeginDragFromSearchList(state, mouseX, mouseY) || TryBeginDragFromDetailIcon(state, mouseX, mouseY)))
                    {
                        break;
                    }

                    if (IsMouseInsideHandbookGui(state, mouseX, mouseY))
                    {
                        return;
                    }

                    continue;
                }

                if (IsMouseInsideDialog(dialog, mouseX, mouseY))
                {
                    return;
                }
            }
        }

        private static void EvaluateDragThreshold(int mouseX, int mouseY)
        {
            if (pendingPage == null || pendingSlot?.Itemstack == null)
            {
                return;
            }

            double deltaX = mouseX - pendingStartX;
            double deltaY = mouseY - pendingStartY;
            double threshold = GuiElement.scaled(4.0);
            double thresholdSquared = threshold * threshold;

            if (deltaX * deltaX + deltaY * deltaY < thresholdSquared)
            {
                return;
            }

            draggingState = pendingState;
            draggingPage = pendingPage;
            draggingSlot = pendingSlot;
            draggingCategoryCode = pendingCategoryCode;
            draggingOrigin = pendingOrigin;
            draggingGroupPage = pendingGroupPage;
            isDragging = true;
            suppressListClick = true;

            string effectiveCode = GetEffectivePageCode(draggingPage, draggingSlot);
            DebugLog($"Drag started from {DescribeOrigin(draggingOrigin)}. Page={DescribePage(draggingPage, effectiveCode)}, Item={DescribeItemstack(draggingSlot)}, CategoryContext={DescribeCategory(draggingCategoryCode)}");

            ResetPending();
        }

        private static void OnLeftMouseReleased(int mouseX, int mouseY)
        {
            bool wasDragging = isDragging && draggingState != null;
            bool dropHandledEarly = dropHandledByMouseUp;

            if (wasDragging && !dropHandledEarly)
            {
                bool handledDrop = TrySpawnCreativeStack();
                if (!handledDrop)
                {
                    handledDrop = TryHandleGroupDrop(mouseX, mouseY);
                }

                if (!handledDrop)
                {
                    handledDrop = TryHandleDrop(mouseX, mouseY);
                }

                if (!handledDrop)
                {
                    TryHandleRemoval(mouseX, mouseY);
                }
            }

            ResetDrag(preserveSuppression: wasDragging);

            if (wasDragging)
            {
                suppressListClick = true;
            }
        }

        internal static bool TryHandleMouseUpOnList(GuiElementFlatList list)
        {
            if (!featureEnabled || list == null)
            {
                return false;
            }

            if (!isDragging || draggingState == null || capi?.Input == null)
            {
                return false;
            }

            int mouseX = capi.Input.MouseX;
            int mouseY = capi.Input.MouseY;

            if (!TryGetGroupDropTarget(draggingState, mouseX, mouseY, out GroupHandbookPage groupPage, out GuiElementFlatList targetList))
            {
                return false;
            }

            if (!ReferenceEquals(targetList, list) || groupPage == null)
            {
                return false;
            }

            bool handled = TryHandleGroupDrop(mouseX, mouseY);
            if (handled)
            {
                dropHandledByMouseUp = true;
            }

            return handled;
        }

        internal static void HandleMouseDownOnList(GuiElementFlatList list, MouseEvent args)
        {
            if (!featureEnabled || list == null || args == null || args.Button != EnumMouseButton.Left)
            {
                return;
            }

            if (HandbookCategoryManager.IsCreateCategoryPromptOpen() || IsShiftKeyHeld() || IsCtrlKeyHeld())
            {
                return;
            }

            foreach (DragState state in trackedDialogs.Values)
            {
                GuiElementFlatList stateList = state?.SearchList ?? state?.Overview?.GetFlatList("stacklist");
                if (!ReferenceEquals(stateList, list))
                {
                    continue;
                }

                ResetPending();
                if (TryBeginDragFromSearchList(state, args.X, args.Y))
                {
                    // OnMouseDownOnElement is the authoritative GUI event in 1.22.6.
                    // Mark the edge as observed so the next render tick evaluates movement
                    // instead of resetting this pending drag while polling raw mouse state.
                    wasLeftDown = true;
                }

                return;
            }
        }

        private static bool TrySpawnCreativeStack()
        {
            if (capi?.World?.Player == null || draggingSlot?.Itemstack == null)
            {
                return false;
            }

            if (capi.World.Player.WorldData?.CurrentGameMode != EnumGameMode.Creative)
            {
                return false;
            }

            ItemSlot hoveredSlot = capi.World.Player.InventoryManager?.CurrentHoveredSlot;
            if (hoveredSlot == null || hoveredSlot.Inventory == null || hoveredSlot is ItemSlotCreative)
            {
                return false;
            }

            ItemSlot sourceSlotReference = draggingSlot;

            if (!hoveredSlot.CanHold(sourceSlotReference) && !hoveredSlot.CanTakeFrom(sourceSlotReference))
            {
                return false;
            }

            ItemStack sourceStack = draggingSlot.Itemstack.Clone();
            if (sourceStack == null)
            {
                return false;
            }

            var sourceSlot = new DummySlot(sourceStack);
            var op = new ItemStackMoveOperation(capi.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, sourceStack.StackSize)
            {
                ActingPlayer = capi.World.Player
            };

            object packet = capi.World.Player.InventoryManager?.TryTransferTo(sourceSlot, hoveredSlot, ref op);
            if (op.MovedQuantity <= 0 || packet == null)
            {
                return false;
            }

            capi.Network?.SendPacketClient(packet);
            return true;
        }

        private static bool TryHandleDrop(int mouseX, int mouseY)
        {
            if (draggingState == null || draggingPage == null)
            {
                return false;
            }

            if (!TryGetCategoryUnderMouse(draggingState, mouseX, mouseY, out HandbookTab tab))
            {
                return false;
            }

            string categoryCode = tab?.CategoryCode;
            if (string.IsNullOrEmpty(categoryCode) || !HandbookCategoryManager.IsManagedCategory(categoryCode))
            {
                return false;
            }

            string pageCode = GetEffectivePageCode(draggingPage, draggingSlot);
            if (string.IsNullOrWhiteSpace(pageCode))
            {
                return false;
            }

            HandbookCategoryManager.TryGetActiveGroupContext(
                draggingState?.Dialog,
                draggingCategoryCode,
                out GroupHandbookPage sourceGroup,
                out _);

            DebugLog($"Dropping page {pageCode} from {DescribeOrigin(draggingOrigin)} onto category {categoryCode}. Item={DescribeItemstack(draggingSlot)}");

            DragState state = draggingState;
            float? scrollToRestore = CaptureScrollPosition(state);

            GuiDialogSurvivalHandbook dialog = draggingState.Dialog as GuiDialogSurvivalHandbook;
            bool shouldReselect = dialog != null
                && string.Equals(dialog.currentCatgoryCode, categoryCode, StringComparison.OrdinalIgnoreCase);

            capi?.Event?.EnqueueMainThreadTask(() =>
            {
                if (!HandbookCategoryManager.TryAddPageCodeMatchToCategory(categoryCode, pageCode))
                {
                    DebugLog($"Drop rejected: Category {categoryCode} already contains page {pageCode} or addition failed.");
                    return;
                }

                DebugLog($"Drop accepted: Added page {pageCode} to category {categoryCode}.");

                if (sourceGroup != null && !string.Equals(categoryCode, draggingCategoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    GuiDialogHandbook removalDialog = state?.Dialog;
                    GuiComposer overview = state?.Overview;
                    GuiElementFlatList searchList = state?.SearchList ?? overview?.GetFlatList("stacklist");

                    if (HandbookCategoryManager.TryRemovePageFromGroup(removalDialog, overview, searchList, sourceGroup, draggingPage))
                    {
                        DebugLog($"Removed page {pageCode} from group {DescribePage(sourceGroup, sourceGroup?.PageCode)} after category drop.");
                    }
                }

                if (state != null)
                {
                    state.PendingScrollPosition = scrollToRestore;
                }

                if (dialog == null)
                {
                    return;
                }

                HandbookCategoryPatches.RebuildTabs(dialog);

                if (shouldReselect && HandbookCategoryManager.IsManagedCategory(categoryCode))
                {
                    dialog.selectTab(categoryCode);
                }
            }, $"handbookcategories-drop-{Guid.NewGuid():N}");

            return true;
        }

        private static bool TryHandleGroupDrop(int mouseX, int mouseY)
        {
            if (draggingState == null || draggingPage == null)
            {
                return false;
            }

            if (draggingPage is GroupHandbookPage)
            {
                return false;
            }

            if (!TryGetGroupDropTarget(draggingState, mouseX, mouseY, out GroupHandbookPage groupPage, out GuiElementFlatList targetList))
            {
                return false;
            }

            string pageCode = GetEffectivePageCode(draggingPage, draggingSlot);
            DebugLog($"Dropping page {pageCode} from {DescribeOrigin(draggingOrigin)} onto group {DescribePage(groupPage, groupPage?.PageCode)}. Item={DescribeItemstack(draggingSlot)}");

            DragState state = draggingState;
            GuiHandbookPage pageToAdd = draggingPage;
            DummySlot slot = draggingSlot;
            float? scrollToRestore = CaptureScrollPosition(state);

            if (state != null && targetList != null)
            {
                state.SearchList = targetList;
            }

            if (state?.Dialog != null)
            {
                suppressedGroupPageDialog = state.Dialog;
            }

            capi?.Event?.EnqueueMainThreadTask(() =>
            {
                if (state == null || pageToAdd == null || groupPage == null)
                {
                    return;
                }

                bool added = HandbookCategoryManager.TryAddPageToGroup(
                    state.Dialog,
                    state.Overview,
                    targetList,
                    groupPage,
                    pageToAdd);

                if (!added)
                {
                    DebugLog($"Group drop rejected: Unable to add page {DescribePage(pageToAdd, GetEffectivePageCode(pageToAdd, slot))} to group {DescribePage(groupPage, groupPage.PageCode)}.");
                    return;
                }

                DebugLog($"Group drop accepted: Added page {DescribePage(pageToAdd, GetEffectivePageCode(pageToAdd, slot))} to group {DescribePage(groupPage, groupPage.PageCode)}.");

                if (state != null)
                {
                    state.PendingScrollPosition = scrollToRestore;
                }
            }, $"handbookcategories-groupdrop-{Guid.NewGuid():N}");

            return true;
        }

        private static bool TryGetGroupDropTarget(DragState state, int mouseX, int mouseY, out GroupHandbookPage groupPage, out GuiElementFlatList list)
        {
            groupPage = null;
            list = state?.SearchList ?? state?.Overview?.GetFlatList("stacklist");

            ElementBounds bounds = list?.Bounds;
            ElementBounds parentBounds = bounds?.ParentBounds;
            ElementBounds insideBounds = list?.insideBounds;

            if (list == null || bounds == null || parentBounds == null || insideBounds == null)
            {
                return false;
            }

            if (!parentBounds.PointInside(mouseX, mouseY))
            {
                return false;
            }

            List<IFlatListItem> elements = list.Elements;
            if (elements == null || elements.Count == 0)
            {
                return false;
            }

            double currentY = insideBounds.absY;
            double cellHeight = GuiElement.scaled(list.unscaledCellHeight);
            double paddingY = GuiElement.scaled(list.unscalledYPad);
            double rowSpacing = GuiElement.scaled(list.unscaledCellHeight + list.unscaledCellSpacing);

            foreach (IFlatListItem element in elements)
            {
                if (!element.Visible)
                {
                    currentY += rowSpacing;
                    continue;
                }

                float rowY = (float)(5.0 + bounds.absY + currentY);
                double minY = rowY - paddingY;
                double maxY = rowY + cellHeight - paddingY;
                double minX = bounds.absX;
                double maxX = bounds.absX + bounds.InnerWidth;

                bool insideRow = mouseX > minX && mouseX <= maxX && mouseY >= minY && mouseY <= maxY;
                if (insideRow)
                {
                    if (element is not GroupHandbookPage group)
                    {
                        return false;
                    }

                    groupPage = group;
                    return true;
                }

                currentY += rowSpacing;
            }

            return false;
        }

        private static bool TryHandleGroupPageMouseDown(DragState state, int mouseX, int mouseY)
        {
            GuiDialogHandbook dialog = state?.Dialog;
            if (dialog == null)
            {
                return false;
            }

            if (!TryGetSearchEntryUnderMouse(state, mouseX, mouseY, out GuiHandbookPage page))
            {
                return false;
            }

            return HandbookCategoryManager.TryHandleGroupPageMouseDown(dialog, page);
        }

        private static bool TryBeginDragFromSearchList(DragState state, int mouseX, int mouseY)
        {
            if (!TryGetSearchEntryUnderMouse(state, mouseX, mouseY, out GuiHandbookPage page, out DummySlot slot))
            {
                return false;
            }

            SetPendingDrag(state, page, slot, mouseX, mouseY, DragOrigin.SearchList);
            return true;
        }

        private static bool TryGetSearchEntryUnderMouse(DragState state, int mouseX, int mouseY, out GuiHandbookPage page)
        {
            return TryGetSearchEntryUnderMouse(state, mouseX, mouseY, out page, out DummySlot _, requireSlot: false);
        }

        private static bool TryGetSearchEntryUnderMouse(DragState state, int mouseX, int mouseY, out GuiHandbookPage page, out DummySlot slot, bool requireSlot = true)
        {
            page = null;
            slot = null;

            ElementBounds detailBounds = state?.Detail?.Bounds;
            if (detailBounds != null && IsDetailViewVisible(state))
            {
                if (detailBounds.RequiresRecalculation)
                {
                    detailBounds.CalcWorldBounds();
                }

                if (detailBounds.PointInside(mouseX, mouseY))
                {
                    return false;
                }
            }

            GuiElementFlatList list = state?.SearchList ?? state?.Overview?.GetFlatList("stacklist");
            ElementBounds bounds = list?.Bounds;
            ElementBounds parentBounds = bounds?.ParentBounds;

            if (list == null || bounds == null || parentBounds == null)
            {
                return false;
            }

            if (!parentBounds.PointInside(mouseX, mouseY))
            {
                return false;
            }

            double currentY = list.insideBounds.absY;
            double cellHeight = GuiElement.scaled(list.unscaledCellHeight);
            double paddingY = GuiElement.scaled(list.unscalledYPad);

            foreach (IFlatListItem element in list.Elements)
            {
                if (!element.Visible)
                {
                    continue;
                }

                float rowY = (float)(5.0 + bounds.absY + currentY);
                double minY = rowY - paddingY;
                double maxY = rowY + cellHeight - paddingY;
                double minX = bounds.absX;
                double maxX = bounds.absX + bounds.InnerWidth;

                if (mouseX > minX && mouseX <= maxX && mouseY >= minY && mouseY <= maxY)
                {
                    page = element as GuiHandbookPage;
                    if (page == null)
                    {
                        return false;
                    }

                    slot = GetSlotForPage(page);
                    if (!requireSlot)
                    {
                        return true;
                    }

                    return slot?.Itemstack != null;
                }

                currentY += GuiElement.scaled(list.unscaledCellHeight + list.unscaledCellSpacing);
            }

            return false;
        }

        private static DummySlot GetSlotForPage(GuiHandbookPage page)
        {
            return page switch
            {
                GuiHandbookItemStackPage itemPage => itemPage.dummySlot,
                GuiHandbookMealRecipePage mealPage => mealPage.dummySlot,
                _ => null
            };
        }

        private static bool IsDetailViewVisible(DragState state)
        {
            if (state?.Dialog == null || BrowseHistoryField == null)
            {
                return false;
            }

            try
            {
                if (BrowseHistoryField.GetValue(state.Dialog) is Stack<BrowseHistoryElement> history && history.Count > 0)
                {
                    BrowseHistoryElement top = history.Peek();
                    return top?.Page != null && string.IsNullOrEmpty(top.SearchText);
                }
            }
            catch
            {
                // Ignore reflection issues and fall back to default behaviour.
            }

            return false;
        }

        private static bool TryBeginDragFromDetailIcon(DragState state, int mouseX, int mouseY)
        {
            if (!TryGetDetailIconUnderMouse(state, mouseX, mouseY, out GuiHandbookPage page, out DummySlot slot))
            {
                return false;
            }

            SetPendingDrag(state, page, slot, mouseX, mouseY, DragOrigin.DetailPage);
            return true;
        }

        private static bool TryGetDetailIconUnderMouse(DragState state, int mouseX, int mouseY, out GuiHandbookPage page, out DummySlot slot)
        {
            page = null;
            slot = null;

            GuiComposer detailComposer = state?.Detail;
            GuiElementRichtext richtext = state?.DetailRichtext ?? detailComposer?.GetRichtext("richtext");

            if (detailComposer == null || richtext == null)
            {
                return false;
            }

            ElementBounds detailBounds = detailComposer.Bounds;
            if (detailBounds == null)
            {
                return false;
            }

            if (detailBounds.RequiresRecalculation)
            {
                detailBounds.CalcWorldBounds();
            }

            if (!detailBounds.PointInside(mouseX, mouseY))
            {
                return false;
            }

            ElementBounds richtextBounds = richtext.Bounds;
            if (richtextBounds == null)
            {
                return false;
            }

            if (richtextBounds.RequiresRecalculation)
            {
                richtextBounds.CalcWorldBounds();
            }

            if (!richtextBounds.PointInside(mouseX, mouseY))
            {
                return false;
            }

            GuiHandbookPage currentDetailPage = GetCurrentDetailPage(state.Dialog);
            DummySlot pageSlot = GetSlotForPage(currentDetailPage);
            if (currentDetailPage == null || pageSlot?.Itemstack == null)
            {
                return false;
            }

            RichTextComponentBase iconComponent = GetPrimaryIconComponent(currentDetailPage, richtext.Components);
            if (iconComponent == null)
            {
                return false;
            }

            double localX = mouseX - richtextBounds.absX;
            double localY = mouseY - richtextBounds.absY;

            if (!IsPointInsideComponent(iconComponent, localX, localY))
            {
                return false;
            }

            GuiHandbookPage resolvedPage = currentDetailPage;
            DummySlot resolvedSlot = pageSlot;

            if (TryResolveDetailComponent(state.Dialog, currentDetailPage, iconComponent, localX, localY, out GuiHandbookPage componentPage, out DummySlot componentSlot))
            {
                if (componentPage != null)
                {
                    resolvedPage = componentPage;
                }

                if (componentSlot?.Itemstack != null)
                {
                    resolvedSlot = componentSlot;
                }
            }

            if (resolvedSlot?.Itemstack == null && resolvedPage is GuiHandbookItemStackPage itemPage && itemPage.Stack != null)
            {
                ItemStack clone = itemPage.Stack.Clone();
                if (clone != null)
                {
                    resolvedSlot = new DummySlot(clone);
                }
            }

            if (resolvedSlot?.Itemstack == null)
            {
                return false;
            }

            page = resolvedPage;
            slot = resolvedSlot;
            state.DetailRichtext = richtext;
            return true;
        }

        private static RichTextComponentBase GetPrimaryIconComponent(GuiHandbookPage page, RichTextComponentBase[] components)
        {
            if (components == null || components.Length == 0 || page == null)
            {
                return null;
            }

            if (page is GuiHandbookMealRecipePage)
            {
                return components.FirstOrDefault(component => component is MealstackTextComponent);
            }

            if (page is GuiHandbookItemStackPage)
            {
                return components.FirstOrDefault(component => component is ItemstackTextComponent);
            }

            return null;
        }

        private static bool IsPointInsideComponent(RichTextComponentBase component, double localX, double localY)
        {
            if (component == null)
            {
                return false;
            }

            LineRectangled[] bounds = component.BoundsPerLine;
            if (bounds == null || bounds.Length == 0)
            {
                return false;
            }

            double adjustedX = localX;
            double adjustedY = localY;

            if (component is MealstackTextComponent mealComponent)
            {
                Vec3f offset = mealComponent.renderOffset ?? new Vec3f();
                adjustedX += offset.X;
                adjustedY += offset.Y;
            }

            foreach (LineRectangled rect in bounds)
            {
                if (rect != null && rect.PointInside(adjustedX, adjustedY))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryResolveDetailComponent(GuiDialogHandbook dialog, GuiHandbookPage currentDetailPage, RichTextComponentBase component, double localX, double localY, out GuiHandbookPage page, out DummySlot slot)
        {
            page = null;
            slot = null;

            if (!TryGetStackFromComponent(component, localX, localY, out ItemStack stack))
            {
                return false;
            }

            GuiHandbookPage resolvedPage = FindPageForStack(dialog, stack);
            if (resolvedPage == null && component is ItemstackTextComponent)
            {
                resolvedPage = currentDetailPage;
            }
            if (resolvedPage == null)
            {
                return false;
            }

            ItemStack clone = stack.Clone();
            if (clone == null)
            {
                return false;
            }

            slot = new DummySlot(clone);
            page = resolvedPage;
            return true;
        }

        /// <summary>The item shown by a page component at the given point (relative to the page text), if any.</summary>
        private static bool TryGetStackFromComponent(RichTextComponentBase component, double localX, double localY, out ItemStack stack)
        {
            stack = null;
            if (component == null)
            {
                return false;
            }

            LineRectangled[] bounds = component.BoundsPerLine;
            if (bounds == null || bounds.Length == 0)
            {
                return false;
            }

            double adjustedX = localX;
            double adjustedY = localY;

            if (component is SlideshowItemstackTextComponent offsetSlideshow)
            {
                Vec3f offset = offsetSlideshow.renderOffset ?? new Vec3f();
                adjustedX += offset.X;
                adjustedY += offset.Y;
            }
            else if (component is MealstackTextComponent offsetMeal)
            {
                Vec3f offset = offsetMeal.renderOffset ?? new Vec3f();
                adjustedX += offset.X;
                adjustedY += offset.Y;
            }

            bool inside = false;
            foreach (LineRectangled rect in bounds)
            {
                if (rect != null && rect.PointInside(adjustedX, adjustedY))
                {
                    inside = true;
                    break;
                }
            }

            if (!inside)
            {
                return false;
            }

            stack = component switch
            {
                ItemstackTextComponent itemComponent => GetItemstackFromItemComponent(itemComponent),
                SlideshowItemstackTextComponent slideshowComponent => GetItemstackFromSlideshowComponent(slideshowComponent),
                SlideshowGridRecipeTextComponent gridComponent => GetItemstackFromGridComponent(gridComponent, adjustedX, adjustedY),
                MealstackTextComponent mealComponent => GetItemstackFromMealComponent(mealComponent),
                _ => null
            };

            return stack != null;
        }

        private static readonly FieldInfo OverviewGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "overviewGui");
        private static readonly FieldInfo DetailViewGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "detailViewGui");

        /// <summary>
        /// The item under the mouse in an open handbook: a row of the list, or any item picture on the
        /// open page (its own icon, recipe ingredients and outputs, slideshows). Used by the R/U lookup
        /// keys, so it works whether or not drag and drop is switched on.
        /// </summary>
        internal static bool TryGetHoveredHandbookStack(GuiDialogHandbook dialog, int mouseX, int mouseY, out ItemStack stack)
        {
            stack = null;
            if (dialog == null || !dialog.IsOpened())
            {
                return false;
            }

            var state = new DragState(dialog)
            {
                Overview = OverviewGuiField?.GetValue(dialog) as GuiComposer,
                Detail = DetailViewGuiField?.GetValue(dialog) as GuiComposer
            };

            if (IsDetailViewVisible(state))
            {
                return TryGetDetailStackUnderMouse(state, mouseX, mouseY, out stack);
            }

            if (state.Overview == null
                || !TryGetSearchEntryUnderMouse(state, mouseX, mouseY, out GuiHandbookPage page, out DummySlot slot, requireSlot: false))
            {
                return false;
            }

            stack = slot?.Itemstack ?? (page as GuiHandbookItemStackPage)?.Stack;
            return stack != null;
        }

        private static bool TryGetDetailStackUnderMouse(DragState state, int mouseX, int mouseY, out ItemStack stack)
        {
            stack = null;
            GuiElementRichtext richtext = state.Detail?.GetRichtext("richtext");
            ElementBounds richtextBounds = richtext?.Bounds;
            if (richtext?.Components == null || richtextBounds == null)
            {
                return false;
            }

            if (richtextBounds.RequiresRecalculation)
            {
                richtextBounds.CalcWorldBounds();
            }

            // The page text scrolls inside a clip area; only the visible part counts.
            ElementBounds clipBounds = richtextBounds.ParentBounds ?? richtextBounds;
            if (!clipBounds.PointInside(mouseX, mouseY) || !richtextBounds.PointInside(mouseX, mouseY))
            {
                return false;
            }

            double localX = mouseX - richtextBounds.absX;
            double localY = mouseY - richtextBounds.absY;

            foreach (RichTextComponentBase component in richtext.Components)
            {
                if (component is ItemstackTextComponent or SlideshowItemstackTextComponent or SlideshowGridRecipeTextComponent or MealstackTextComponent
                    && TryGetStackFromComponent(component, localX, localY, out stack))
                {
                    return true;
                }
            }

            stack = null;
            return false;
        }

        private static ItemStack GetItemstackFromItemComponent(ItemstackTextComponent component)
        {
            if (ItemstackTextComponentSlotField?.GetValue(component) is DummySlot slot)
            {
                return slot.Itemstack;
            }

            return null;
        }

        private static ItemStack GetItemstackFromSlideshowComponent(SlideshowItemstackTextComponent component)
        {
            ItemStack stack = null;

            if (SlideshowItemstackSlotField?.GetValue(component) is ItemSlot slot)
            {
                stack = slot?.Itemstack;
            }

            if (stack == null)
            {
                ItemStack[] stacks = component.Itemstacks;
                if (stacks != null && stacks.Length > 0)
                {
                    stack = stacks[0];
                }
            }

            return stack;
        }

        private static ItemStack GetItemstackFromMealComponent(MealstackTextComponent component)
        {
            if (MealstackSlotField?.GetValue(component) is DummySlot slot)
            {
                return slot.Itemstack;
            }

            return null;
        }

        private static ItemStack GetItemstackFromGridComponent(SlideshowGridRecipeTextComponent component, double localX, double localY)
        {
            LineRectangled[] bounds = component.BoundsPerLine;
            if (bounds == null || bounds.Length == 0)
            {
                return null;
            }

            LineRectangled rect = bounds[0];
            if (rect == null)
            {
                return null;
            }

            double relativeX = localX - rect.X;
            double relativeY = localY - rect.Y;
            if (relativeX < 0.0 || relativeY < 0.0)
            {
                return null;
            }

            double size = GridRecipeSizeField != null ? (double)GridRecipeSizeField.GetValue(component) : 0.0;
            if (size <= 0.0)
            {
                return null;
            }

            double spacing = size + 3.0;
            int column = (int)(relativeX / spacing);
            int row = (int)(relativeY / spacing);

            GridRecipeAndUnnamedIngredients visibleRecipe = component.CurrentVisibleRecipe;
            if (visibleRecipe == null)
            {
                GridRecipeAndUnnamedIngredients[] allRecipes = component.GridRecipesAndUnnamedIngredients;
                if (allRecipes == null || allRecipes.Length == 0)
                {
                    return null;
                }

                visibleRecipe = allRecipes[0];
            }

            GridRecipe recipe = visibleRecipe?.Recipe;
            if (recipe == null)
            {
                return null;
            }

            if (column < 0 || column >= recipe.Width || row < 0 || row >= recipe.Height)
            {
                return null;
            }

            CraftingRecipeIngredient ingredient = recipe.GetElementInGrid(row, column, recipe.ResolvedIngredients, recipe.Width);
            if (ingredient == null)
            {
                return null;
            }

            ItemStack stack = null;
            int gridIndex = recipe.GetGridIndex(row, column, recipe.ResolvedIngredients, recipe.Width);
            Dictionary<int, ItemStack[]> unnamed = visibleRecipe.UnnamedIngredients;

            if (unnamed != null && unnamed.TryGetValue(gridIndex, out ItemStack[] variants) && variants != null && variants.Length > 0)
            {
                int variantIndex = GetGridVariantIndex(component, column, row, variants.Length);
                ItemStack variant = variants[Math.Clamp(variantIndex, 0, variants.Length - 1)];
                stack = variant?.Clone();
            }
            else if (ingredient.ResolvedItemStack != null)
            {
                stack = ingredient.ResolvedItemStack.Clone();
            }

            if (stack != null)
            {
                stack.StackSize = Math.Max(ingredient.Quantity, 1);
            }

            return stack;
        }

        private static int GetGridVariantIndex(SlideshowGridRecipeTextComponent component, int column, int row, int variantCount)
        {
            if (variantCount <= 0)
            {
                return 0;
            }

            int secondCounter = 0;
            if (GridRecipeSecondCounterField != null)
            {
                secondCounter = Math.Abs((int)GridRecipeSecondCounterField.GetValue(component));
            }

            if (GridRecipeVariantSequenceField?.GetValue(null) is int[][,] sequences && sequences.Length > 0)
            {
                int index = secondCounter % sequences.Length;
                int[,] sequence = sequences[index];
                if (sequence != null)
                {
                    int value = sequence[column, row];
                    return Math.Abs(value) % variantCount;
                }
            }

            return secondCounter % variantCount;
        }

        private static GuiHandbookPage FindPageForStack(GuiDialogHandbook dialog, ItemStack stack)
        {
            if (dialog == null || stack == null)
            {
                return null;
            }

            // Attribute-variant items (Attribute Rendering Library, e.g. Quivers and Sheaths Fork) can point a stack
            // at a different page through IHandBookPageCodeProvider, just like vanilla's own handbook links do.
            string providerPageCode = AttributeRenderingLibraryCompat.GetProviderPageCode(stack);
            GuiHandbookPage page = TryGetPageByCode(dialog, providerPageCode);
            if (page != null)
            {
                return page;
            }

            string pageCode = GuiHandbookItemStackPage.PageCodeForStack(stack);
            page = TryGetPageByCode(dialog, pageCode);
            if (page != null)
            {
                return page;
            }

            if (stack.Collectible != null)
            {
                try
                {
                    var baseStack = new ItemStack(stack.Collectible);
                    pageCode = GuiHandbookItemStackPage.PageCodeForStack(baseStack);
                    page = TryGetPageByCode(dialog, pageCode);
                    if (page != null)
                    {
                        return page;
                    }
                }
                catch
                {
                    // Ignore failures when constructing a fallback stack.
                }
            }

            return null;
        }

        private static GuiHandbookPage TryGetPageByCode(GuiDialogHandbook dialog, string pageCode)
        {
            if (dialog == null || string.IsNullOrWhiteSpace(pageCode))
            {
                return null;
            }

            try
            {
                if (PageNumberByPageCodeField?.GetValue(dialog) is Dictionary<string, int> pageLookup
                    && AllPagesField?.GetValue(dialog) is List<GuiHandbookPage> allPages
                    && allPages != null)
                {
                    if (pageLookup.TryGetValue(pageCode, out int index) && index >= 0 && index < allPages.Count)
                    {
                        return allPages[index];
                    }

                    string normalized = pageCode.ToLowerInvariant();
                    if (!string.Equals(pageCode, normalized, StringComparison.Ordinal) && pageLookup.TryGetValue(normalized, out index)
                        && index >= 0 && index < allPages.Count)
                    {
                        return allPages[index];
                    }

                    return allPages.FirstOrDefault(existing => existing != null
                        && !string.IsNullOrEmpty(existing.PageCode)
                        && string.Equals(existing.PageCode, pageCode, StringComparison.OrdinalIgnoreCase));
                }
            }
            catch
            {
                // Ignore reflection issues and fall back to null.
            }

            return null;
        }

        private static GuiHandbookPage GetCurrentDetailPage(GuiDialogHandbook dialog)
        {
            if (dialog == null || BrowseHistoryField == null)
            {
                return null;
            }

            try
            {
                if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history && history.Count > 0)
                {
                    return history.Peek()?.Page;
                }
            }
            catch
            {
                // Ignore reflection errors and return null.
            }

            return null;
        }

        private static bool TryGetCategoryUnderMouse(DragState state, int mouseX, int mouseY, out HandbookTab tab)
        {
            tab = null;

            GuiElementVerticalTabs tabsElement = GetActiveTabsElement(state);
            ElementBounds bounds = tabsElement?.Bounds;
            if (tabsElement == null || bounds == null)
            {
                return false;
            }

            if (bounds.RequiresRecalculation)
            {
                bounds.CalcWorldBounds();
            }

            GuiTab[] tabs = TabsField?.GetValue(tabsElement) as GuiTab[];
            int[] tabWidths = TabWidthsField?.GetValue(tabsElement) as int[];
            if (tabs == null || tabWidths == null)
            {
                return false;
            }

            double tabHeight = TabHeightField != null ? (double)TabHeightField.GetValue(tabsElement) : GuiElement.scaled(25.0);
            double spacing = GuiElement.scaled(UnscaledTabSpacingField != null ? (double)UnscaledTabSpacingField.GetValue(tabsElement) : 5.0);
            double totalWidth = bounds.InnerWidth + 1.0;
            int localX = mouseX - (int)bounds.absX;
            int localY = mouseY - (int)bounds.absY;
            double currentY = 0.0;

            for (int i = 0; i < tabs.Length; i++)
            {
                GuiTab candidate = tabs[i];
                if (candidate == null)
                {
                    continue;
                }

                currentY += candidate.PaddingTop;
                bool insideX = localX > totalWidth - tabWidths[i] - 3 && localX < totalWidth;
                bool insideY = localY > currentY && localY < currentY + tabHeight + spacing;

                if (insideX && insideY)
                {
                    tab = candidate as HandbookTab;
                    return tab != null;
                }

                currentY += tabHeight + spacing;
            }

            return false;
        }

        private static GuiElementVerticalTabs GetActiveTabsElement(DragState state)
        {
            if (state == null)
            {
                return null;
            }

            GuiElementVerticalTabs detailTabs = state.DetailTabsElement ?? state.Detail?.GetVerticalTab("verticalTabs");
            GuiElementVerticalTabs overviewTabs = state.OverviewTabsElement ?? state.Overview?.GetVerticalTab("verticalTabs");

            if (IsDetailViewVisible(state) && detailTabs != null)
            {
                return detailTabs;
            }

            return overviewTabs ?? detailTabs;
        }

        private static void SetPendingDrag(DragState state, GuiHandbookPage page, DummySlot slot, int mouseX, int mouseY, DragOrigin origin)
        {
            pendingState = state;
            pendingPage = page;
            pendingSlot = slot;
            pendingCategoryCode = state?.Dialog?.currentCatgoryCode;
            pendingStartX = mouseX;
            pendingStartY = mouseY;
            pendingOrigin = origin;
            pendingGroupPage = ResolveGroupContextForDrag(state, pendingCategoryCode, page);
        }

        private static GroupHandbookPage ResolveGroupContextForDrag(DragState state, string categoryCode, GuiHandbookPage page)
        {
            if (state?.Dialog is not GuiDialogSurvivalHandbook dialog || page == null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(categoryCode)
                && HandbookCategoryManager.TryGetActiveGroupContext(dialog, categoryCode, out GroupHandbookPage contextualGroup, out _)
                && IsPageInGroup(contextualGroup, page))
            {
                return contextualGroup;
            }

            string currentCategory = dialog.currentCatgoryCode;
            if (!string.IsNullOrEmpty(currentCategory)
                && !string.Equals(currentCategory, categoryCode, StringComparison.OrdinalIgnoreCase)
                && HandbookCategoryManager.TryGetActiveGroupContext(dialog, currentCategory, out GroupHandbookPage activeGroup, out _)
                && IsPageInGroup(activeGroup, page))
            {
                return activeGroup;
            }

            GuiHandbookPage detailPage = GetCurrentDetailPage(dialog);
            if (detailPage is GroupHandbookPage detailGroup && IsPageInGroup(detailGroup, page))
            {
                return detailGroup;
            }

            return null;
        }

        private static bool IsFrontmostHandbookDialog(GuiDialogHandbook dialog)
        {
            if (dialog == null || capi?.Gui?.OpenedGuis == null)
            {
                return false;
            }

            foreach (GuiDialog openDialog in Enumerable.Reverse(capi.Gui.OpenedGuis))
            {
                if (openDialog is GuiDialogHandbook)
                {
                    return ReferenceEquals(openDialog, dialog);
                }
            }

            return false;
        }

        private static bool IsShiftKeyHeld()
        {
            bool[] keys = capi?.Input?.KeyboardKeyStateRaw;
            if (keys == null)
            {
                return false;
            }

            int leftIndex = (int)GlKeys.ShiftLeft;
            int rightIndex = (int)GlKeys.ShiftRight;

            bool leftDown = leftIndex >= 0 && leftIndex < keys.Length && keys[leftIndex];
            bool rightDown = rightIndex >= 0 && rightIndex < keys.Length && keys[rightIndex];

            return leftDown || rightDown;
        }

        private static GroupClickModifierAction GetCurrentGroupClickModifierAction()
        {
            return GetGroupClickModifierAction(IsShiftKeyHeld(), IsCtrlKeyHeld());
        }

        private static GroupClickModifierAction GetGroupClickModifierAction(bool shiftHeld, bool ctrlHeld)
        {
            if (shiftHeld && ctrlHeld)
            {
                return GroupClickModifierAction.ShiftCtrl;
            }

            if (ctrlHeld)
            {
                return GroupClickModifierAction.Ctrl;
            }

            if (shiftHeld)
            {
                return GroupClickModifierAction.Shift;
            }

            return GroupClickModifierAction.None;
        }

        private static bool IsCtrlKeyHeld()
        {
            bool[] keys = capi?.Input?.KeyboardKeyStateRaw;
            if (keys == null)
            {
                return false;
            }

            int leftIndex = (int)GlKeys.ControlLeft;
            int rightIndex = (int)GlKeys.ControlRight;

            bool leftDown = leftIndex >= 0 && leftIndex < keys.Length && keys[leftIndex];
            bool rightDown = rightIndex >= 0 && rightIndex < keys.Length && keys[rightIndex];

            return leftDown || rightDown;
        }

        private static void ResetDrag(bool preserveSuppression = false)
        {
            isDragging = false;
            draggingState = null;
            draggingPage = null;
            draggingSlot = null;
            draggingCategoryCode = null;
            draggingOrigin = DragOrigin.None;
            draggingGroupPage = null;
            dropHandledByMouseUp = false;
            if (!preserveSuppression)
            {
                suppressListClick = false;
                suppressedGroupPageDialog = null;
            }
            wasLeftDown = false;
            ResetPending();
        }

        private static void ResetPending()
        {
            pendingState = null;
            pendingPage = null;
            pendingSlot = null;
            pendingCategoryCode = null;
            pendingOrigin = DragOrigin.None;
            pendingGroupPage = null;
        }

        private static void DebugLog(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            if (capi?.Logger != null)
            {
                capi.Logger.VerboseDebug("[HandbookCategories] {0}", message);
            }
        }

        private static string DescribeOrigin(DragOrigin origin)
        {
            return origin switch
            {
                DragOrigin.SearchList => "search list",
                DragOrigin.DetailPage => "detail page",
                _ => "unknown"
            };
        }

        private static string DescribePage(GuiHandbookPage page, string effectiveCode)
        {
            if (page == null)
            {
                return "null";
            }

            string rawCode = string.IsNullOrWhiteSpace(page.PageCode) ? "<none>" : page.PageCode;
            string resolvedCode = string.IsNullOrWhiteSpace(effectiveCode) ? "<none>" : effectiveCode;
            return $"{page.GetType().Name}(Raw={rawCode}, Effective={resolvedCode})";
        }

        private static string DescribeItemstack(DummySlot slot)
        {
            ItemStack stack = slot?.Itemstack;
            if (stack == null)
            {
                return "<none>";
            }

            string code = stack.Collectible?.Code?.ToShortString();
            if (string.IsNullOrWhiteSpace(code))
            {
                code = stack.ToString();
            }

            int quantity = stack.StackSize;
            return string.IsNullOrWhiteSpace(code) ? $"Unknown x{quantity}" : $"{code} x{quantity}";
        }

        private static string DescribeCategory(string categoryCode)
        {
            return string.IsNullOrWhiteSpace(categoryCode) ? "<none>" : categoryCode;
        }

        private static bool IsHandbookObscured(DragState state, int mouseX, int mouseY)
        {
            GuiDialog dialog = state?.Dialog;
            if (dialog?.Composers == null)
            {
                return false;
            }

            foreach (GuiComposer composer in dialog.Composers.Values)
            {
                if (composer == null || ReferenceEquals(composer, state.Overview))
                {
                    continue;
                }

                if (ReferenceEquals(composer, state.Detail))
                {
                    continue;
                }

                ElementBounds bounds = composer.Bounds;
                if (bounds == null)
                {
                    continue;
                }

                if (bounds.RequiresRecalculation)
                {
                    bounds.CalcWorldBounds();
                }

                if (bounds.PointInside(mouseX, mouseY))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsMouseInsideDialog(GuiDialog dialog, int mouseX, int mouseY)
        {
            if (dialog?.Composers == null)
            {
                return false;
            }

            foreach (GuiComposer composer in dialog.Composers.Values)
            {
                ElementBounds bounds = composer?.Bounds;
                if (bounds == null)
                {
                    continue;
                }

                if (bounds.RequiresRecalculation)
                {
                    bounds.CalcWorldBounds();
                }

                if (bounds.PointInside(mouseX, mouseY))
                {
                    return true;
                }
            }

            GuiComposer singleComposer = dialog.SingleComposer;
            ElementBounds singleBounds = singleComposer?.Bounds;
            if (singleBounds != null)
            {
                if (singleBounds.RequiresRecalculation)
                {
                    singleBounds.CalcWorldBounds();
                }

                if (singleBounds.PointInside(mouseX, mouseY))
                {
                    return true;
                }
            }

            return false;
        }

        private static void TryHandleRemoval(int mouseX, int mouseY)
        {
            if (draggingPage == null || draggingState?.Dialog is not GuiDialogSurvivalHandbook dialog)
            {
                return;
            }

            if (IsMouseInsideHandbookGui(draggingState, mouseX, mouseY))
            {
                return;
            }

            string originalCategoryCode = draggingCategoryCode;
            string dialogCategory = dialog.currentCatgoryCode;
            GroupHandbookPage sourceGroup = draggingGroupPage;

            if (sourceGroup == null && !string.IsNullOrEmpty(originalCategoryCode)
                && HandbookCategoryManager.TryGetActiveGroupContext(dialog, originalCategoryCode, out GroupHandbookPage contextualGroup, out _)
                && IsPageInGroup(contextualGroup, draggingPage))
            {
                sourceGroup = contextualGroup;
            }

            if (sourceGroup == null
                && HandbookCategoryManager.TryGetActiveGroupContext(dialog, dialogCategory, out GroupHandbookPage activeGroup, out _)
                && IsPageInGroup(activeGroup, draggingPage))
            {
                sourceGroup = activeGroup;
            }

            string categoryCode = sourceGroup?.HiddenCategoryCode ?? originalCategoryCode;
            bool categoryManaged = HandbookCategoryManager.IsManagedCategory(categoryCode);

            if (sourceGroup == null)
            {
                if (string.IsNullOrEmpty(categoryCode) || !categoryManaged)
                {
                    return;
                }

                if (!string.Equals(dialogCategory, categoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (!IsPageInCategory(categoryCode, draggingPage))
                {
                    return;
                }
            }
            else
            {
                if (!IsPageInGroup(sourceGroup, draggingPage))
                {
                    return;
                }

                string hiddenCode = sourceGroup.HiddenCategoryCode;
                if (!string.IsNullOrEmpty(hiddenCode)
                    && !string.Equals(dialogCategory, hiddenCode, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(dialogCategory, originalCategoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                categoryCode = hiddenCode ?? categoryCode;
                categoryManaged = HandbookCategoryManager.IsManagedCategory(categoryCode);
            }

            string pageCode = GetEffectivePageCode(draggingPage, draggingSlot);
            if (string.IsNullOrWhiteSpace(pageCode))
            {
                return;
            }

            DragState state = draggingState;
            GuiHandbookPage pageToRemove = draggingPage;
            GroupHandbookPage groupToModify = sourceGroup;
            float? scrollToRestore = CaptureScrollPosition(state);
            string removalCategoryCode = groupToModify?.HiddenCategoryCode ?? categoryCode;
            bool removalCategoryManaged = HandbookCategoryManager.IsManagedCategory(removalCategoryCode);
            string targetCategoryAfterRemoval = sourceGroup?.HiddenCategoryCode ?? dialogCategory;

            capi?.Event?.EnqueueMainThreadTask(() =>
            {
                bool handledRemoval = false;

                if (groupToModify != null)
                {
                    GuiDialogHandbook removalDialog = state?.Dialog;
                    GuiComposer overview = state?.Overview;
                    GuiElementFlatList searchList = state?.SearchList ?? overview?.GetFlatList("stacklist");

                    handledRemoval = HandbookCategoryManager.TryRemovePageFromGroup(removalDialog, overview, searchList, groupToModify, pageToRemove);
                }
                else if (removalCategoryManaged)
                {
                    handledRemoval = HandbookCategoryManager.TryAddForbiddenPageCodeToCategory(removalCategoryCode, pageCode);
                }

                if (!handledRemoval)
                {
                    return;
                }

                if (state != null)
                {
                    state.PendingScrollPosition = scrollToRestore;
                }

                HandbookCategoryPatches.RebuildTabs(dialog);

                if (sourceGroup != null && !string.IsNullOrEmpty(targetCategoryAfterRemoval))
                {
                    dialog.selectTab(targetCategoryAfterRemoval);
                }
                else if (removalCategoryManaged
                    && string.Equals(dialog.currentCatgoryCode, removalCategoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    dialog.selectTab(removalCategoryCode);
                }
            }, $"handbookcategories-remove-{Guid.NewGuid():N}");
        }

        private static string GetEffectivePageCode(GuiHandbookPage page, DummySlot slot)
        {
            string pageCode = page?.PageCode;
            if (!string.IsNullOrWhiteSpace(pageCode))
            {
                return pageCode;
            }

            ItemStack stack = slot?.Itemstack;
            if (stack == null && page is GuiHandbookItemStackPage itemPage)
            {
                stack = itemPage.Stack;
            }

            if (stack == null)
            {
                return string.Empty;
            }

            try
            {
                return GuiHandbookItemStackPage.PageCodeForStack(stack);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static float? CaptureScrollPosition(DragState state)
        {
            GuiComposer overview = state?.Overview;
            GuiElementScrollbar scrollbar = overview?.GetScrollbar("scrollbar");

            if (scrollbar == null)
            {
                return null;
            }

            float position = scrollbar.CurrentYPosition;
            return float.IsNaN(position) ? null : position;
        }

        private static void TryRestorePendingScroll(DragState state)
        {
            if (state?.PendingScrollPosition is not float target)
            {
                return;
            }

            try
            {
                GuiComposer overview = state.Overview;
                GuiElementFlatList list = state.SearchList ?? overview?.GetFlatList("stacklist");
                GuiElementScrollbar scrollbar = overview?.GetScrollbar("scrollbar");

                if (list == null || scrollbar == null)
                {
                    return;
                }

                ElementBounds listBounds = list.Bounds;
                if (listBounds != null && listBounds.RequiresRecalculation)
                {
                    listBounds.CalcWorldBounds();
                }

                ElementBounds insideBounds = list.insideBounds;
                if (insideBounds != null && insideBounds.RequiresRecalculation)
                {
                    insideBounds.CalcWorldBounds();
                }

                double visibleHeight = listBounds?.InnerHeight ?? 0.0;
                double totalHeight = insideBounds?.fixedHeight ?? 0.0;

                float clamped = float.IsNaN(target)
                    ? 0f
                    : Math.Clamp(target, 0f, (float)Math.Max(0.0, totalHeight - visibleHeight));

                scrollbar.CurrentYPosition = clamped;
                scrollbar.TriggerChanged();
            }
            finally
            {
                state.PendingScrollPosition = null;
            }
        }

        private static bool IsMouseInsideHandbookGui(DragState state, int mouseX, int mouseY)
        {
            bool evaluatedBounds = false;

            if (state?.Dialog?.Composers != null)
            {
                foreach (GuiComposer composer in state.Dialog.Composers.Values)
                {
                    ElementBounds composerBounds = composer?.Bounds;
                    if (composerBounds == null)
                    {
                        continue;
                    }

                    evaluatedBounds = true;

                    if (composerBounds.RequiresRecalculation)
                    {
                        composerBounds.CalcWorldBounds();
                    }

                    if (composerBounds.PointInside(mouseX, mouseY))
                    {
                        return true;
                    }
                }
            }

            ElementBounds overviewBounds = state?.Overview?.Bounds;
            if (overviewBounds != null)
            {
                evaluatedBounds = true;

                if (overviewBounds.RequiresRecalculation)
                {
                    overviewBounds.CalcWorldBounds();
                }

                if (overviewBounds.PointInside(mouseX, mouseY))
                {
                    return true;
                }
            }

            ElementBounds detailBounds = state?.Detail?.Bounds;
            if (detailBounds != null)
            {
                evaluatedBounds = true;

                if (detailBounds.RequiresRecalculation)
                {
                    detailBounds.CalcWorldBounds();
                }

                if (detailBounds.PointInside(mouseX, mouseY))
                {
                    return true;
                }
            }

            return !evaluatedBounds;
        }

        private static bool IsPageInGroup(GroupHandbookPage group, GuiHandbookPage page)
        {
            if (group == null || page == null)
            {
                return false;
            }

            string targetCode = page.PageCode;

            foreach (GuiHandbookPage member in group.Members)
            {
                if (member == null)
                {
                    continue;
                }

                if (ReferenceEquals(member, page))
                {
                    return true;
                }

                if (!string.IsNullOrEmpty(targetCode)
                    && !string.IsNullOrEmpty(member.PageCode)
                    && string.Equals(member.PageCode, targetCode, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsPageInCategory(string categoryCode, GuiHandbookPage page)
        {
            if (string.IsNullOrEmpty(categoryCode) || page == null)
            {
                return false;
            }

            if (!HandbookCategoryManager.TryGetCategoryPages(categoryCode, out List<GuiHandbookPage> pages) || pages == null)
            {
                return false;
            }

            string pageCode = page.PageCode;
            if (string.IsNullOrEmpty(pageCode))
            {
                return pages.Contains(page);
            }

            return pages.Any(existing => existing != null && string.Equals(existing.PageCode, pageCode, StringComparison.OrdinalIgnoreCase));
        }

    }
}
