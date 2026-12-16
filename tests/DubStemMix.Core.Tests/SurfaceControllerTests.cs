using DubStemMix.Core.Audio;
using DubStemMix.Core.Control;
using DubStemMix.Core.Midi;
using DubStemMix.Core.Models;

namespace DubStemMix.Core.Tests;

public class SurfaceControllerTests
{
    private static (MixState State, SurfaceController Controller) NewController()
    {
        var state = new MixState();
        var controller = new SurfaceController(state);
        return (state, controller);
    }

    [Fact]
    public void Mix_sends_adopt_the_first_touch()
    {
        (MixState state, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.Knob(0, 0, 0.23));

        Assert.Equal(0.23f, state.Strips[0].SendDelay, 6);
    }

    [Fact]
    public void Fx_knobs_need_soft_takeover()
    {
        (MixState state, SurfaceController controller) = NewController();
        state.SetFx(FXParameter.delayTime, 0.5);
        controller.SetPage(ConsolePage.Fx);

        controller.Handle(SurfaceEvent.Knob(0, 0, 0.9));
        Assert.Equal(0.5, state.GetFx(FXParameter.delayTime), 6);

        controller.Handle(SurfaceEvent.Knob(0, 0, 0.52));
        Assert.Equal(0.52, state.GetFx(FXParameter.delayTime), 6);

        controller.Handle(SurfaceEvent.Knob(0, 0, 0.8));
        Assert.Equal(0.8, state.GetFx(FXParameter.delayTime), 6);
    }

    [Fact]
    public void Effect_strip_faders_control_the_returns_with_takeover()
    {
        (MixState state, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.Fader(6, 0.4));
        Assert.Equal(FXParameter.delayReturn.DefaultValue(), state.GetFx(FXParameter.delayReturn), 6);

        controller.Handle(SurfaceEvent.Fader(6, 0.9));
        Assert.Equal(0.9, state.GetFx(FXParameter.delayReturn), 6);

        controller.Handle(SurfaceEvent.Fader(7, 0.25));
        Assert.Equal(FXParameter.reverbReturn.DefaultValue(), state.GetFx(FXParameter.reverbReturn), 6);
        controller.Handle(SurfaceEvent.Fader(7, 0.9));
        Assert.Equal(0.9, state.GetFx(FXParameter.reverbReturn), 6);
    }

    [Fact]
    public void Stem_faders_are_immediate()
    {
        (MixState state, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.Fader(2, 0.12));

        Assert.Equal(0.12f, state.Strips[2].Fader, 6);
    }

    [Fact]
    public void Bank_right_cycles_mix_fx_master()
    {
        (MixState state, SurfaceController controller) = NewController();
        var pages = new List<ConsolePage>();
        controller.PageChanged += () => pages.Add(controller.Page);

        Assert.Equal(ConsolePage.Mix, controller.Page);
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, false));
        Assert.Equal(ConsolePage.Fx, controller.Page);

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, false));
        Assert.Equal(ConsolePage.Master, controller.Page);

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, false));
        Assert.Equal(ConsolePage.Mix, controller.Page);

        Assert.Equal([ConsolePage.Fx, ConsolePage.Master, ConsolePage.Mix], pages);
        Assert.Equal(ConsolePage.Mix, state.Page);
    }

    [Fact]
    public void Bank_left_returns_to_mix()
    {
        (_, SurfaceController controller) = NewController();
        controller.SetPage(ConsolePage.Master);

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankLeft, 0, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankLeft, 0, false));

        Assert.Equal(ConsolePage.Mix, controller.Page);
    }

    [Fact]
    public void Both_bank_buttons_raise_panic()
    {
        (_, SurfaceController controller) = NewController();
        bool panicked = false;
        controller.PanicRequested += () => panicked = true;

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankLeft, 0, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.BankRight, 0, true));

        Assert.True(panicked);
    }

    [Fact]
    public void Effect_buttons_are_gestures_with_leds()
    {
        (_, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.Mute, 6, true));
        Assert.True(controller.Holding);
        Assert.True(controller.GetLed(SurfaceButton.Mute, 6));

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.Mute, 6, false));
        Assert.False(controller.Holding);
        Assert.False(controller.GetLed(SurfaceButton.Mute, 6));

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.RecArm, 7, true));
        Assert.True(controller.TapeStopping);
        Assert.True(controller.GetLed(SurfaceButton.RecArm, 7));
    }

    [Fact]
    public void Empty_instrument_strips_play_gestures()
    {
        (MixState state, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.Mute, 4, true));
        Assert.True(controller.SirenGate);
        Assert.True(controller.GetLed(SurfaceButton.Mute, 4));

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.Mute, 4, false));
        Assert.False(controller.SirenGate);

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.RecArm, 5, true));
        Assert.True(controller.SyndrumRoll);
        Assert.True(controller.IsInstrument(5));

        state.Strips[5].HasTrack = true;
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.RecArm, 5, true));
        Assert.False(controller.IsInstrument(5));
        Assert.True(state.Strips[5].Throw);
    }

    [Fact]
    public void Regular_buttons_toggle_the_mix()
    {
        (MixState state, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.Mute, 1, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.Solo, 2, true));
        controller.Handle(SurfaceEvent.ButtonPressed(SurfaceButton.RecArm, 3, true));

        Assert.True(state.Strips[1].Mute);
        Assert.True(state.Strips[2].Solo);
        Assert.True(state.Strips[3].Throw);
        Assert.True(controller.GetLed(SurfaceButton.Mute, 1));
        Assert.True(controller.GetLed(SurfaceButton.Solo, 2));
        Assert.True(controller.GetLed(SurfaceButton.RecArm, 3));
    }

    [Fact]
    public void Master_fader_is_immediate()
    {
        (MixState state, SurfaceController controller) = NewController();

        controller.Handle(SurfaceEvent.Master(0.33));

        Assert.Equal(0.33f, state.MasterFader, 6);
    }

    [Fact]
    public void Page_leds_follow_the_bank_law()
    {
        (_, SurfaceController controller) = NewController();
        Assert.True(controller.BankLeftLed);
        Assert.False(controller.BankRightLed);

        controller.SetPage(ConsolePage.Fx);
        Assert.False(controller.BankLeftLed);
        Assert.True(controller.BankRightLed);

        controller.SetPage(ConsolePage.Master);
        Assert.True(controller.BankLeftLed);
        Assert.True(controller.BankRightLed);
    }

    [Fact]
    public void Effect_knobs_on_mix_page_target_effect_parameters()
    {
        (MixState state, SurfaceController controller) = NewController();

        Assert.Equal(FXParameter.delayToReverb, controller.KnobParameter(7, 1));
        controller.Handle(SurfaceEvent.Knob(7, 1, 0.9));
        Assert.Equal(0, state.GetFx(FXParameter.delayToReverb), 6);

        controller.Handle(SurfaceEvent.Knob(7, 1, 0));
        controller.Handle(SurfaceEvent.Knob(7, 1, 0.3));
        Assert.Equal(0.3, state.GetFx(FXParameter.delayToReverb), 6);

        Assert.Equal(FXParameter.reverbDecay, controller.KnobParameter(6, 2));
        double current = state.GetFx(FXParameter.reverbDecay);
        controller.Handle(SurfaceEvent.Knob(6, 2, current));
        controller.Handle(SurfaceEvent.Knob(6, 2, 0.123));
        Assert.Equal(0.123, state.GetFx(FXParameter.reverbDecay), 6);
    }
}
