using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.Input;
using MALPlus.Models.Enums;
using MALPlus.XShared.Comm;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;

namespace MALPlus.XShared.ViewModels.Main
{

    /// <summary>
    /// This class is literally the last in the process of mvvm conversion... lol.
    /// Believe me or not but log in was all in code behind for whole 9 months.
    /// "Broken code gets fixed, bad code stays bad forever(almost)"
    /// 04.09.2016
    /// </summary>
    public class LogInViewModel : ViewModelBase
    {
        /// <summary>
        ///     Raised once a sign-in has fully succeeded (both the legacy
        ///     credential path and the OAuth path funnel into NavigateToStartPage).
        ///     The app layer subscribes to present the first-run visual setup
        ///     after authentication instead of before it.
        /// </summary>
        public static event Action LoginSucceeded;

        private readonly IMalHttpContextProvider _httpContextProvider;
        private ICommand _logOutCommand;
        private ICommand _logInCommand;
		private ICommand _problemsCommand;
        private bool _authenticating;
        private bool _logOutButtonVisibility;
        private ApiType _currentApiType;

        public LogInViewModel(IMalHttpContextProvider httpContextProvider)
        {
            _httpContextProvider = httpContextProvider;
        }

        public ApiType CurrentApiType
        {
            get { return _currentApiType; }
            private set
            {
                _currentApiType = value;
                RaisePropertyChanged(() => ProblemsButtonVisibility);
				RaisePropertyChanged(() => CurrentApiType);
            }
        }

        public bool LogOutButtonVisibility
        {
            get { return _logOutButtonVisibility; }
            set
            {
                _logOutButtonVisibility = value;
                RaisePropertyChanged(() => LogOutButtonVisibility);
            }
        }


        private string _userNameInput;

        /// <summary>
        ///     Auto-properties here meant the Entry had nothing to bind to a change on: they never
        ///     raise PropertyChanged, so clearing the password after a sign-in left the text in the
        ///     box. Same for the code behind, which writes these directly before running the
        ///     command.
        /// </summary>
        public string UserNameInput
        {
            get => _userNameInput;
            set
            {
                _userNameInput = value;
                RaisePropertyChanged(() => UserNameInput);
            }
        }

        private string _passwordInput;

        public string PasswordInput
        {
            get => _passwordInput;
            set
            {
                _passwordInput = value;
                RaisePropertyChanged(() => PasswordInput);
            }
        }

        public bool Authenticating
        {
            get { return _authenticating; }
            set
            {
                _authenticating = value;
                RaisePropertyChanged(() => Authenticating);
            }
        }

        public bool ProblemsButtonVisibility => CurrentApiType == ApiType.Mal;

        public ICommand LogOutCommand => _logOutCommand ??= new RelayCommand(() =>
        {
            Credentials.Reset();
            ResourceLocator.AnimeLibraryDataStorage.Reset();
            ResourceLocator.MalHttpContextProvider.Invalidate();
            ResourceLocator.DataCacheService.ClearAnimeListData();
            ViewModelLocator.GeneralMain.CurrentOffStatus = "Log In";
            LogOutButtonVisibility = false;

            // Signing out has to leave the app, not just drop the tokens. The Shell is not
            // reachable from here (Core is platform independent), so the request goes out as an
            // event and the shell decides who moves. Without it the user stays on the page they
            // were reading with an empty library and no obvious way back to the login form.
            try
            {
                LogOutRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception)
            {
            }
        });

        /// <summary>
        ///     Raised after a sign-out has actually dropped the session. AppShell listens and goes
        ///     to the login page. Async void on purpose: the handler navigates, and the command
        ///     cannot wait on it.
        /// </summary>
        public event EventHandler LogOutRequested;

        /// <summary>
        ///     Cached in the field so the command instance is stable: CanExecuteChanged subscribers and
        ///     the UI's requery both key off the same object. MvvmLight needed the field to keep the
        ///     delegate alive; CommunityToolkit.Mvvm holds it strongly, but a stable instance is still
        ///     the right shape.
        /// </summary>
        public ICommand LogInCommand => _logInCommand ??= new RelayCommand(AttemptAuthentication);

		public ICommand ProblemsCommand => _problemsCommand ?? (_problemsCommand = new RelayCommand(() =>
											{
												ResourceLocator.MessageDialogProvider.ShowMessageDialog("If you are experiencing constant error messages while trying to log in, resetting your password on MAL may solve this issue. Why you may ask... MAL api is just very very bad and it tends to do such things which are beyond my control.\n\nIf you've registered using Twitter or Facebook... MAL does not allow 3rd party apps to authenticate such accounts therefore I cannot sign you in. All you need to do though is to go to website and set your password manually over there and everything will work smoothly. Nothing I can do about it.","Something went wrong?™");
											}));



        public ICommand NavigateRegister => new RelayCommand(async () =>
        {
            //ResourceLocator.MessageDialogProvider.ShowMessageDialog(
            //    "Sorry, MyAnimeList.net has disabled registration for the time being. It's not something I can change, please go complain to MAL directly via support ticket.",
            //    "Registration disabled");
            try
            {
                ResourceLocator.SystemControlsLauncherService.LaunchUri(new Uri("https://myanimelist.net/register.php"));
            }
            catch (Exception)
            {
                ResourceLocator.MessageDialogProvider.ShowMessageDialog("Looks like there's nothing that can launch this link... You can register at: https://myanimelist.net/register.php", "Error");
            }
        });

        private string _pkceChallenge = RandomString(64);
        public string PkceChallenge => _pkceChallenge;

        /// <summary>Rotates the PKCE code_verifier so every OAuth sign-in uses a fresh secret.</summary>
        public string RegeneratePkceChallenge()
        {
            _pkceChallenge = RandomString(64);
            return _pkceChallenge;
        }

        public static string RandomString(int length)
        {
            // RFC 7636 unreserved characters (43-128 chars).
            const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";
            var bytes = new byte[length];
            System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
            var buffer = new char[length];
            for (var i = 0; i < length; i++)
                buffer[i] = chars[bytes[i] % chars.Length];
            return new string(buffer);
        }

        public void Init()
        {
            ViewModelLocator.GeneralMain
                .CurrentOffStatus = Credentials.Authenticated ? $"Logged in as {Credentials.UserName}" : "Log In";

            CurrentApiType = ApiType.Mal;//Settings.SelectedApiType;
            LogOutButtonVisibility = Credentials.Authenticated;
        }

        /// <summary>
        ///     The direct path: check the typed username and password against MyAnimeList before
        ///     touching any credential state.
        ///     <para>
        ///     It used to write the password straight into <c>Credentials</c> and then ask
        ///     <c>AuthQuery</c> for "the context", which authenticated with that password read as
        ///     MAL session cookies. The request therefore went out with no session, always failed,
        ///     and reported a bad password for good ones. It now asks MAL directly, and only stores
        ///     anything once MAL has actually accepted the pair.
        ///     </para>
        /// </summary>
        private async void AttemptAuthentication()
        {
            if (Authenticating)
                return;

            var user = (UserNameInput ?? string.Empty).Trim();
            var pass = PasswordInput ?? string.Empty;

            Authenticating = true;
            try
            {
                if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
                {
                    ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                        "Enter your MyAnimeList username and password.", "Sign in");
                    return;
                }

                var check = new AuthQuery();
                var outcome = await check.CheckCredentialsAsync(user, pass);

                if (outcome != AuthQuery.AuthOutcome.Success)
                {
                    Credentials.SetAuthStatus(false);
                    Credentials.Update(string.Empty, string.Empty, ApiType.Mal);

                    // A verification wall is not a wrong password and not a dead network, and telling
                    // the user either of those leaves them retyping a password that was always right.
                    // The form already carries a "Use the MyAnimeList site instead" button, so the
                    // message names it rather than adding a second way in.
                    if (outcome == AuthQuery.AuthOutcome.Challenge)
                    {
                        ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                            "MyAnimeList is asking to verify that you are not a robot, so it will not " +
                            "take the password here. Tap \"Use the MyAnimeList site instead\" below and " +
                            "sign in on their site; the app picks the session up from there.",
                            "Verification required");
                        return;
                    }

                    var message = string.IsNullOrWhiteSpace(check.Detail)
                        ? "Unable to authorize with the provided credentials."
                        : check.Detail;
                    ResourceLocator.MessageDialogProvider.ShowMessageDialog(message, "Authorization failed.");
                    return;
                }

                // Only now is it safe to hold the password anywhere.
                Credentials.Update(user, pass, ApiType.Mal);
                Query.RefreshClientAuthHeader();
                Settings.SelectedApiType = ApiType.Mal;
                Credentials.SetAuthStatus(true);
                ResourceLocator.LocalDiagnostics.TrackEvent(DiagnosticsEvent.LoggedInMyAnimeList);
            }
            catch (Exception)
            {
                Credentials.SetAuthStatus(false);
                Credentials.Update(string.Empty, string.Empty, ApiType.Mal);
                ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                    "Unable to authorize with the provided credentials.", "Authorization failed.");
                return;
            }
            finally
            {
                PasswordInput = string.Empty;
                RaisePropertyChanged(() => PasswordInput);
                Authenticating = false;
            }

            try
            {
                ViewModelLocator.GeneralMain.HideOffContentCommand.Execute(null);
                await DataCache.ClearApiRelatedCache();
                SettingsViewModelBase.InvalidateSettings(resetData: true);
                NavigateToStartPage();
            }
            catch (Exception)
            {
                // A throw in this tail left Authenticating true, which made the
                // sign-in button permanently unresponsive.
            }
        }

        /// <summary>
        ///     Exchanges the OAuth authorization code for tokens, fetches the user's profile,
        ///     and persists the session. Returns <c>(true, null)</c> on success or
        ///     <c>(false, userFriendlyError)</c> on failure so the page can clear its busy state
        ///     and show the exact error.
        /// </summary>
        public async Task<(bool Success, string ErrorMessage)> SignInAsync(string cookies, string apiCode)
        {
            Authenticating = true;
            // Do not gate on the is_logged_in cookie. Reaching the OAuth callback at all
            // means MyAnimeList accepted the credentials, and the token exchange below is
            // the real proof: it fails loudly if the code is not usable. The cookie check
            // used to be the only gate, and when the cookie was absent from the jar the
            // whole sign-in was skipped with no error at all.
            if (string.IsNullOrEmpty(apiCode))
            {
                Credentials.SetAuthStatus(false);
                Credentials.Update(string.Empty, string.Empty, ApiType.Mal);
                Authenticating = false;
                return (false, "MyAnimeList did not return an authorization code. Please try again.");
            }

            try
            {
                Credentials.SetAuthStatus(true);
                Credentials.Update("", cookies ?? string.Empty, ApiType.Mal);
                _httpContextProvider.SetCookies(cookies ?? string.Empty);

                TokenResponse tokens = null;
                string rawBody = null;
                System.Net.HttpStatusCode statusCode;

                using (var tokenClient = new HttpClient { Timeout = TimeSpan.FromSeconds(25) })
                using (var content = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
                {
                    new("client_id", MalOAuthSettings.ClientId),
                    new("grant_type", "authorization_code"),
                    new("code", apiCode),
                    new("code_verifier", PkceChallenge),
                }))
                {
                    var response = await tokenClient.PostAsync("https://myanimelist.net/v1/oauth2/token", content);
                    statusCode = response.StatusCode;
                    rawBody = await response.Content.ReadAsStringAsync();
                }

                if (!string.IsNullOrWhiteSpace(rawBody))
                {
                    try
                    {
                        tokens = JsonSerializer.Deserialize<TokenResponse>(rawBody, AppJson.Options);
                    }
                    catch (JsonException)
                    {
                        tokens = null;
                    }
                }

                // A refused exchange answers with an error object and no tokens at all.
                // Reading through it used to throw a NullReferenceException instead of
                // telling the user what happened, which is how a rejected sign-in looked
                // like a crash.
                if (tokens == null || string.IsNullOrEmpty(tokens.access_token))
                {
                    ResetFailedSignInState();
                    var apiError = !string.IsNullOrWhiteSpace(tokens?.message)
                        ? tokens.message
                        : tokens?.error_description;
                    if (!string.IsNullOrWhiteSpace(apiError))
                        return (false, $"MyAnimeList rejected the sign-in: {apiError}");
                    if ((int)statusCode == 429)
                        return (false, "MyAnimeList is rate limiting requests. Wait a moment and try again.");
                    if ((int)statusCode >= 500)
                        return (false, $"MyAnimeList servers returned an error ({(int)statusCode}). Try again shortly.");
                    return (false, "MyAnimeList did not accept the sign-in. Please try again.");
                }

                Settings.ApiToken = tokens.access_token;
                Settings.RefreshToken = tokens.refresh_token;
                // MyAnimeList documents a one hour access token, so the safety margin cannot
                // be a fixed hour: on a short lived token that subtracted the whole lifetime
                // and the token was born already expired, which turned every call into a 401.
                var lifetimeSeconds = tokens.expires_in > 0 ? tokens.expires_in : 3600;
                var marginSeconds = Math.Max(60, lifetimeSeconds / 10);
                Settings.ApiTokenExpires = DateTimeOffset.UtcNow
                    .AddSeconds(lifetimeSeconds - marginSeconds)
                    .ToUnixTimeSeconds();

                var client = await ResourceLocator.MalHttpContextProvider.GetApiHttpContextAsync();
                if (client == null)
                {
                    ResetFailedSignInState();
                    return (false, "Could not initialize the MyAnimeList API client. Please try again.");
                }

                var profileJson = await client.GetStringAsync("https://api.myanimelist.net/v2/users/@me");
                var profileData = JsonSerializer.Deserialize<AccountResponse>(profileJson, AppJson.Options);
                if (profileData == null || string.IsNullOrWhiteSpace(profileData.name))
                {
                    ResetFailedSignInState();
                    return (false, "Could not load your MyAnimeList profile. Please try again.");
                }

                Credentials.SetId(profileData.id);
                Credentials.UserName = profileData.name;

                Credentials.Update(Credentials.UserName, cookies ?? string.Empty, ApiType.Mal);
                ViewModelLocator.AnimeList.ListSource = Credentials.UserName;
                Settings.SelectedApiType = ApiType.Mal;
                Credentials.SetAuthStatus(true);
                ResourceLocator.LocalDiagnostics.TrackEvent(DiagnosticsEvent.LoggedInMyAnimeList);

                ResourceLocator.AnimeLibraryDataStorage.Reset();
                _ = ResourceLocator.DataCacheService.ClearAnimeListData();
                ViewModelLocator.AnimeList.ResetData();
                ViewModelLocator.AnimeList.ListSource = Credentials.UserName;
                ViewModelLocator.GeneralMain.HideOffContentCommand.Execute(null);
                await DataCache.ClearApiRelatedCache();
                SettingsViewModelBase.InvalidateSettings(resetData: true);
                NavigateToStartPage();

                return (true, null);
            }
            catch (TaskCanceledException)
            {
                ResetFailedSignInState();
                return (false, "Connection to MyAnimeList timed out. Check your internet and try again.");
            }
            catch (HttpRequestException ex)
            {
                ResetFailedSignInState();
                return (false, $"Network error while connecting to MyAnimeList ({ex.Message}).");
            }
            catch (Exception ex)
            {
                CoreLog.Warn("LogIn", "SignInAsync error: " + ex);
                ResetFailedSignInState();
                return (false, "Unable to complete sign-in with MyAnimeList. Please try again.");
            }
            finally
            {
                Authenticating = false;
            }
        }

        private static void ResetFailedSignInState()
        {
            Settings.ApiToken = null;
            Settings.RefreshToken = null;
            Settings.ApiTokenExpires = 0;
            Credentials.SetAuthStatus(false);
            Credentials.Update(string.Empty, string.Empty, ApiType.Mal);
        }

        public async void SignIn(string cookies, string apiCode)
        {
            var (success, error) = await SignInAsync(cookies, apiCode);
            if (!success && !string.IsNullOrWhiteSpace(error))
                ResourceLocator.MessageDialogProvider.ShowMessageDialog(error, "Authorization failed.");
        }

        public void FailedSignIn(string message = null)
        {
            Authenticating = false;
            ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                string.IsNullOrWhiteSpace(message) ? "Unable to authorize, try again." : message,
                "Authorization failed.");
        }

        private void NavigateToStartPage()
        {
            try { LoginSucceeded?.Invoke(); } catch { }
            switch (Settings.DefaultMenuTab)
            {
                case "manga":
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageMangaList);
                    break;
                case "discover":
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageDiscover);
                    break;
                default:
                    ViewModelLocator.GeneralMain.Navigate(PageIndex.PageAnimeList);
                    break;
            }
        }
    }


    public class AccountResponse
    {
        public int id { get; set; }
        public string name { get; set; }
        public string gender { get; set; }
        public string birthday { get; set; }
        public string location { get; set; }
        public DateTime joined_at { get; set; }
        public string picture { get; set; }
    }


    public class TokenResponse
    {
        public string token_type { get; set; }
        public int expires_in { get; set; }
        public string access_token { get; set; }
        public string refresh_token { get; set; }
        public string error { get; set; }
        public string error_description { get; set; }
        public string message { get; set; }
    }
}
