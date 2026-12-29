// SCM-start
using System.IO;
using System.Linq;
using Content.Goobstation.Client.Audio;
using Content.Shared._SCM.Cyberware;
using Robust.Shared.Audio.Components;
using Robust.Shared.Timing;
// SCM-end
using Content.Shared.CCVar;
using Content.Shared.GameTicking; // SCM
using Content.Shared.Corvax.TTS;
using Content.Shared._SCM.Hearing; // SCM
using Robust.Client.Audio;
using Robust.Client.Player; // SCM
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Utility;

namespace Content.Client.Corvax.TTS;

/// <summary>
/// Plays TTS audio in world.
/// </summary>
// ReSharper disable once InconsistentNaming
public sealed partial class TTSSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IAudioManager _audioManager = default!; // SCM
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IPlayerManager _player = default!; // SCM

    private ISawmill _sawmill = default!;

    private static readonly ResPath Prefix = ResPath.Root / "TTS";

    private const float WhisperFade = 3f;
    private const float MinimalVolume = -6f;
    private const float VoiceRange = 10f;
    private const float WhisperMuffledRange = 5f;

    private int _fileIdx;

    // SCM-start
    [Dependency] private AudioEffectSystem _effects = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Queue<Echo> _echoes = new();
    private readonly Dictionary<EntityUid, Voice> _voices = new();

    // Decode at most one line per frame and drop the oldest if the queue fills.
    private readonly TTSPlaybackQueue _incoming = new();
    private readonly Dictionary<TTSPlaybackQueue.Lane, EntityUid> _playing = new();

    // The main voice and its delayed echo share one OpenAL buffer.
    private readonly List<AudioStream> _streams = new();
    private TimeSpan _nextMix;
    private bool _mixActive;
    private readonly record struct Voice(float Volume, AudioStream Stream);
    private readonly record struct Echo(TimeSpan Due, EntityUid Listener, EntityUid? Source,
        AudioStream Stream, ResolvedPathSpecifier Path, AudioParams Parameters);

    public bool HasVoiceEffect(EntityUid uid) => _voices.ContainsKey(uid) &&
        TryComp<BerserkHeartComponent>(_player.LocalEntity, out var heart) && heart.Active;

    private float Distortion()
    {
        if (!TryComp<BerserkHeartComponent>(_player.LocalEntity, out var heart) || !heart.Active)
            return 0f;
        return 0.18f + 0.82f * heart.Progress(_timing.CurTime);
    }

    /// <summary>Voice lines whose samples are in memory, playing or about to be freed.</summary>
    [ViewVariables]
    public int LoadedLines => _streams.Count;

    public override void FrameUpdate(float frameTime)
    {
        foreach (var lane in _incoming.Lanes)
        {
            if (_playing.ContainsKey(lane) || _playing.Count >= TTSPlaybackQueue.MaximumLanes)
                continue;

            if (_incoming.TryDequeue(lane, _timing.RealTime, out var line) && line != null && CanPlay(line))
            {
                PlayLine(line, lane);
                break;
            }
        }

        if (_voices.Count == 0 && _echoes.Count == 0)
        {
            FreeStreams();
            return;
        }

        var now = _timing.RealTime;
        while (_echoes.TryPeek(out var echo) && echo.Due <= now)
        {
            _echoes.Dequeue();
            if (_player.LocalEntity == echo.Listener && Distortion() > 0f &&
                !HasComp<DeafComponent>(echo.Listener) && (echo.Source == null || Exists(echo.Source)))
                PlayVoice(echo.Stream, echo.Source, echo.Path, echo.Parameters, true);
        }

        if (now < _nextMix)
            return;
        _nextMix = now + TimeSpan.FromSeconds(0.1);
        var amount = Distortion();
        foreach (var (lane, entity) in _playing)
        {
            if (!HasComp<AudioComponent>(entity) || TerminatingOrDeleted(entity))
                _playing.Remove(lane);
        }
        foreach (var (uid, (volume, _)) in _voices)
        {
            if (!TryComp<AudioComponent>(uid, out var audio))
            {
                _voices.Remove(uid);
                continue;
            }

            if (amount > 0f && !_mixActive)
                _effects.TryAddEffect((uid, audio), "Hangar");
            else if (amount == 0f && _mixActive)
                _effects.TryRemoveEffect((uid, audio));

            if (amount > 0f || _mixActive)
                _audio.SetVolume(uid, volume - 12f * amount, audio);
        }
        _mixActive = amount > 0f;
        FreeStreams();
    }

    /// <summary>Frees the lines nothing plays any more. The echo of a voice shares its samples.</summary>
    private void FreeStreams()
    {
        for (var i = _streams.Count - 1; i >= 0; i--)
        {
            var stream = _streams[i];
            if (InUse(stream))
                continue;

            _streams.RemoveAt(i);
            stream.Dispose();
        }
    }

    private bool InUse(AudioStream stream)
    {
        foreach (var voice in _voices.Values)
        {
            if (voice.Stream == stream)
                return true;
        }

        foreach (var echo in _echoes)
        {
            if (echo.Stream == stream)
                return true;
        }

        return false;
    }

    private void PlayVoice(AudioStream stream, EntityUid? source, ResolvedPathSpecifier path, AudioParams parameters, bool delayed, TTSPlaybackQueue.Lane? lane = null)
    {
        var amount = Distortion();
        var mix = parameters.AddVolume(-12f * amount).WithPitchScale(1f - amount * (delayed ? 0.18f : 0.12f));
        var played = source is { } speaker
            ? _audio.PlayEntity(stream, speaker, path, mix)
            : _audio.PlayGlobal(stream, path, mix);
        if (played is not { } voice)
            return;

        if (lane is { } key)
            _playing[key] = voice.Entity;
        _voices[voice.Entity] = new Voice(parameters.Volume, stream);
        if (amount <= 0f)
            return;

        _effects.TryAddEffect((voice.Entity, voice.Component), "Hangar");
        // Share the decoded buffer. The delayed voice also works without OpenAL EFX.
        if (!delayed && _player.LocalEntity is { } listener && _echoes.Count < 12)
        {
            _echoes.Enqueue(new Echo(_timing.RealTime + TimeSpan.FromSeconds(0.235), listener,
                source, stream, path, parameters.AddVolume(-12f + 10f * amount)));
        }
    }
    // SCM-end

    public override void Initialize()
    {
        _sawmill = Logger.GetSawmill("tts");

        SubscribeNetworkEvent<PlayTTSEvent>(OnPlayTTS);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ClearPlayback()); // SCM
    }

    public override void Shutdown()
    {
        ClearPlayback(); // SCM
        base.Shutdown();
    }

    public void RequestPreviewTTS(string voiceId)
    {
        RaiseNetworkEvent(new RequestPreviewTTSEvent(voiceId));
    }

    // SCM-start
    private void ClearPlayback()
    {
        _incoming.Clear();
        _playing.Clear();
        foreach (var uid in _voices.Keys)
        {
            if (!TerminatingOrDeleted(uid))
                Del(uid);
        }
        _voices.Clear();
        _echoes.Clear();
        FreeStreams();
    }

    public static bool IsChannelMuted(string mutedChannels, string? channel) => channel != null &&
        mutedChannels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(channel, StringComparer.Ordinal);

    private bool CanPlay(PlayTTSEvent message) =>
        IsEnabled(message) && !HasComp<DeafComponent>(_player.LocalEntity);

    private bool IsEnabled(PlayTTSEvent message)
    {
        if (_cfg.GetCVar(CCVars.TTSVolume) <= 0)
            return false;

        return message.Kind switch
        {
            TTSPlaybackKind.Radio => _cfg.GetCVar(CCVars.RadioTTSSoundsEnabled)
                && _cfg.GetCVar(CCVars.TTSVolumeRadio) > 0
                && !IsChannelMuted(_cfg.GetCVar(CCVars.TTSMutedRadioChannels), message.RadioChannel),
            TTSPlaybackKind.Announcement => _cfg.GetCVar(CCVars.TTSAnnouncementVolume) > 0,
            _ => true,
        };
    }

    private void OnPlayTTS(PlayTTSEvent ev)
    {
        if (!CanPlay(ev))
            return;

        if (ev.Data is not { Length: > 0 })
        {
            _sawmill.Warning("TTS event has no audio data");
            return;
        }

        _incoming.Enqueue(ev, _timing.RealTime);
    }

    private void PlayLine(PlayTTSEvent ev, TTSPlaybackQueue.Lane lane)
    {
        EntityUid? source = null;
        if (ev.SourceUid is { } netEntity && (!TryGetEntity(netEntity, out source) || TerminatingOrDeleted(source)))
            return;

        // Decode the transient line directly. No shared resource root or temporary audio file.
        var path = Prefix / new ResPath($"{_fileIdx++}.ogg");
        AudioStream stream;
        try
        {
            using var data = new MemoryStream(ev.Data, writable: false);
            stream = _audioManager.LoadAudioOggVorbis(data, path.ToString());
        }
        catch (Exception e)
        {
            _sawmill.Warning($"Failed to decode TTS audio ({ev.Data.Length} bytes): {e.Message}");
            return;
        }

        _streams.Add(stream);
        var audioParams = AudioParams.Default
            .WithVolume(GetVolume(ev))
            .WithMaxDistance(AdjustDistance(ev.IsWhisper));
        PlayVoice(stream, source, new ResolvedPathSpecifier(path), audioParams, false, lane);
    }

    private float GetVolume(PlayTTSEvent message)
    {
        var gain = _cfg.GetCVar(CCVars.TTSVolume) * (message.Kind switch
        {
            TTSPlaybackKind.Radio => _cfg.GetCVar(CCVars.TTSVolumeRadio),
            TTSPlaybackKind.Announcement => _cfg.GetCVar(CCVars.TTSAnnouncementVolume),
            _ => 1f,
        });
        var attenuation = message.Kind == TTSPlaybackKind.Radio ? -3f : 0f;
        if (message.IsWhisper)
            gain /= WhisperFade;

        return MinimalVolume + SharedAudioSystem.GainToVolume(gain) + attenuation;
    }
    // SCM-end

    private float AdjustDistance(bool isWhisper)
    {
        return isWhisper ? WhisperMuffledRange : VoiceRange;
    }
}
