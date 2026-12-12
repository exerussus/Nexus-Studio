namespace NexusStudio.AppCore.Ui;

/// <summary>
/// The built-in look of controls (what unity-theme://default resolves to): sizes and spacing measured against
/// UI Toolkit's default runtime theme (Unity 6) by comparing resolved styles, the structure controls need to lay
/// out, and a plain light look. Built-in tier: any project sheet wins.
/// </summary>
public static class UiTheme
{
    public const string DefaultUss = """
        :root {
            color: rgb(27, 27, 27);
            --unity-cursor-color: rgb(27, 27, 27);
            --unity-selection-color: rgba(61, 128, 223, 0.4);
        }

        .unity-label { padding: 4px 2px 4px 1px; margin: 4px 4px 2px 2px; flex-shrink: 0; }

        .unity-button {
            background-color: rgb(188, 188, 188);
            border-width: 1px;
            border-color: rgb(149, 149, 149);
            padding: 10px 12px;
            margin: 2px 4px;
            -unity-text-align: middle-center;
            white-space: nowrap;
            flex-shrink: 0;
        }
        .unity-button:hover { background-color: rgb(200, 200, 200); }
        .unity-button:active { background-color: rgb(160, 160, 160); }
        .unity-button:disabled { opacity: 0.5; }

        .unity-base-field { flex-direction: row; margin: 2px 4px; flex-shrink: 0; }
        .unity-base-field__label { min-width: 150px; }
        .unity-base-field:disabled { opacity: 0.5; }

        .unity-toggle__input { flex-direction: row; align-items: center; flex-grow: 1; flex-shrink: 0; }
        .unity-toggle__checkmark {
            width: 24px;
            height: 24px;
            border-width: 1px;
            border-color: rgb(149, 149, 149);
            background-color: rgb(240, 240, 240);
            flex-shrink: 0;
        }
        .unity-toggle:hover .unity-toggle__checkmark { border-color: rgb(110, 110, 110); }
        .unity-toggle:checked .unity-toggle__checkmark { background-color: rgb(61, 128, 223); border-color: rgb(61, 128, 223); }
        .unity-toggle__text { margin: 0 4px 2px 1px; }

        .unity-base-slider--horizontal { min-height: 24px; }
        .unity-base-slider__input { flex-grow: 1; flex-shrink: 0; }
        .unity-base-slider__drag-container { flex-grow: 1; }
        .unity-base-slider__tracker {
            position: absolute;
            left: 0;
            right: 0;
            top: 50%;
            height: 6px;
            margin-top: -3px;
            border-width: 1px;
            border-color: rgb(110, 110, 110);
            background-color: rgb(126, 126, 126);
        }
        .unity-base-slider--vertical { flex-direction: column; }
        .unity-base-slider--vertical { min-width: 24px; }
        .unity-base-slider--vertical .unity-base-slider__tracker {
            top: 0; bottom: 0; left: 50%; right: auto; width: 6px; height: auto; margin-top: 0; margin-left: -3px;
        }
        .unity-base-slider__dragger-border { position: absolute; width: 0; height: 0; }
        .unity-base-slider__dragger {
            position: absolute;
            left: 0;
            top: 50%;
            width: 8px;
            height: 24px;
            margin-top: -12px;
            border-width: 1px;
            border-color: rgb(149, 149, 149);
            background-color: rgb(240, 240, 240);
        }
        .unity-base-slider--vertical .unity-base-slider__dragger { top: 0; left: 50%; width: 24px; height: 8px; margin-top: 0; margin-left: -12px; }
        .unity-base-slider:active .unity-base-slider__dragger { background-color: rgb(200, 200, 200); }

        .unity-base-text-field__input {
            flex-grow: 1;
            flex-direction: row;
            overflow: hidden;
            padding: 10px;
            border-width: 1px;
            border-color: rgb(149, 149, 149);
            background-color: rgb(240, 240, 240);
            -unity-text-align: middle-left;
        }
        .unity-base-text-field__input:focus { border-color: rgb(61, 128, 223); }
        .unity-base-text-field__input--placeholder > .unity-text-element { color: rgb(128, 128, 128); }
        .unity-text-element--inner-input-field-component { flex-grow: 1; flex-shrink: 0; padding: 0 2px; white-space: nowrap; -unity-text-align: middle-left; }

        .unity-scroll-view { flex-direction: column; }
        .unity-scroll-view__content-and-vertical-scroll-container { flex-direction: row; flex-grow: 1; flex-shrink: 1; }
        .unity-scroll-view__content-viewport { flex-grow: 1; flex-shrink: 1; overflow: hidden; }
        .unity-scroll-view__content-container--vertical { flex-shrink: 0; }
        .unity-scroll-view__content-container--horizontal { flex-direction: row; position: absolute; top: 0; bottom: 0; }
        .unity-scroll-view__content-container--vertical-horizontal { position: absolute; }
        .unity-scroller { flex-shrink: 0; }
        .unity-scroller--vertical { width: 24px; }
        .unity-scroller--horizontal { height: 24px; }

        .unity-collection-view { flex-direction: column; }
        .unity-collection-view__scroll-view { flex-grow: 1; flex-shrink: 1; }
        .unity-collection-view__item { position: absolute; left: 0; right: 0; top: 0; justify-content: center; }
        .unity-collection-view__item--alternative-background { background-color: rgba(0, 0, 0, 0.03); }
        .unity-collection-view__item:hover { background-color: rgba(0, 0, 0, 0.06); }
        .unity-collection-view__item--selected { background-color: rgba(61, 128, 223, 0.35); }

        .nexus-layer { position: absolute; left: 0; top: 0; right: 0; bottom: 0; }
        """;

    private static UiStyleSheet? defaultSheet;

    /// <summary>The default theme sheet, parsed on first use (shared: sheets are read-only once parsed).</summary>
    public static UiStyleSheet Default
    {
        get
        {
            if (defaultSheet == null)
            {
                UiStyleSheet s = UssParser.Parse(DefaultUss, UiPaths.DefaultTheme);
                s.Tier = SheetTier.Builtin;
                defaultSheet = s;
            }

            return defaultSheet;
        }
    }
}
