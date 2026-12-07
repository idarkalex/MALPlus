using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using MALPlus.XShared.Comm.MagicalRawQueries;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.BL
{
    public abstract class MalHttpContextProviderBase : IMalHttpContextProvider
    {
        public const string MalBaseUrl = "https://myanimelist.net";
        protected CsrfHttpClient _httpClient;
        private HttpClient _apiHttpClient;
        protected DateTime? _contextExpirationTime;
        private SemaphoreSlim _semaphoreSlim = new SemaphoreSlim(1);
        private DateTime _lastRefresh = DateTime.MinValue;
        private Exception _exc;

public void SetCookies(string cookies)
        {
            if (_httpClient == null || string.IsNullOrWhiteSpace(cookies))
                return;

            foreach (var cookie in cookies.Split(';'))
            {
                // Up to the first '=' only, never Split('='). A session cookie's own value contains
                // '=', and splitting on every one of them kept only the first fragment, which was the
                // cookie that then failed to authenticate.
                if (string.IsNullOrWhiteSpace(cookie))
                    continue;
                var equals = cookie.IndexOf('=');
                if (equals <= 0)
                    continue;

                var name = cookie.Substring(0, equals).Trim();
                var value = cookie.Substring(equals + 1).Trim();
                if (name.Length == 0 || value.Length == 0)
                    continue;

                try
                {
                    // The cookie goes in exactly as it came out. It used to be UrlEncoded here, which
                    // turned a live value into a different string and invalidated it outright: MAL then
                    // answered the request with the login page, and everything that followed read that
                    // as "the session is gone" rather than "the cookie was mangled on the way in".
                    _httpClient.Handler.CookieContainer.Add(
                        new Cookie(name, value, "/", "myanimelist.net"));
                }
                catch (Exception ex)
                {
                    // Logged, not swallowed. A silently dropped cookie is indistinguishable from a
                    // bad one later on, and this is the first place either would show up.
                    System.Diagnostics.Debug.WriteLine(
                        "MALPLUS cookie dropped: " + name + " :: " + ex.GetType().Name);
                }
            }
        }

        private static HttpClient CreateApiHttpClient(string bearerToken)
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                ConnectTimeout = TimeSpan.FromSeconds(15)
            };
            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(25)
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", MALPlus.XShared.Comm.Query.DesktopUserAgent);
            if (!string.IsNullOrEmpty(bearerToken))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            return client;
        }

        public void InvalidateApiContext()
        {
            _apiHttpClient = null;
            _lastRefresh = DateTime.MinValue;
        }

        public async Task<HttpClient> GetApiHttpContextAsync()
        {
            if (_apiHttpClient != null && DateTime.UtcNow - _lastRefresh < TimeSpan.FromMinutes(50) && _apiHttpClient?.DefaultRequestHeaders?.Authorization?.Parameter == Settings.ApiToken)
                return _apiHttpClient;

            try
            {
                await _semaphoreSlim.WaitAsync();

                if (_apiHttpClient != null && DateTime.UtcNow - _lastRefresh < TimeSpan.FromMinutes(50) && _apiHttpClient?.DefaultRequestHeaders?.Authorization?.Parameter == Settings.ApiToken)
                    return _apiHttpClient;

                var expirationDiff = DateTimeOffset.FromUnixTimeSeconds(Settings.ApiTokenExpires) - DateTimeOffset.UtcNow;
                try
                {
                    if (!string.IsNullOrEmpty(Settings.ApiToken) && expirationDiff > TimeSpan.FromMinutes(5) &&
                        (_apiHttpClient == null || _apiHttpClient?.DefaultRequestHeaders?.Authorization?.Parameter == Settings.ApiToken))
                    {
                        _lastRefresh = DateTime.UtcNow;
                        _apiHttpClient = CreateApiHttpClient(Settings.ApiToken);
                    }
                    else
                    {
                        using var tokenClient = CreateApiHttpClient(null);
                        var content = new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
                        {
                            new("client_id", MalOAuthSettings.ClientId),
                            new("grant_type", "refresh_token"),
                            new("refresh_token", Settings.RefreshToken)
                        });
                        var response = await tokenClient.PostAsync("https://myanimelist.net/v1/oauth2/token", content);
                        response.EnsureSuccessStatusCode();
                        var json = await response.Content.ReadAsStringAsync();
                        var tokens = JsonSerializer.Deserialize<TokenResponse>(json, AppJson.Options);
                        if (tokens == null || string.IsNullOrEmpty(tokens.access_token))
                            throw new HttpRequestException("Empty token response from MAL OAuth.");

                        var lifetimeSeconds = tokens.expires_in > 0 ? tokens.expires_in : 3600;
                        var marginSeconds = Math.Min(300, Math.Max(60, lifetimeSeconds / 10));
                        Settings.ApiTokenExpires = DateTimeOffset.UtcNow
                            .AddSeconds(lifetimeSeconds - marginSeconds)
                            .ToUnixTimeSeconds();
                        await Task.Delay(TimeSpan.FromMilliseconds(250));
                        //try
                        //{
                        //    var jwtData = JsonSerializer.Deserialize<Root>(Encoding.UTF8.GetString(Convert.FromBase64String(tokens.access_token.Split('.')[1])), AppJson.Options);
                        //    var diff = DateTimeOffset.FromUnixTimeSeconds(jwtData.nbf) - DateTimeOffset.UtcNow;
                        //    ResourceLocator.MessageDialogProvider.ShowMessageDialog(diff.TotalSeconds.ToString(), "");
                        //    //if (diff > TimeSpan.Zero)
                        //    //{
                        //    //    if(diff < TimeSpan.FromSeconds(1))
                        //    //        diff = TimeSpan.FromSeconds(1);

                        //    //    diff = diff.Add(TimeSpan.FromSeconds(1));

                        //    //    ResourceLocator.MessageDialogProvider.ShowLoadingPopup(
                        //    //        $"Awaiting valid token from MAL... {diff.TotalSeconds:N0}s", "");
                        //    //    for (int i = 1; i <= (int)diff.TotalSeconds + 1; i++)
                        //    //    {
                        //    //        await Task.Delay(TimeSpan.FromSeconds(1));
                        //    //        ResourceLocator.MessageDialogProvider.UpdateLoadingPopup(
                        //    //            $"Awaiting valid token from MAL... {(diff.TotalSeconds - i):N0}s", "");
                        //    //    }

                        //    //    ResourceLocator.MessageDialogProvider.HideLoadingDialog();
                        //    //}
                        //}
                        //catch (Exception e)
                        //{
                        //    //unknown format
                        //    var diff = TimeSpan.FromSeconds(10);
                        //    ResourceLocator.MessageDialogProvider.ShowLoadingPopup(
                        //        $"Awaiting valid token from MAL... {diff.TotalSeconds:N0}s", "");
                        //    for (int i = 1; i <= (int)diff.TotalSeconds; i++)
                        //    {
                        //        await Task.Delay(TimeSpan.FromSeconds(1));
                        //        ResourceLocator.MessageDialogProvider.UpdateLoadingPopup(
                        //            $"Awaiting valid token from MAL... {(diff.TotalSeconds - i):N0}s", "");
                        //    }

                        //    ResourceLocator.MessageDialogProvider.HideLoadingDialog();
                        //}

                        Settings.ApiToken = tokens.access_token;
                        if (!string.IsNullOrEmpty(tokens.refresh_token))
                            Settings.RefreshToken = tokens.refresh_token;
                        _lastRefresh = DateTime.UtcNow;

                        _apiHttpClient = CreateApiHttpClient(Settings.ApiToken);
                    }
                }
                catch (Exception e)
                {
                    //A network hiccup while refreshing is not a dead session, and saying it is
                    //sends the user through a pointless sign-in.
                    var authFailure = AuthFailure.LooksLikeAuthFailure(e);
                    CoreLog.Warn("MalHttpContextProviderBase", "MALPLUS auth context failed (auth=" + authFailure + "): " + e);
                    if (!authFailure && !string.IsNullOrEmpty(Settings.ApiToken) &&
                        (DateTimeOffset.FromUnixTimeSeconds(Settings.ApiTokenExpires) - DateTimeOffset.UtcNow) > TimeSpan.FromSeconds(30))
                    {
                        _lastRefresh = DateTime.UtcNow;
                        _apiHttpClient = CreateApiHttpClient(Settings.ApiToken);
                        return _apiHttpClient;
                    }
                    _apiHttpClient = null;
                    _lastRefresh = DateTime.MinValue;
                    if (authFailure)
                        ResourceLocator.DispatcherAdapter.Run(() =>
                            ResourceLocator.MessageDialogProvider.ShowMessageDialog(
                                "Failed to authorize with MyAnimeList, please try signing in again.", "Error"));
                    throw;
                }

                return _apiHttpClient;
            }
            finally
            {
                _semaphoreSlim.Release();
            }
        }

        protected abstract Task<CsrfHttpClient> ObtainContext();

        public void ErrorMessage(string what)
        {
            CoreLog.Warn("MalHttpContextProviderBase", $"MALPLUS {what} query failed (hacky endpoint)");
        }

        public virtual async Task<CsrfHttpClient> GetHttpContextAsync(bool skipAtuhCheck = false)
        {
            if(!Credentials.Authenticated && !skipAtuhCheck)
                return new CsrfHttpClient(ResourceLocator.MalHttpContextProvider.GetHandler()) { Disabled = true };

            if (_httpClient != null)
                return _httpClient;

            await Task.Delay(100);
            await _semaphoreSlim.WaitAsync();
            try
            {
                if (_httpClient == null)
                    _httpClient = await ObtainContext();

                return _httpClient;
            }
            catch (Exception e)
            {
                _exc = e;

                // Once, not once per screen. Every page that could not get a context used to draw its
                // own notice, so a single failure at startup grew into one banner per page the reader
                // opened, all saying the same thing about the same session.
                if (e.Message.Contains("Unable to authorize") && !_warnedAboutAuth)
                {
                    _warnedAboutAuth = true;
                    CoreLog.Warn("MalHttpContextProviderBase", "MALPLUS website auth check failed: " + e.Message);
                }

                return new CsrfHttpClient(ResourceLocator.MalHttpContextProvider.GetHandler())
                {
                    Token = "None"
                };
            }
            finally
            {
                _semaphoreSlim.Release();
            }
        }

        /// <summary>
        ///     Whether the reader has already been told the website session could not be authorised.
        /// </summary>
        private static bool _warnedAboutAuth;

        /// <summary>
        ///     Clears the "already warned" flag, so a session that starts working again can warn again
        ///     if it later stops.
        /// </summary>
        public void ResetAuthWarning() => _warnedAboutAuth = false;

        public void Invalidate()
        {
            _httpClient?.ExpiredDispose();
            _httpClient = null;
            _contextExpirationTime = null;
            InvalidateApiContext();
        }

        public abstract HttpClientHandler GetHandler();

        protected FormUrlEncodedContent LoginPostBody
        {
            get
            {
                var loginPostInfo = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("user_name", Credentials.UserName),
                    new KeyValuePair<string, string>("password", Credentials.Password),
                    new KeyValuePair<string, string>("sublogin", "Login"),
                    new KeyValuePair<string, string>("cookie", "1"),
                    new KeyValuePair<string, string>("submit", "1"),
                    new KeyValuePair<string, string>("csrf_token", _httpClient.Token),
                    new KeyValuePair<string, string>("g-recaptcha-response", "03AGdBq26L7XLbz4ZBud-qOsVbW7gMKggzg81EKyaxF3uaXuwNspa2kfr570Q2qpV9UQ3i6n-S6Mf738-5KROfCGohykKaOLIPZRLR6wBH15-8tk-1IzqW-TYArPe-03S7h2wptvKIlG9xZRonmFndkZrJ9O8gcWlVMDGIdOE8OJ6LfTRkc4H6nh5UWwQsK-iqObn3FGsvNxy2EFilVyZ1-susUAGqFzX5KkfuxXW3RlOdikP_3mFXxniTzZ6Z54WXHdGeJJXKL9AONpzOGWjh78NrPxTU_ZCgvQuBryc7ZEcajIb6aoE8p-8FdwAbbOKaPqCd6WlG3VnkLAGKKeo7vFqq5VJEdebIGIek1VJ4LUAyIRg-gEdt3WcdpcXWp8SwwPLVt_cKW-mtSySQn-G2a_y5mVhW02XsZiA7vWhfZUpDgvqy4A7Z1yjEYPe6rAdhuDDzyLqcZ5uj")
                };
                return new FormUrlEncodedContent(loginPostInfo);
            }
        }


        public class TokenResponse
        {
            public string token_type { get; set; }
            public int expires_in { get; set; }
            public string access_token { get; set; }
            public string refresh_token { get; set; }
        }
    }


    public class Root
    {
        public string aud { get; set; }
        public string jti { get; set; }
        public int iat { get; set; }
        public int nbf { get; set; }
        public int exp { get; set; }
        public string sub { get; set; }
        public List<object> scopes { get; set; }
    }
}
