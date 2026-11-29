using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace CompanionStrip
{
    /// <summary>Presses buttons through Companion's HTTP API (port 8000 by default).</summary>
    public sealed class Presser
    {
        private readonly HttpClient http =
            new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };

        // One queue per button, so a release never overtakes its press.
        private readonly Task[] queues = new Task[Config.ButtonCount];

        /// <summary>(button index, error message). Raised on a worker thread.</summary>
        public event Action<int, string> Failed;

        public static string ButtonUrl(Config config, int index)
        {
            return "http://" + config.Host + ":" + config.HttpPort + "/api/location/" + config.Location(index);
        }

        /// <summary>Call from the UI thread. action is "down" or "up".</summary>
        public Task Send(int index, string buttonUrl, string action)
        {
            var previous = queues[index] ?? Task.FromResult(true);
            var next = previous.ContinueWith(_ => Post(index, buttonUrl + "/" + action), TaskScheduler.Default).Unwrap();
            queues[index] = next;
            return next;
        }

        private async Task Post(int index, string url)
        {
            try
            {
                using (var response = await http.PostAsync(url, new StringContent("")).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        Fail(index, "HTTP " + (int)response.StatusCode + " from " + url);
                }
            }
            catch (TaskCanceledException)
            {
                Fail(index, "Timed out: " + url);
            }
            catch (Exception e)
            {
                Fail(index, e.GetBaseException().Message);
            }
        }

        private void Fail(int index, string message)
        {
            var handler = Failed;
            if (handler != null) handler(index, message);
        }
    }
}
