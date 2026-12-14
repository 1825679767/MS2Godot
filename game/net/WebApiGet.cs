namespace Ms2Godot.Net;

/// <summary>
/// The client's CWinHttpClient GET on a worker thread (UIGuildDialog::RequestHistoryGuildMarkToWeb @0x141976b60): the answer body goes to
/// the callback once, on the pool thread; a request that fails (no connection, a status other than success) never calls it.
/// </summary>
public static class WebApiGet
{
    static readonly System.Net.Http.HttpClient client = new() { Timeout = System.TimeSpan.FromSeconds(30) };

    public static void Get(string url, System.Action<string> done)
    {
        System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                using var reply = await client.GetAsync(url).ConfigureAwait(false);
                if (!reply.IsSuccessStatusCode) return;
                done(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
            catch (System.Net.Http.HttpRequestException) { }
            catch (System.Threading.Tasks.TaskCanceledException) { }
        });
    }
}
