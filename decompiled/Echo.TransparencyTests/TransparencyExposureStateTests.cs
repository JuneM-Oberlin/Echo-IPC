using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyExposureStateTests
{
    [Fact]
    public void New_state_is_restricted_and_reconstruction_resets_it()
    {
        var state = new TransparencyExposureState();
        state.RequestEnable();
        Assert.True(state.ConfirmEnable());
        Assert.Equal(TransparencyDiagnosticsMode.Expanded, state.Mode);

        Assert.Equal(
            TransparencyDiagnosticsMode.Restricted,
            new TransparencyExposureState().Mode);
    }

    [Fact]
    public void Request_and_cancel_never_enable_expanded_mode()
    {
        var state = new TransparencyExposureState();
        state.RequestEnable();
        Assert.True(state.ConfirmationPending);

        state.CancelEnable();

        Assert.False(state.ConfirmationPending);
        Assert.Equal(TransparencyDiagnosticsMode.Restricted, state.Mode);
        Assert.False(state.ConfirmEnable());
    }

    [Fact]
    public void Disable_takes_effect_immediately()
    {
        var state = new TransparencyExposureState();
        state.RequestEnable();
        state.ConfirmEnable();

        Assert.True(state.DisableExpanded());
        Assert.Equal(TransparencyDiagnosticsMode.Restricted, state.Mode);
    }

    [Fact]
    public async Task Disable_prevents_an_in_flight_confirmation_from_reenabling_expanded_mode()
    {
        var state = new TransparencyExposureState();
        using var confirmationPaused = new ManualResetEventSlim();
        using var continueConfirmation = new ManualResetEventSlim();
        state.BeforeConfirmEnableForTest = () =>
        {
            confirmationPaused.Set();
            continueConfirmation.Wait();
        };

        state.RequestEnable();
        var confirming = Task.Run(state.ConfirmEnable);
        Assert.True(confirmationPaused.Wait(TimeSpan.FromSeconds(5)));

        var disabling = Task.Run(state.DisableExpanded);
        try
        {
            Task completed = await Task.WhenAny(disabling, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(disabling, completed);
        }
        finally
        {
            continueConfirmation.Set();
        }

        Assert.False(await confirming);
        Assert.False(await disabling);

        Assert.Equal(TransparencyDiagnosticsMode.Restricted, state.Mode);
    }
}
