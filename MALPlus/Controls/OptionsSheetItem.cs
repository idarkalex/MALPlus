using System.Windows.Input;

namespace MALPlus.Controls;

/// <summary>
///     One row of the options sheet.
/// </summary>
/// <remarks>
///     Carries its own command rather than an event so a host can wire it from XAML the same way it
///     wires anything else, and carries the presentation in one place so every row in every sheet
///     looks the same.
/// </remarks>
public class OptionsSheetItem
    {
        public OptionsSheetItem(string label, string icon, ICommand command = null,
            object commandParameter = null, string value = null, bool destructive = false, bool showChevron = false,
            Func<OptionsSheet, bool> submenu = null, Action action = null, bool hideChevron = false,
            string description = null, string previewUrl = null,
            Microsoft.Maui.Graphics.Color swatchPrimary = null,
            Microsoft.Maui.Graphics.Color swatchSecondary = null)
        {
            Label = label;
            Icon = icon;
            Command = command;
            CommandParameter = commandParameter;
            Value = value;
            Destructive = destructive;
            ShowChevron = showChevron;
            Submenu = submenu;
            Action = action;
            HideChevron = hideChevron;
            Description = description;
            PreviewUrl = previewUrl;
            SwatchPrimary = swatchPrimary;
            SwatchSecondary = swatchSecondary;
        }

        public string Label { get; }

        /// <summary>Optional preview image thumbnail URL displayed in the row.</summary>
        public string PreviewUrl { get; }

        /// <summary>Optional two-color swatch displayed in the leading slot.</summary>
        public Microsoft.Maui.Graphics.Color SwatchPrimary { get; }

        /// <summary>Optional secondary/accent color for the two-color swatch.</summary>
        public Microsoft.Maui.Graphics.Color SwatchSecondary { get; }

        /// <summary>Optional subtitle or description displayed below the label.</summary>
        public string Description { get; }

        /// <summary>Name of an SVG or drawable. Null draws no chip, for plain rows.</summary>
        public string Icon { get; }

        public ICommand Command { get; }

        public object CommandParameter { get; }

        /// <summary>
        ///     Strongly referenced work for this row, and the right way to give a row something to do.
        ///     <para>
        ///     A command would work too now that CommunityToolkit.Mvvm's RelayCommand holds its delegate
        ///     strongly, but the sheet invokes the row directly and has no use for CanExecute or the
        ///     command plumbing, so the row just keeps the action.
        ///     </para>
        /// </summary>
        public Action Action { get; }

        /// <summary>
        ///     True when the row works on the level it is already on, so the arrow that promises a deeper
        ///     level is withheld.
        /// </summary>
        /// <remarks>
        ///     A submenu normally means "there is more below here", which is why the sheet draws a chevron
        ///     for it. The Discover format rows also use a submenu, but theirs commits on the spot and
        ///     redraws the same list: ticking a format has nowhere to go, and an arrow there points at a
        ///     panel that does not exist.
        /// </remarks>
        public bool HideChevron { get; }

        /// <summary>
        ///     Small dim label on the right, like the "Not watched" on Set Rewatch.
        /// </summary>
        public string Value { get; }

        /// <summary>
        ///     Paints the row red and semibold. Reserved for the one action that cannot be undone, so it
        ///     never becomes decoration.
        /// </summary>
        public bool Destructive { get; }

        public bool ShowChevron { get; }

        /// <summary>
        ///     When set, choosing the row swaps the panel's contents for a second level instead of running
        ///     a command, and the panel stays open. Returns true when it handled itself.
        /// </summary>
        public Func<OptionsSheet, bool> Submenu { get; }

        /// <summary>
        ///     Optional second action item displayed side-by-side in the same row.
        /// </summary>
        public OptionsSheetItem SecondaryItem { get; set; }

        public static OptionsSheetItem Pair(OptionsSheetItem left, OptionsSheetItem right)
        {
            left.SecondaryItem = right;
            return left;
        }
    }
