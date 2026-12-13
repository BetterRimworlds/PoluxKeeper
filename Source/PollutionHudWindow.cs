/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 *
 */

using System;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// A Window draws above the play UI. GUI.DragWindow moves it, and the click
// never reaches the map selection box.
public sealed class PollutionHudWindow : Window
{
    private const float HorizontalPadding = 10f;
    private const float VerticalPadding = 4f;
    private const float LineSpacing = 2f;
    private const float DragSlopSqr = 0.25f;
    private const float ClickDragSlopSqr = 16f;

    private static readonly Color BackdropColor = new Color(0f, 0f, 0f, 0.58f);

    private static PollutionHudWindow instance;

    private string label = string.Empty;
    private Color color = Color.white;
    private float primaryHeight;
    private string secondaryLabel = string.Empty;
    private Color secondaryColor = Color.white;
    private float secondaryHeight;
    private float width = 1f;
    private float height = 1f;
    private Action onClick;
    private bool positionDirty;
    private bool mouseDownInside;
    private bool draggedThisPress;
    private Vector2 mouseDownWindowPos;
    private Vector2 mouseDownUiPos;

    public PollutionHudWindow()
    {
        layer = WindowLayer.GameUI;
        doWindowBackground = false;
        drawShadow = false;
        doCloseX = false;
        doCloseButton = false;
        closeOnAccept = false;
        closeOnCancel = false;
        closeOnClickedOutside = false;
        preventCameraMotion = false;
        absorbInputAroundWindow = false;
        focusWhenOpened = false;
        draggable = true;
        drawInScreenshotMode = false;
        soundAppear = null;
        soundClose = null;
    }

    protected override float Margin => 0f;

    public static void Present(
        string label,
        Color color,
        Vector2 textSize,
        Action onClick = null,
        string secondaryLabel = null,
        Color secondaryColor = default,
        Vector2 secondarySize = default)
    {
        if (instance == null)
            instance = new PollutionHudWindow();

        instance.Sync(label, color, textSize, onClick, secondaryLabel, secondaryColor, secondarySize);
        if (!instance.IsOpen)
            Find.WindowStack.Add(instance);
    }

    public static void Dismiss()
    {
        if (instance != null && instance.IsOpen)
            instance.Close(false);
    }

    public override void PostClose()
    {
        base.PostClose();
        mouseDownInside = false;
        draggedThisPress = false;
        onClick = null;
    }

    public override void WindowUpdate()
    {
        base.WindowUpdate();
        if (!PollutionHudMapComponent.WantsHud())
            Dismiss();
    }

    public override void WindowOnGUI()
    {
        windowRect.width = Mathf.Max(1f, width);
        windowRect.height = Mathf.Max(1f, height);
        windowRect = Clamp(windowRect).Rounded();

        Event current = Event.current;
        if (current.type == EventType.MouseDown &&
            current.button == 0 &&
            !windowRect.Contains(UI.MousePositionOnUIInverted))
        {
            mouseDownInside = false;
            draggedThisPress = false;
        }

        Vector2 before = windowRect.position;
        base.WindowOnGUI();
        if ((windowRect.position - before).sqrMagnitude > DragSlopSqr)
        {
            PoluxKeeper.Settings?.RememberPollutionHudAnchor(windowRect.position);
            positionDirty = true;
            draggedThisPress = true;
        }

        if (current.rawType == EventType.MouseUp && current.button == 0)
        {
            if (positionDirty)
            {
                positionDirty = false;
                LoadedModManager.GetMod<PoluxKeeper>().WriteSettings();
            }

            if (mouseDownInside)
                TryCompleteClick(windowRect.Contains(UI.MousePositionOnUIInverted));
        }
    }

    public override void DoWindowContents(Rect inRect)
    {
        Event current = Event.current;
        if (current.button == 0)
        {
            if (current.type == EventType.MouseDown && Mouse.IsOver(inRect))
            {
                mouseDownInside = true;
                draggedThisPress = false;
                mouseDownWindowPos = windowRect.position;
                mouseDownUiPos = UI.MousePositionOnUIInverted;
            }
            else if (mouseDownInside && current.type == EventType.MouseDrag)
            {
                if ((UI.MousePositionOnUIInverted - mouseDownUiPos).sqrMagnitude > ClickDragSlopSqr)
                    draggedThisPress = true;
            }
            else if (mouseDownInside && current.type == EventType.MouseUp)
            {
                TryCompleteClick(Mouse.IsOver(inRect));
            }
        }

        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        bool oldWordWrap = Text.WordWrap;
        Color oldColor = GUI.color;
        try
        {
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.WordWrap = false;
            Widgets.DrawBoxSolid(inRect, BackdropColor);
            Widgets.DrawHighlightIfMouseover(inRect);
            if (onClick != null && Mouse.IsOver(inRect))
                TooltipHandler.TipRegion(inRect, "PoluxKeeper_PollutionHudCycleTooltip".Translate());

            bool hasPrimary = !string.IsNullOrEmpty(label);
            bool hasSecondary = !string.IsNullOrEmpty(secondaryLabel);
            if (hasPrimary && hasSecondary)
            {
                float y = inRect.y + VerticalPadding;
                Text.Font = GameFont.Medium;
                GUI.color = color;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, primaryHeight), label);

                y += primaryHeight + LineSpacing;
                Text.Font = GameFont.Small;
                GUI.color = secondaryColor;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, secondaryHeight), secondaryLabel);
            }
            else if (hasPrimary)
            {
                Text.Font = GameFont.Medium;
                GUI.color = color;
                Widgets.Label(inRect, label);
            }
            else if (hasSecondary)
            {
                Text.Font = GameFont.Small;
                GUI.color = secondaryColor;
                Widgets.Label(inRect, secondaryLabel);
            }
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWordWrap;
            GUI.color = oldColor;
        }
    }

    private void TryCompleteClick(bool isOver)
    {
        Vector2 uiPos = UI.MousePositionOnUIInverted;
        bool moved = draggedThisPress ||
            (windowRect.position - mouseDownWindowPos).sqrMagnitude > DragSlopSqr ||
            (uiPos - mouseDownUiPos).sqrMagnitude > ClickDragSlopSqr;
        mouseDownInside = false;
        draggedThisPress = false;

        if (!moved && isOver)
            onClick?.Invoke();
    }

    protected override void SetInitialSizeAndPosition()
    {
        float boxWidth = Mathf.Max(1f, width);
        float boxHeight = Mathf.Max(1f, height);
        float x;
        float y;
        if (PoluxKeeper.Settings != null && PoluxKeeper.Settings.TryGetPollutionHudAnchor(out Vector2 anchor))
        {
            x = anchor.x * UI.screenWidth;
            y = anchor.y * UI.screenHeight;
        }
        else
        {
            x = UI.screenWidth - boxWidth;
            y = 0f;
        }

        windowRect = Clamp(new Rect(x, y, boxWidth, boxHeight)).Rounded();
    }

    private void Sync(
        string newLabel,
        Color newColor,
        Vector2 textSize,
        Action newOnClick,
        string newSecondaryLabel,
        Color newSecondaryColor,
        Vector2 newSecondarySize)
    {
        label = newLabel ?? string.Empty;
        color = newColor;
        secondaryLabel = newSecondaryLabel ?? string.Empty;
        secondaryColor = newSecondaryColor;
        onClick = newOnClick;

        bool hasPrimary = !string.IsNullOrEmpty(label);
        bool hasSecondary = !string.IsNullOrEmpty(secondaryLabel);

        primaryHeight = hasPrimary ? textSize.y : 0f;
        secondaryHeight = hasSecondary ? newSecondarySize.y : 0f;

        float contentWidth = 0f;
        if (hasPrimary)
            contentWidth = textSize.x;
        if (hasSecondary && newSecondarySize.x > contentWidth)
            contentWidth = newSecondarySize.x;

        float contentHeight = primaryHeight + secondaryHeight;
        if (hasPrimary && hasSecondary)
            contentHeight += LineSpacing;

        width = contentWidth + HorizontalPadding * 2f;
        height = contentHeight + VerticalPadding * 2f;
    }

    private static Rect Clamp(Rect rect)
    {
        float maxX = Mathf.Max(0f, UI.screenWidth - rect.width);
        float maxY = Mathf.Max(0f, UI.screenHeight - rect.height);
        rect.x = Mathf.Clamp(rect.x, 0f, maxX);
        rect.y = Mathf.Clamp(rect.y, 0f, maxY);
        return rect;
    }
}
