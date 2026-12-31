using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http.Json; // SCM
using Content.Shared.CCVar;
using Prometheus;
using Robust.Shared.Configuration;

namespace Content.Server.Corvax.TTS;

// ReSharper disable once InconsistentNaming
public sealed partial class TTSManager // SCM
{
    private static readonly Histogram RequestTimings = Metrics.CreateHistogram(
        "tts_req_timings",
        "Timings of TTS API requests",
        new HistogramConfiguration
        {
            LabelNames = ["type"],
            Buckets = Histogram.ExponentialBuckets(.1, 1.5, 10),
        });

    private static readonly Counter WantedCount = Metrics.CreateCounter(
        "tts_wanted_count",
        "Amount of wanted TTS audio.");

    private static readonly Counter ReusedCount = Metrics.CreateCounter(
        "tts_reused_count",
        "Amount of reused TTS audio from cache.");

    [Dependency] private IConfigurationManager _cfg = default!; // SCM

    private readonly HttpClient _httpClient = new();

    private ISawmill _sawmill = default!;
    private readonly Dictionary<string, byte[]> _cache = new();
    private readonly List<string> _cacheKeysSeq = new();
    private readonly Dictionary<string, Task<byte[]?>> _pending = new();
    private CancellationTokenSource _requestsCts = new();
    private int _cacheGeneration;
    private int _maxCachedCount = 200;
    private string _apiUrl = string.Empty;

    // SCM-start
    private string _apiToken = string.Empty;
    private sealed record GenerateVoiceResponse(VoiceResult[]? Results);
    private sealed record VoiceResult(byte[]? Audio);
    // SCM-end

    public void Initialize()
    {
        _sawmill = Logger.GetSawmill("tts");
        _cfg.OnValueChanged(CCVars.TTSMaxCache, val =>
        {
            _maxCachedCount = val;
            ResetCache();
        }, true);
        _cfg.OnValueChanged(CCVars.TTSApiUrl, v =>
        {
            _apiUrl = v;
            ResetCache();
        }, true);
        // SCM-start
        _cfg.OnValueChanged(CCVars.TTSApiToken, v =>
        {
            _apiToken = v;
            ResetCache();
        }, true);
        // SCM-end
    }

    /// <summary>
    /// Generates audio with passed text by API
    /// </summary>
    /// <param name="speaker">Identifier of speaker</param>
    /// <param name="text">SSML</param>
    /// <returns>OGG audio bytes or null if failed</returns>
    public async Task<byte[]?> ConvertTextToSpeech(string speaker, string text)
    {
        WantedCount.Inc();
        var cacheKey = GenerateCacheKey(speaker, text);
        if (_cache.TryGetValue(cacheKey, out var data))
        {
            ReusedCount.Inc();
            return data;
        }

        // Coalesce identical requests, including the entire retry chain.
        if (_pending.TryGetValue(cacheKey, out var pending))
            return await pending;

        var request = RequestSpeech(speaker, text, cacheKey, _cacheGeneration, _requestsCts.Token);
        _pending[cacheKey] = request;
        try
        {
            return await request;
        }
        finally
        {
            if (_pending.TryGetValue(cacheKey, out var current) && current == request)
                _pending.Remove(cacheKey);
        }
    }

    private async Task<byte[]?> RequestSpeech(string speaker, string text, string cacheKey,
        int generation, CancellationToken cancellation)
    {
        var retries = Math.Clamp(_cfg.GetCVar(CCVars.TTSRetryCount), 0, 100);
        var configuredDelay = _cfg.GetCVar(CCVars.TTSRetryDelay);
        var delay = TimeSpan.FromSeconds(float.IsFinite(configuredDelay) ? Math.Clamp(configuredDelay, 0f, 60f) : 0.5f);
        for (var attempt = 0; attempt <= retries; attempt++)
        {
            if (attempt > 0)
            {
                try
                {
                    await Task.Delay(delay, cancellation);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
            if (generation != _cacheGeneration)
                return null;

            var reqTime = DateTime.UtcNow;
            string failure;
            try
            {
                // SCM-start
                var body = new
                {
                    api_token = _apiToken,
                    text,
                    speaker,
                    ssml = true,
                    word_ts = false,
                    put_accent = true,
                    put_yo = false,
                    sample_rate = 24000,
                    format = "ogg",
                };
                // SCM-end
                var timeout = Math.Max(1, _cfg.GetCVar(CCVars.TTSApiTimeout));
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                cts.CancelAfter(TimeSpan.FromSeconds(timeout));
                using var response = await _httpClient.PostAsJsonAsync(_apiUrl, body, cts.Token); // SCM
                if (!response.IsSuccessStatusCode)
                    failure = $"HTTP {(int) response.StatusCode}";
                else
                {
                    // SCM-start
                    var result = await response.Content.ReadFromJsonAsync<GenerateVoiceResponse>(cts.Token);
                    if (result?.Results is not [{ Audio: { Length: >= 4 } soundData }, ..] ||
                        !soundData.AsSpan(0, 4).SequenceEqual("OggS"u8))
                    // SCM-end
                        failure = "response does not contain OGG audio";
                    else
                    {
                        if (generation != _cacheGeneration)
                            return null;
                        if (_maxCachedCount > 0)
                        {
                            _cache[cacheKey] = soundData;
                            _cacheKeysSeq.Add(cacheKey);
                            while (_cache.Count > _maxCachedCount)
                            {
                                _cache.Remove(_cacheKeysSeq.First());
                                _cacheKeysSeq.RemoveAt(0);
                            }
                        }
                        RequestTimings.WithLabels("Success").Observe((DateTime.UtcNow - reqTime).TotalSeconds);
                        return soundData;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (cancellation.IsCancellationRequested)
                    return null;
                failure = "request timed out";
            }
            catch (Exception e)
            {
                failure = e.GetType().Name;
            }
            RequestTimings.WithLabels("Error").Observe((DateTime.UtcNow - reqTime).TotalSeconds);
            if (attempt == retries)
                _sawmill.Error($"TTS generation failed after {attempt + 1} attempts: {failure}");
            else
                _sawmill.Warning($"TTS attempt {attempt + 1} failed ({failure}); retrying in {delay.TotalSeconds}s");
        }
        return null;
    }

    public void ResetCache()
    {
        _cacheGeneration++;
        var previous = _requestsCts;
        _requestsCts = new CancellationTokenSource();
        previous.Cancel();
        previous.Dispose();
        _pending.Clear();
        _cache.Clear();
        _cacheKeysSeq.Clear();
    }

    private string GenerateCacheKey(string speaker, string text)
    {
        var key = System.Text.Json.JsonSerializer.Serialize(new[] { speaker, text });
        var keyData = Encoding.UTF8.GetBytes(key);
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        var bytes = sha256.ComputeHash(keyData);
        return Convert.ToHexString(bytes);
    }
}
