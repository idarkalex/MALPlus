using MALPlus.XShared.NavArgs;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Clubs;
using MALPlus.Services;

namespace MALPlus.Views;

[QueryProperty(nameof(ClubId), "id")]
public partial class ClubDetailsPage : ContentPage
{
    private bool _initialized;
    public string ClubId { get; set; }

    private ClubDetailsViewModel Vm => (ClubDetailsViewModel)BindingContext;

    public ClubDetailsPage()
    {
        InitializeComponent();
        BindingContext = ViewModelLocator.ClubDetails;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_initialized) return;
        _initialized = true;
        try
        {
            Vm.NavigatedTo(new ClubDetailsPageNavArgs { Id = ClubId });
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(200);
                if (!Vm.Loading) break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("ClubDetails", "MALPLUS ClubDetailsPage Init failed: " + ex.Message);
        }
    }
}
