using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using MALPlus.XShared.Comm.MagicalRawQueries;

namespace MALPlus.Tests;

public class CsrfHttpClientTests
{
    [Fact]
    public async Task DisabledClient_GetAndPost_CompleteImmediatelyWithForbidden()
    {
        using var handler = new HttpClientHandler();
        var client = new CsrfHttpClient(handler) { Disabled = true };

        var getTask = client.GetAsync("https://myanimelist.net/");
        var postTask = client.PostAsync("https://myanimelist.net/", new StringContent("test"));

        Assert.True(getTask.IsCompleted);
        Assert.True(postTask.IsCompleted);

        using var getResp = await getTask;
        using var postResp = await postTask;

        Assert.Equal(HttpStatusCode.Forbidden, getResp.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, postResp.StatusCode);
    }

    [Fact]
    public void ParseTokenFromHtml_ExtractsMetaCsrfToken()
    {
        using var handler = new HttpClientHandler();
        var client = new CsrfHttpClient(handler);

        var ok = client.ParseTokenFromHtml(
            "<html><head><meta name='csrf_token' content='abc123token'></head><body></body></html>");

        Assert.True(ok);
        Assert.Equal("abc123token", client.Token);
    }

    [Fact]
    public void ParseTokenFromHtml_ReturnsFalseWhenMissing()
    {
        using var handler = new HttpClientHandler();
        var client = new CsrfHttpClient(handler);

        var ok = client.ParseTokenFromHtml("<html><head><title>Login</title></head><body></body></html>");

        Assert.False(ok);
        Assert.Null(client.Token);
    }
}
