using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
    private async Task DiagnoseReturnToLoginAsync()
    {
        try
        {
            // Nothing to diagnose once MyAnimeList has moved on. This check exists because the
            // classifier below reads whatever the DOM happens to hold, and a submit that succeeded
            // navigates to the OAuth page while the DOM is still the login form carrying the error
            // from an earlier attempt. Reading that turned a good sign-in into "wrong username or
            // password" in front of the user, which is what made it look like the app rejected a
            // password it had actually taken.
            if (_oauthInFlight || LeftLoginFormAlready())
            {
                Probe("diagnose skipped: sign-in already moved on");
                return;
            }

            // A navigation that started but has not landed yet is the same trap wearing a different
            // hat, so let it settle before reading anything.
            if (_navigationInFlight)
            {
                await WaitForNavigationToSettleAsync();
                if (_oauthInFlight || LeftLoginFormAlready())
                {
                    Probe("diagnose skipped after settling: sign-in already moved on");
                    return;
                }
            }

            var js = "(function(){"
                // Rate limiting and transient blocks come back as 400/403 too, and they have nothing
                // to do with the password. Only a page that actually names the credentials is a
                // rejection; everything else is reported as what it is, and an unrecognised page is
                // never silently turned into "wrong password", which is what this did before: a
                // captcha or a rate limit was reported to the user as a bad password.
                + "var t=document.body?document.body.innerText:'';"
                + "var e=document.querySelector('.error,.error-message,#error,.form-error,div[class*=\"error\"],div[class*=\"Error\"]');"
                + "var msg=(e?((e.innerText||e.value||'')+''):'')||((t.match(/[^\\n]*(incorrect|invalid|wrong|credentials|password|denied|too many|rate|captcha|robot|blocked|temporarily)[^\\n]*/i)||[''])[0]);"
                + "var head=(document.title||'')+' >> '+msg.trim().slice(0,200);"
                // Rendered captcha / turnstile: the one case where the user genuinely has to do something.
                + "var els=document.querySelectorAll('iframe[src*=\"recaptcha\"],iframe[src*=\"challenges.cloudflare\"],iframe[title*=\"challenge\"],div.g-recaptcha,div.cf-turnstile,input[name=\"cf-turnstile-response\"],#captcha,div[class*=\"captcha\"]');"
                + "for(var i=0;i<els.length;i++){"
                + "var r=els[i].getBoundingClientRect();"
                + "var st=getComputedStyle(els[i]);"
                + "if(r.width>40&&r.height>20&&st.display!=='none'&&st.visibility!=='hidden')return 'challenge|'+head;}"
                // Throttling / captcha text checked before credentials so rate-limit messages
                // mentioning username/password are not misclassified as wrong password.
                + "if(/not a robot|verification required|confirm you'?re not a robot|confirme que es humano|security check|complete the captcha|human verification/i.test(t))return 'challenge|'+head;"
                + "if(/too many requests|rate limit|slow down|try again later|temporarily blocked|too many failed/i.test(t))return 'throttled|'+head;"
                // Credentials named explicitly.
                + "if(/incorrect (?:username|password|credentials)|invalid (?:username|password|credentials)|wrong (?:username|password)|username or password/i.test(t))return 'denied|'+head;"
                + "if(/400|bad request|403|forbidden|access denied|error occurred|internal server error|500|502|503|504|service unavailable|cloudflare/i.test(t))return 'server|'+head;"
                + "return 'unknown|'+head;})();";
            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            Probe("diagnose result=" + result);

            // Ordered from the most specific to the least. Anything unrecognised falls through to
            // the manual sign-in rather than to an accusation about the user's password.
            if (result == null)
            {
                _autoVerdictReached = true;
                FallbackToManual("MyAnimeList did not answer. Try signing in on their site.");
                return;
            }

            // The attempt is decided from here on. Marked before acting so the submit loop, which
            // may be between its two fallback attempts at this very moment, stops instead of
            // sending the credentials again behind the verdict.
            _autoVerdictReached = true;

            if (result.Contains("challenge"))
            {
                FallbackToManual("MyAnimeList is asking for verification (captcha). Tap \"Use the MyAnimeList site instead\" below.");
                return;
            }
            if (result.Contains("denied"))
            {
                // ResetToForm clears the OAuth flags too: a rejected password still travels back
                // through MyAnimeList's OAuth pages, so they must not be left set for the next
                // attempt to trip over.
                FailAuto("Wrong username or password.");
                return;
            }
            if (result.Contains("throttled"))
            {
                FallbackToManual("MyAnimeList is rate limiting logins. Wait a moment and try again.");
                return;
            }
            if (result.Contains("server"))
            {
                FallbackToManual("MyAnimeList returned a server error. Try again shortly, or use the MyAnimeList site instead.");
                return;
            }

            FallbackToManual("Sign-in did not complete. Tap \"Use the MyAnimeList site instead\" below.");
        }
        catch (Exception ex)
        {
            // A WebView that cannot even be evaluated is not evidence about the credentials.
            Probe("diagnose failed: " + ex.GetType().Name);
            FallbackToManual("Could not read MyAnimeList's answer. Try signing in on their site.");
        }
    }

    private async Task AcceptConsentOrFallBackAsync()
    {
        try
        {
            Probe("AcceptConsentOrFallBackAsync started");
            for (var attempt = 0; attempt < 8; attempt++)
            {
                if (!_autoMode || _consentClicked)
                    return;
                if (attempt > 0)
                    await Task.Delay(400);
                if (!_autoMode || _consentClicked)
                    return;
                if (await TryApproveConsentAsync())
                {
                    _consentClicked = true;
                    Probe("Consent approved automatically!");
                    return;
                }
            }
            if (!_autoMode || _consentClicked)
                return;
            Probe("Automatic consent click not found after attempts. Revealing WebOverlay for user review.");
            _autoCts?.Cancel();
            OverlayHint.Text = "Review and tap Allow to connect MAL+ to your account";
            OverlayHint.IsVisible = true;
            WebOverlay.IsVisible = true;
        }
        catch (Exception ex)
        {
            Probe("AcceptConsent ex: " + ex.Message);
        }
        finally
        {
            _consentInFlight = false;
        }
    }

    private async Task<bool> TryApproveConsentAsync()
    {
        try
        {
            if (_consentClicked)
                return false;

            const string js = @"(function(){
                var t = (document.title || '') + ' ' + (document.body ? document.body.innerText : '');
                if (/confirme que es humano|security check|challenge|robot|captcha|no es un bot|turnstile|recaptcha/i.test(t)) {
                    return 'challenge';
                }
                if (/400\s*bad request|bad request/i.test(t)) {
                    return 'error:400';
                }
                var btn = document.querySelector('input[value=""Allow""], button.button--primary, input.button--primary, input[value=""Authorize""], button[value=""Authorize""]')
                       || Array.from(document.querySelectorAll('input[type=submit],button,a.btn,input[type=button]')).find(b => {
                           var val = ((b.value || b.innerText || b.textContent || '')).trim().toLowerCase();
                           return val === 'allow' || val === 'authorize' || val === 'permitir' || val === 'continuar' || val.indexOf('allow') >= 0;
                       });
                if (!btn || btn.disabled || btn.getAttribute('data-malplus-clicked'))
                    return 'notfound';
                var action = document.querySelector('input[name=""action_type""]');
                if (action) action.value = 'approve_authz';
                btn.setAttribute('data-malplus-clicked', '1');
                btn.click();
                return 'clicked:allow';
            })();";

            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            Probe("consent click=" + result);
            if (result != null && result.Contains("challenge"))
            {
                Probe("Challenge detected on consent screen. Revealing WebOverlay immediately for user completion.");
                _consentInFlight = false;
                _autoCts?.Cancel();
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    OverlayHint.Text = "Please complete the security check to connect your account";
                    OverlayHint.IsVisible = true;
                    WebOverlay.IsVisible = true;
                });
                return false;
            }
            if (result != null && result.Contains("error:400"))
            {
                Probe("Consent page is 400 Bad Request. Purging cookies and resetting to clean login form.");
                _consentClicked = false;
                _consentInFlight = false;
                _autoCts?.Cancel();
                _ = Task.Run(async () =>
                {
                    Credentials.ClearMalWebSession();
                    Credentials.PurgeAllWebCookies();
#if WINDOWS
                    await PurgeAllWindowsCookiesAsync();
#endif
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        ResetToForm("MyAnimeList session expired. Please sign in again.");
                        _ = LoadCleanLoginFormAsync(CancellationToken.None);
                    });
                });
                return false;
            }
            return result != null && result.StartsWith("clicked", StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            Probe("TryApproveConsent error: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Clicks a button on the MyAnimeList page by its label. The whole point of the
    /// WebView here is to be invisible: the privacy notice and the OAuth consent screen
    /// both need a click, and the user must never be the one making it.
    /// </summary>
    private async Task<bool> TryClickButtonAsync(string what, params string[] labels)
    {
        try
        {
            var wanted = string.Join(",", labels.Select(l => "'" + JsEscape(l.ToLowerInvariant()) + "'"));
            var js = "(function(){"
                + "var want=[" + wanted + "];"
                + "var nodes=document.querySelectorAll('button,input[type=submit],input[type=button],a.btn,div.btn');"
                + "for(var i=0;i<nodes.length;i++){"
                + "var n=nodes[i];"
                + "if(!n||n.disabled)continue;"
                + "var t=((n.value||n.innerText||n.textContent||'')+'').trim().toLowerCase();"
                + "if(!t)continue;"
                + "for(var j=0;j<want.length;j++){"
                + "if(t===want[j]||t.indexOf(want[j])>=0){n.click();return 'clicked:'+t;}}}"
                + "return 'notfound';})();";
            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            Probe(what + " click=" + result);
            return result != null && result.StartsWith("clicked", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string JsEscape(string value)
    {
        return (value ?? string.Empty).Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", string.Empty).Replace("\r", string.Empty);
    }
}
