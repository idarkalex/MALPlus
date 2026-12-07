using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Main;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class LogInPage
{
    private async Task AutoFillAndSubmitAsync(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            // Create _leftLoginForm before b.click() so an immediate navigation in
            // OnAuthNavigating is never missed before SubmitWithFallbacksAsync starts.
            _leftLoginForm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var js = "(function(){"
                + "var wt=document.body&&/we value your privacy/i.test(document.body.innerText);"
                + "if(wt)return 'wall';"
                + "var u=document.querySelector('input[name=\"user_name\"]')||document.querySelector('input[type=\"text\"]');"
                + "var p=document.querySelector('input[name=\"password\"]')||document.querySelector('input[type=\"password\"]');"
                + "if(!u||!p)return 'nofields';"
                + "u.focus();u.value='" + JsEscape(_autoUser) + "';u.dispatchEvent(new Event('input',{bubbles:true}));"
                + "p.focus();p.value='" + JsEscape(_autoPass) + "';p.dispatchEvent(new Event('input',{bubbles:true}));"
                + "var f=u.form||p.form;"
                + "var b=document.querySelector('input[type=\"submit\"]')||document.querySelector('button[type=\"submit\"]')||document.querySelector('.btn-submit');"
                + "window.__malplusP=!!(f&&b);"
                + "if(b){b.click();}"
                + "return 'filled';})();";
            var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(js));
            Probe("autofill result=" + result);
            if (token.IsCancellationRequested || !_autoMode)
                return;
            if (result != null && result.Contains("wall"))
            {
                // MyAnimeList gates the login form behind its privacy notice. The user is
                // never supposed to see MAL's pages, so accept it ourselves and retry.
                if (await TryClickButtonAsync("privacy", "agree", "accept", "i agree", "allow", "accept all"))
                {
                    ShowBusy(true, "Accepting MyAnimeList's privacy notice…");
                    await Task.Delay(2500, token);
                    await AutoFillAndSubmitAsync(token);
                    return;
                }
                FallbackToManual("Could not pass MyAnimeList's privacy notice. Use the MyAnimeList site instead.");
            }
            else if (result != null && result.Contains("filled"))
            {
                // Submitting is the hard part. MyAnimeList's form needs its own submit
                // handler to run: a synthetic click is untrusted and gets ignored, and a
                // bare form.submit() skips the handler, so MAL answers the POST with a
                // 400 that has nothing to do with the password. Try all three, checking
                // after each whether the page actually moved on.
                _autoSubmitted = true;
                ShowBusy(true, "Verifying your credentials…");
                _autoCts?.Cancel();
                _autoCts = new CancellationTokenSource();
                _ = AutoTimeoutAsync(_autoCts.Token);
                // The token of the CTS we just cancelled is dead, so the submit loop has to
                // use the new one; reusing the old one aborted the attempt instantly and
                // reported "could not fill the login form" right after a successful submit.
                if (await SubmitWithFallbacksAsync(_autoCts.Token))
                    return;
                if (_autoVerdictReached || !_autoMode)
                    return;
                FailAuto("Could not submit the login form. Try again.");
            }
            else
            {
                // No fields means the WebView is not on the login form. While MyAnimeList is
                // bouncing through its own OAuth redirect that is expected, and it means the
                // credentials were already accepted: without this the sign in finished and then
                // announced "Could not fill the login form" on top of it.
                if (_oauthInFlight)
                {
                    Probe("no login fields, but OAuth is already in flight");
                    return;
                }

                FallbackToManual("Could not load MyAnimeList's login form. Try again or use the MyAnimeList site instead.");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!_autoMode || (token.CanBeCanceled && token.IsCancellationRequested))
                return;
            FallbackToManual("Could not fill the login form. Use the MyAnimeList site instead.");
        }
    }

    private async Task<bool> SubmitWithFallbacksAsync(CancellationToken token)
    {
        var attempts = new (string Name, string Js)[]
        {
            ("submit-event",
                "(function(){var f=document.querySelector('form');if(!f)return 'noform';"
                + "return f.dispatchEvent(new Event('submit',{bubbles:true,cancelable:true}))?'dispatched':'blocked';})();"),
            ("prototype-submit",
                "(function(){var f=document.querySelector('form');if(!f)return 'noform';"
                + "HTMLFormElement.prototype.submit.call(f);return 'submitted';})();"),
        };
        foreach (var attempt in attempts)
        {
            // A submit that already worked does not get a second one. The loop used to fire the
            // fallback 40ms after a submit that had started a perfectly good navigation, and that
            // second POST landed on top of the first and bounced the sign-in back to the form.
            // The verdict check is the same idea one step later: the classifier can decide while
            // this loop is between attempts, and a decided attempt must not be re-sent.
            if (LeftLoginFormAlready() || _oauthInFlight || _autoVerdictReached)
            {
                Probe("submit " + attempt.Name + " skipped: attempt already resolved");
                return !_autoVerdictReached;
            }

            _leftLoginForm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var result = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(attempt.Js));
                Probe("submit " + attempt.Name + "=" + result);
            }
            catch (Exception)
            {
            }
            if (await WaitForLoginFormToGoAsync(token))
                return true;
        }
        return false;
    }

    // A submit that navigates is the common case, and OnAuthNavigating already sees that
    // navigation, so it completes the task and this returns at once. The poller stays as
    // the fallback for MyAnimeList replacing the DOM without navigating, which used to cost
    // up to twelve 500ms round trips per attempt before anything was noticed.
    private async Task<bool> WaitForLoginFormToGoAsync(CancellationToken token)
    {
        const string stillHere = "(function(){return document.querySelector('input[type=\"password\"]')?'here':'gone';})();";
        var left = _leftLoginForm?.Task ?? Task.CompletedTask;

        for (var waited = 0; waited < 12; waited++)
        {
            try
            {
                await Task.Delay(500, token);
            }
            catch (TaskCanceledException)
            {
                return false;
            }

            if (left.IsCompletedSuccessfully)
                return true;

            var here = await MainThread.InvokeOnMainThreadAsync(() => AuthWebView.EvaluateJavaScriptAsync(stillHere));
            if (here != null && here.Contains("gone"))
                return true;
        }
        return false;
    }

    private static bool IsLoginFormUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return false;
        // maloauth used to be counted as a login form url. It is not: it is where a SUCCESSFUL
        // sign-in lands, so counting it let the page be read as the form and its contents judged
        // as the answer to a submit that had already been taken.
        return url.Contains("login.php", StringComparison.OrdinalIgnoreCase) ||
               url.EndsWith("/login", StringComparison.OrdinalIgnoreCase);
    }

    private TaskCompletionSource<bool> _leftLoginForm;
    private bool _oauthInFlight;

    /// <summary>
    ///     True between a navigation starting and its page committing. The WebView can be asked for
    ///     its DOM during that window and will hand back the page it has not replaced yet, so
    ///     anything that reads the page has to wait it out.
    /// </summary>
    private volatile bool _navigationInFlight;

    /// <summary>
    ///     Set once the classifier has reached a verdict about the attempt. The submit loop keeps
    ///     its fallback attempts behind a fresh navigation check, and a verdict arriving in between
    ///     used to be overrun by the next submit, which then bounced the sign-in back to the form.
    /// </summary>
    private volatile bool _autoVerdictReached;

    /// <summary>
    ///     The submit already took the WebView off the login form, which is the success signal. The
    ///     task is completed from the navigation handler, so this is a read and not a guess.
    /// </summary>
    private bool LeftLoginFormAlready()
    {
        var left = _leftLoginForm;
        return left != null && left.Task.IsCompleted;
    }

    /// <summary>
    ///     Waits for the page in flight to commit, giving up rather than hanging when the navigation
    ///     never completes: a caller that is about to classify must always get an answer.
    /// </summary>
    private async Task WaitForNavigationToSettleAsync()
    {
        for (var i = 0; i < 25 && _navigationInFlight; i++)
            await Task.Delay(100);
    }
}
