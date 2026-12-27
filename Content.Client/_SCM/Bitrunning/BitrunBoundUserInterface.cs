using Content.Shared._SCM.Bitrunning;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._SCM.Bitrunning;

[UsedImplicitly]
public sealed class BitrunBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private BitrunWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<BitrunWindow>();
        _window.Requested += session => SendMessage(new BitrunRequest(session));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is BitrunState bitrun)
            _window?.SetState(bitrun);
    }
}
