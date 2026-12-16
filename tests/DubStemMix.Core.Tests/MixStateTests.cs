using DubStemMix.Core.Audio;
using DubStemMix.Core.Models;
using DubStemMix.Core.Projects;

namespace DubStemMix.Core.Tests;

public class MixStateTests
{
    [Fact]
    public void Factory_state_has_defaults_and_is_in_sync()
    {
        var state = new MixState();

        Assert.Equal(8, state.Strips.Length);
        Assert.Equal(3, state.Buses.Length);
        Assert.Equal(0.8f, state.Strips[0].Fader);
        Assert.Equal(0.8f, state.MasterFader);
        Assert.Equal(FXParameter.delayTime.DefaultValue(), state.GetFx(FXParameter.delayTime), 6);
        Assert.Equal(0.81f, state.Buses[0].Return, 6);
        Assert.Equal(0.81f, state.Buses[1].Return, 6);
        Assert.Equal(1f, state.Buses[2].Return, 6);
    }

    [Fact]
    public void Effect_strip_faders_hold_the_returns()
    {
        var state = new MixState();

        state.SetFader(6, 0.5);
        state.SetFader(7, 0.25);

        Assert.Equal(0.5, state.GetFx(FXParameter.delayReturn), 6);
        Assert.Equal(0.25, state.GetFx(FXParameter.reverbReturn), 6);
        Assert.Equal(0.25f, state.Buses[0].Return, 6);
        Assert.Equal(0.0625f, state.Buses[1].Return, 6);
        Assert.Equal(0.8f, state.Strips[6].Fader);
        Assert.Equal(0.8f, state.Strips[7].Fader);
    }

    [Fact]
    public void Snapshot_applies_solo_mute_and_drop()
    {
        var state = new MixState();
        state.Strips[0].Solo = true;
        state.Strips[1].Mute = true;
        state.Strips[2].Keep = true;
        state.SetFader(2, 0.6);
        state.Dropping = true;

        MixSnapshot snapshot = state.ToSnapshot();

        Assert.True(snapshot.Strips[0].Solo);
        Assert.True(snapshot.Strips[1].Mute);
        Assert.Equal(0.6f, snapshot.Strips[2].Fader, 6);
        Assert.Equal(0f, snapshot.Strips[3].Fader, 6);
        Assert.Equal(8, snapshot.Strips.Length);
        Assert.Equal(3, snapshot.Buses.Length);
        Assert.Equal(state.Generation, snapshot.Generation);
    }

    [Fact]
    public void Snapshot_is_immutable_and_has_a_generation()
    {
        var state = new MixState();
        MixSnapshot first = state.ToSnapshot();
        state.SetSend(0, SendBus.delay, 0.5);
        MixSnapshot second = state.ToSnapshot();

        Assert.NotEqual(first.Generation, second.Generation);
        Assert.Equal(0f, first.Strips[0].SendDelay);
        Assert.Equal(0.5f, second.Strips[0].SendDelay);
        Assert.Equal(0.5f, second.Strips[0].SendDelay);
    }

    [Fact]
    public void Snapshot_uses_bus_send_and_return_gains()
    {
        var state = new MixState();
        state.SetFx(FXParameter.delayReturn, 0.5);
        state.SetFx(FXParameter.delayToReverb, 0.5);

        MixSnapshot snapshot = state.ToSnapshot();

        Assert.Equal(0.25f, snapshot.Buses[0].Return, 6);
        Assert.Equal(0.25f, snapshot.Buses[0].SendAmount, 6);
    }

    [Fact]
    public void Project_loading_updates_fx_names_models_and_routing()
    {
        var state = new MixState();
        var project = Project.NewProject();
        project.SetFx(FXParameter.delayFeedback, 0.2);
        project.StripNames = new Dictionary<string, string> { ["1"] = "BASS" };
        project.ReverbModel = "spring";
        project.Bus3Model = "flanger";
        project.BusSends = new Dictionary<string, string> { ["delay"] = "reverb" };
        project.Keep = [1];

        state.ApplyProject(project);

        Assert.Equal(0.2, state.GetFx(FXParameter.delayFeedback), 6);
        Assert.Equal("BASS", state.Strips[1].Name);
        Assert.Equal("spring", state.Buses[1].Model);
        Assert.Equal("flanger", state.Buses[2].Model);
        Assert.Equal(SendBus.reverb, state.Buses[0].SendTo);
        Assert.True(state.Strips[1].Keep);
        Assert.False(state.Strips[0].Keep);
    }

    [Fact]
    public void Instruments_are_available_on_empty_strips_five_and_six()
    {
        var state = new MixState();

        Assert.True(state.Strips[4].IsInstrument);
        Assert.True(state.Strips[5].IsInstrument);
        Assert.False(state.Strips[3].IsInstrument);
        state.Strips[4].HasTrack = true;
        Assert.False(state.Strips[4].IsInstrument);
    }
}
