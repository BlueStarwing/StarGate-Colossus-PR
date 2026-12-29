using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Corvax.TTS;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._SCM.HoloComms;

[AdminCommand(AdminFlags.Round)]
public sealed partial class SCMNewYearCommand : LocalizedEntityCommands
{
    [Dependency] private SCMNewYearSystem _broadcast = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override string Command => "scmnewyear";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length > 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (args is ["stop"])
        {
            shell.WriteLine(Loc.GetString(_broadcast.Stop() ? "cmd-scmnewyear-stopped" : "cmd-scmnewyear-idle"));
            return;
        }

        var id = args.Length == 0 ? "Mita" : args[0];
        if (!_prototypes.TryIndex<TTSVoicePrototype>(id, out var voice))
        {
            shell.WriteError(Loc.GetString("cmd-scmnewyear-voice", ("voice", id)));
            return;
        }

        if (!_broadcast.TryStart(voice, out var count))
        {
            shell.WriteError(Loc.GetString("cmd-scmnewyear-busy"));
            return;
        }

        shell.WriteLine(Loc.GetString("cmd-scmnewyear-started", ("count", count), ("voice", id)));
    }
}
