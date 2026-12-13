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

using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// A Window draws above the play UI. GUI.DragWindow moves it, and the click
// never reaches the map selection box.
public sealed class PollutionHudWindow : Window
{
    private const float HorizontalPadding = 10f;
    private const float VerticalPadding = 4f;
    private const float DragSlopSqr = 0.25f;

    private static readonly Color BackdropColor = new Color(0f, 0f, 0f, 0.58f);

    private static PollutionHudWindow instance;

    private string label = string.Empty;
    private Color color = Color.white;
    private float width = 1f;
    private float height = 1f;
    private bool positionDirty;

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

    public static void Present(string label, Color color, Vector2 textSize)
    {
        if (instance == null)
            instance = new PollutionHudWindow();

        instance.Sync(label, color, textSize);
        if (!instance.IsOpen)
            Find.WindowStack.Add(instance);
    }

    public static void Dismiss()
    {
        if (instance != null && instance.IsOpen)
            instance.Close(false);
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
        Vector2 before = windowRect.position;
        base.WindowOnGUI();
        if ((windowRect.position - before).sqrMagnitude > DragSlopSqr)
        {
            PoluxKeeper.Settings?.RememberPollutionHudAnchor(windowRect.position);
            positionDirty = true;
        }

        if (positionDirty &&
            Event.current.rawType == EventType.MouseUp &&
            Event.current.button == 0)
        {
            positionDirty = false;
            LoadedModManager.GetMod<PoluxKeeper>().WriteSettings();
        }
    }

    public override void DoWindowContents(Rect inRect)
    {
        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        bool oldWordWrap = Text.WordWrap;
        Color oldColor = GUI.color;
        try
        {
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.WordWrap = false;
            Widgets.DrawBoxSolid(inRect, BackdropColor);
            Widgets.DrawHighlightIfMouseover(inRect);
            GUI.color = color;
            Widgets.Label(inRect, label);
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWordWrap;
            GUI.color = oldColor;
        }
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

    private void Sync(string newLabel, Color newColor, Vector2 textSize)
    {
        label = newLabel ?? string.Empty;
        color = newColor;
        width = textSize.x + HorizontalPadding * 2f;
        height = textSize.y + VerticalPadding * 2f;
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
