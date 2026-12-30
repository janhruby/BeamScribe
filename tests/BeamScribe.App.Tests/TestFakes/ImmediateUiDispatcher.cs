using BeamScribe.App.Services;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => true;

    public void Invoke(Action action) => action();

    public void BeginInvoke(Action action) => action();
}
