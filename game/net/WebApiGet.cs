namespace Ms2Godot.Net;

/// <summary>
/// The client's CWinHttpClient GET on a worker thread (UIGuildDialog::RequestHistoryGuildMarkToWeb @0x141976b60): the answer body goes to
/// the callback once, on the pool thread (it makes no engine call: the guild dialog's callback only parses the answer into its own marks under a lock, and the next Tick on the main thread hands them to the page); a request that fails (no connection, a status other than success, an answer over <see cref="MaxAnswer"/>) never calls it.
/// </summary>
public static class WebApiGet
{
    /// <summary>The longest answer taken: a longer one fails the request before it fills the memory (HttpClient's own limit is
    /// 2 GB). The history page's answer is a few KB.</summary>
    public const int MaxAnswer = 4 << 20;

    static readonly System.Net.Http.HttpClient client = new() { Timeout = System.TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxAnswer };

    public static void Get(string url, System.Action<string> done)
    {
        System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                using var reply = await client.GetAsync(url);
                if (!reply.IsSuccessStatusCode) return;
                done(await reply.Content.ReadAsStringAsync());
            }
            catch (System.Net.Http.HttpRequestException) { }
            catch (System.Threading.Tasks.TaskCanceledException) { }
        });
    }
}
