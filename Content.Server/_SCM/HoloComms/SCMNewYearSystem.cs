using System.Threading.Tasks;
using Content.Server._SCM.Hearing;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.Corvax.TTS;
using Content.Shared._SCM.HoloComms;
using Content.Shared.Chat;
using Content.Shared.Corvax.TTS;
using Content.Shared.GameTicking;
using Content.Shared.Holopad;
using Content.Shared.Silicons.StationAi;
using Content.Shared.StatusIcon.Components;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._SCM.HoloComms;

public sealed partial class SCMNewYearSystem : EntitySystem
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IChatManager _messages = default!;
    [Dependency] private DeafSpeechSystem _hearing = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private TTSSystem _tts = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, EntityUid> _projections = new();
    private TTSVoicePrototype? _voice;
    private Task<byte[]?>? _audio;
    private string _message = string.Empty;
    private int _line;
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => Stop());
    }

    public bool TryStart(TTSVoicePrototype voice, out int count)
    {
        count = 0;
        if (_voice != null)
            return false;

        _voice = voice;
        _line = 0;
        Project();
        count = _projections.Count;
        Speak(Loc.GetString("scm-newyear-intro"));
        _next = _timing.CurTime + TimeSpan.FromSeconds(6);
        PrepareLine();
        return true;
    }

    private void Project()
    {
        // Keep emergency projections independent of calls and their speaker routing.
        var pads = EntityQueryEnumerator<HolopadComponent, TransformComponent>();
        while (pads.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapID == MapId.Nullspace || HasComp<HoloCommsModuleComponent>(uid) ||
                HasComp<StationAiCoreComponent>(uid))
                continue;

            if (_projections.TryGetValue(uid, out var projection) && !TerminatingOrDeleted(projection))
                continue;

            projection = SpawnAttachedTo("SCMNewYearHologram", new EntityCoordinates(uid, 0, 0)); // SCM
            // No linked player to show SSD for, and no ID for the security HUD.
            RemComp<StatusIconComponent>(projection);
            _projections[uid] = projection;
        }
    }

    private void PrepareLine()
    {
        _line++;
        _message = Loc.GetString($"scm-newyear-line-{_line}");
        _audio = _tts.PrepareAnnouncement(_message, _voice!);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_voice == null || _timing.CurTime < _next)
            return;

        if (_audio == null)
        {
            Stop();
            return;
        }

        if (!_audio.IsCompleted)
            return;

        Project();
        var text = _line == 6 ? $"{Loc.GetString("scm-newyear-midnight")}\n{_message}" : _message;
        Speak(text, _audio.IsCompletedSuccessfully ? _audio.GetAwaiter().GetResult() : null);
        if (_audio.Exception != null)
            Log.Warning($"New Year TTS failed: {_audio.Exception}");

        _next = _timing.CurTime + TimeSpan.FromSeconds(2 + _message.Length / 12d);
        _audio = null;
        if (_line < 14)
            PrepareLine();
    }

    private void Speak(string text, byte[]? audio = null)
    {
        foreach (var session in _players.Sessions)
        {
            if (session.Channel is not { IsConnected: true } ||
                session.AttachedEntity is not { Valid: true } listener ||
                NearestProjection(listener) is not { } source)
                continue;

            var heard = text;
            var deaf = _hearing.IsDeaf(listener, out var partialSpeech);
            if (deaf)
            {
                if (!partialSpeech)
                    continue;

                heard = _hearing.Garble(text);
            }

            var wrapped = _chat.WrapPublicMessage(source, Name(source), heard);
            _messages.ChatMessageToOne(ChatChannel.Local, heard, wrapped, source, false, session.Channel);
            if (!deaf && audio is { Length: > 0 })
                RaiseNetworkEvent(new PlayTTSEvent(audio, GetNetEntity(source)), session);
        }
    }

    private EntityUid? NearestProjection(EntityUid listener)
    {
        var coords = Transform(listener).Coordinates;
        var range = (float) ChatSystem.VoiceRange;
        EntityUid? nearest = null;
        foreach (var projection in _projections.Values)
        {
            if (TerminatingOrDeleted(projection) ||
                !coords.TryDistance(EntityManager, Transform(projection).Coordinates, out var distance) ||
                distance >= range)
                continue;

            range = distance;
            nearest = projection;
        }

        return nearest;
    }

    public bool Stop()
    {
        if (_voice == null)
            return false;

        foreach (var projection in _projections.Values)
            QueueDel(projection);

        _projections.Clear();
        _voice = null;
        _audio = null;
        return true;
    }
}
