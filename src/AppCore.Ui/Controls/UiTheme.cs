namespace NexusStudio.AppCore.Ui;

/// <summary>
/// The built-in look of controls (what unity-theme://default resolves to): the structure controls need to lay
/// out (scroll view viewport, slider track, layers) and a plain dark look. Built-in tier: any project sheet wins.
/// </summary>
public static class UiTheme
{
    public const string DefaultUss = """
        :root {
            --unity-cursor-color: rgb(220, 224, 230);
            --unity-selection-color: rgba(61, 128, 223, 0.55);
            color: rgb(220, 224, 230);
            font-size: 13px;
        }

        .unity-label { padding: 2px; }

        .unity-button {
            background-color: rgb(70, 74, 82);
            border-width: 1px;
            border-color: rgb(40, 42, 48);
            border-radius: 3px;
            padding: 2px 8px;
            margin: 2px 4px;
            min-height: 22px;
            -unity-text-align: middle-center;
            white-space: nowrap;
        }
        .unity-button:hover { background-color: rgb(82, 87, 96); }
        .unity-button:active { background-color: rgb(52, 55, 61); }
        .unity-button:disabled { opacity: 0.5; }

        .unity-base-field { flex-direction: row; margin: 2px 4px; align-items: center; flex-shrink: 0; }
        .unity-base-field__label { min-width: 120px; padding: 2px; -unity-text-align: middle-left; }
        .unity-base-field:disabled { opacity: 0.5; }

        .unity-toggle__input { flex-direction: row; align-items: center; flex-grow: 1; }
        .unity-toggle__checkmark {
            width: 18px;
            height: 18px;
            border-width: 1px;
            border-radius: 3px;
            border-color: rgb(40, 42, 48);
            background-color: rgb(42, 45, 51);
            flex-shrink: 0;
        }
        .unity-toggle:hover .unity-toggle__checkmark { border-color: rgb(110, 116, 128); }
        .unity-toggle:checked .unity-toggle__checkmark {
            background-color: rgb(61, 128, 223);
            border-color: rgb(61, 128, 223);
            border-width: 5px;
        }
        .unity-toggle__text { margin-left: 6px; padding: 2px; }

        .unity-base-slider__input { flex-grow: 1; min-width: 60px; }
        .unity-base-slider--horizontal .unity-base-slider__input { height: 22px; }
        .unity-base-slider--vertical { flex-direction: column; }
        .unity-base-slider--vertical .unity-base-slider__input { width: 22px; min-height: 60px; }
        .unity-base-slider__drag-container { flex-grow: 1; }
        .unity-base-slider__tracker {
            position: absolute;
            left: 0;
            right: 0;
            top: 9px;
            height: 4px;
            border-radius: 2px;
            background-color: rgb(42, 45, 51);
            border-width: 0;
        }
        .unity-base-slider--vertical .unity-base-slider__tracker { top: 0; bottom: 0; left: 9px; width: 4px; height: auto; }
        .unity-base-slider__dragger-border { display: none; }
        .unity-base-slider__dragger {
            position: absolute;
            left: 0;
            top: 3px;
            width: 16px;
            height: 16px;
            border-radius: 8px;
            background-color: rgb(200, 205, 214);
        }
        .unity-base-slider--vertical .unity-base-slider__dragger { top: 0; left: 3px; }
        .unity-base-slider:hover .unity-base-slider__dragger { background-color: rgb(230, 233, 238); }
        .unity-base-slider:active .unity-base-slider__dragger { background-color: rgb(61, 128, 223); }

        .unity-base-text-field__input {
            flex-grow: 1;
            flex-direction: row;
            overflow: hidden;
            background-color: rgb(42, 45, 51);
            border-width: 1px;
            border-radius: 3px;
            border-color: rgb(30, 32, 36);
            padding: 2px 4px;
            min-height: 22px;
            align-items: center;
        }
        .unity-base-text-field__input:hover { border-color: rgb(70, 74, 82); }
        .unity-base-text-field__input:focus { border-color: rgb(61, 128, 223); }
        .unity-base-text-field__input--placeholder > .unity-text-element { color: rgb(128, 133, 142); }
        .unity-text-element--inner-input-field-component { white-space: nowrap; flex-shrink: 0; padding: 0; }

        .unity-scroll-view { flex-direction: column; }
        .unity-scroll-view__content-and-vertical-scroll-container { flex-direction: row; flex-grow: 1; flex-shrink: 1; }
        .unity-scroll-view__content-viewport { flex-grow: 1; flex-shrink: 1; overflow: hidden; }
        .unity-scroll-view__content-container--vertical { flex-shrink: 0; }
        .unity-scroll-view__content-container--horizontal { flex-direction: row; position: absolute; top: 0; bottom: 0; }
        .unity-scroll-view__content-container--vertical-horizontal { position: absolute; }

        .unity-collection-view { flex-direction: column; }
        .unity-collection-view__scroll-view { flex-grow: 1; flex-shrink: 1; }
        .unity-collection-view__item { position: absolute; left: 0; right: 0; top: 0; justify-content: center; }
        .unity-collection-view__item--alternative-background { background-color: rgba(255, 255, 255, 0.03); }
        .unity-collection-view__item:hover { background-color: rgba(255, 255, 255, 0.06); }
        .unity-collection-view__item--selected { background-color: rgba(61, 128, 223, 0.45); }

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
