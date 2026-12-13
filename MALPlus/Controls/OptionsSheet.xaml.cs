using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MALPlus.Services;

namespace MALPlus.Controls;

public partial class OptionsSheet : ContentView
{
    // ── Cached colours / shapes ──────────────────────────────────────────────
    // These are instantiated once and reused across every BuildRow() call.
    // Before this, Color.FromArgb() was called for EVERY row on EVERY menu open,
    // allocating dozens of short-lived objects per interaction and pressuring the GC.
    private static Color _colorSheet =>
        Application.Current?.Resources.TryGetValue("EmSheet", out var val) == true && val is Color c ? c : Color.FromArgb("#0A1F2E");
    private static readonly Color _colorDestructive  = Color.FromArgb("#F87171");
    private static Color _colorMuted =>
        Application.Current?.Resources.TryGetValue("TabChipInactiveText", out var val) == true && val is Color c ? c : Color.FromArgb("#8FA8C0");
    private static Color ResourceColor(string key, Color fallback) =>
        Application.Current?.Resources.TryGetValue(key, out var res) == true && res is Color rc ? rc : fallback;
    private static readonly Color _colorBorder       = Color.FromArgb("#3DFFFFFF");
    private static readonly Color _colorBackChip     = Color.FromArgb("#1A94A3B8");
    private static readonly Color _colorNoteHint     = Color.FromArgb("#66FFFFFF");
    private static Color _colorConfirmOk    => Services.ThemeService.CurrentAccent;
    private static Color _colorConfirmBg => _colorSheet;
    private static Color _colorUpdateNotes => _colorSheet;
    private static Color _colorUpdateStroke =>
        Application.Current?.Resources.TryGetValue("EmBorder", out var val) == true && val is Color c ? c : Color.FromArgb("#1E3A52");
    private static readonly Color _colorUpdateText   = Color.FromArgb("#D4E4F7");
    private static Color _colorUpdateOk     => Services.ThemeService.CurrentAccent;
    private static Color _colorUpdateCancel =>
        Application.Current?.Resources.TryGetValue("TabChipInactiveBg", out var val) == true && val is Color c ? c : Color.FromArgb("#141D2B");
    private static readonly Color _colorUpdateCancelText = Color.FromArgb("#8FA8C0");
    private static readonly Color _colorPromptBorder = Color.FromArgb("#1F94A3B8");
    private static readonly Color _colorError        = Color.FromArgb("#FF5555");

    // Chip tint cache: computed once per icon string rather than on every row build.
    private static readonly Dictionary<string, Color> _chipTintCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Color _chipTintForum     = Color.FromArgb("#1A60A5FA");
    private static readonly Color _chipTintVideo     = Color.FromArgb("#1AC084FC");
    private static readonly Color _chipTintTag       = Color.FromArgb("#1A2DD4BF");
    private static readonly Color _chipTintScore     = Color.FromArgb("#1AFBBF24");
    private static readonly Color _chipTintEpisodes  = Color.FromArgb("#1A818CF8");
    private static readonly Color _chipTintPriority  = Color.FromArgb("#1A38BDF8");
    private static readonly Color _chipTintStatus    = Color.FromArgb("#1A34D399");
    private static readonly Color _chipTintBrowser   = Color.FromArgb("#1A38BDF8");
    private static readonly Color _chipTintCopy      = Color.FromArgb("#1A94A3B8");
    private static readonly Color _chipTintDestructive = Color.FromArgb("#26F87171");
    private static readonly Color _chipTintDefault   = Color.FromArgb("#1A0066FF");
    private static readonly Color _chipTintNote      = Color.FromArgb("#1AF59E0B");
    // ── End cached colours / shapes ─────────────────────────────────────────
    /// <summary>Raised after a row is chosen, with that row.</summary>
    public event EventHandler<OptionsSheetItem> ItemChosen;

    /// <summary>Raised when the panel closes, whether by a row, the scrim or the back gesture.</summary>
    public event EventHandler Closed;

    /// <summary>True while the panel is on screen.</summary>
    public bool IsOpen => IsVisible;

    public OptionsSheet()
    {
        InitializeComponent();
    }

    /// <summary>
    ///     The full sheet, as the details overflow menu: anchored above the navigation, with a handle
    ///     and a title.
    /// </summary>
    public void Open(string title, string subtitle, IEnumerable<OptionsSheetItem> items)
        => Present(title, subtitle, items, compact: false, onBack: null);

    /// <summary>
    ///     The compact card, as a poster long press wants it: floating in the middle, no handle and no
    ///     title. The subtitle is dropped too, because on a grid the entry is right there under the
    ///     panel and naming it again is the biggest thing on a five row menu.
    /// </summary>
    public void OpenCompact(IEnumerable<OptionsSheetItem> items)
        => Present(null, null, items, compact: true, onBack: null);

    /// <summary>
    ///     A level below the compact card, reached by choosing "Set status", "Set score" or "Priority".
    ///     It keeps a back row because there is no other way out of it, and a small title so the level
    ///     is legible; a chevron that goes nowhere is worse than one that comes back.
    /// </summary>
    public void OpenSubmenu(string title, IEnumerable<OptionsSheetItem> items, Action onBack)
        => Present(title, null, items, compact: true, onBack: onBack);

    /// <summary>
    ///     The compact card carrying a line of explanation above the rows.
    /// </summary>
    /// <remarks>
    ///     Wanted by the random picker, whose one useful piece of feedback is the filter it is about to
    ///     apply: "Random anime" and the summary of what is being searched. The compact card had no
    ///     subtitle of its own even though the label to draw one already exists, because a poster long
    ///     press does not need it: the entry is right there under the panel.
    /// </remarks>
public void OpenCompactWithSubtitle(string title, string subtitle, IEnumerable<OptionsSheetItem> items,
        string cancelLabel = "Cancel", int columns = 1)
    {
        // No Cancel row. This panel presents with a close button in its header, which is already the
        // way out, so the row underneath was a second control for the same thing on every card opened
        // this way. It read worst on the status picker, where it put a full row between the last
        // choice and the bottom edge of the screen.
        // cancelLabel is kept so the callers that still pass one keep compiling; it no longer draws
        // anything.
        Present(title, subtitle, items?.ToList() ?? new List<OptionsSheetItem>(),
            compact: true, onBack: null, withClose: true, columns: columns);
    }






}
