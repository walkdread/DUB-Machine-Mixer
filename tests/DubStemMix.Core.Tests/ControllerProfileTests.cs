using DubStemMix.Core.Midi;

namespace DubStemMix.Core.Tests;

public class ControllerProfileTests
{
    private readonly ControllerProfile _profile = ControllerProfile.MidiMix;

    [Fact]
    public void Factory_knobs_decode_to_their_strip_and_row()
    {
        for (int strip = 0; strip < 8; strip++)
        {
            for (int row = 0; row < 3; row++)
            {
                int cc = _profile.KnobCC[strip][row];
                SurfaceEvent? decoded = _profile.Decode(0xB0, cc, 127);
                Assert.NotNull(decoded);
                Assert.Equal(SurfaceEventKind.Knob, decoded.Value.Kind);
                Assert.Equal(strip, decoded.Value.Strip);
                Assert.Equal(row, decoded.Value.Row);
                Assert.Equal(1, decoded.Value.Value, 6);
            }
        }
    }

    [Fact]
    public void Factory_faders_and_master_decode()
    {
        for (int strip = 0; strip < 8; strip++)
        {
            SurfaceEvent? decoded = _profile.Decode(0xB0, _profile.FaderCC[strip], 64);
            Assert.NotNull(decoded);
            Assert.Equal(SurfaceEventKind.Fader, decoded.Value.Kind);
            Assert.Equal(strip, decoded.Value.Strip);
            Assert.Equal(64 / 127.0, decoded.Value.Value, 6);
        }

        SurfaceEvent? master = _profile.Decode(0xB0, _profile.MasterCC, 0);
        Assert.NotNull(master);
        Assert.Equal(SurfaceEventKind.Master, master.Value.Kind);
        Assert.Equal(0, master.Value.Value);
    }

    [Fact]
    public void Note_on_and_off_carry_the_pressed_state()
    {
        SurfaceEvent? muteOn = _profile.Decode(0x90, _profile.MuteNotes[2], 127);
        Assert.NotNull(muteOn);
        Assert.Equal(SurfaceButton.Mute, muteOn.Value.Button);
        Assert.Equal(2, muteOn.Value.Strip);
        Assert.True(muteOn.Value.Pressed);

        SurfaceEvent? muteOff = _profile.Decode(0x80, _profile.MuteNotes[2], 0);
        Assert.NotNull(muteOff);
        Assert.False(muteOff.Value.Pressed);

        SurfaceEvent? solo = _profile.Decode(0x90, _profile.SoloNotes[5], 100);
        Assert.NotNull(solo);
        Assert.Equal(SurfaceButton.Solo, solo.Value.Button);
        Assert.Equal(5, solo.Value.Strip);

        SurfaceEvent? rec = _profile.Decode(0x90, _profile.RecArmNotes[7], 1);
        Assert.NotNull(rec);
        Assert.Equal(SurfaceButton.RecArm, rec.Value.Button);
        Assert.Equal(7, rec.Value.Strip);
    }

    [Fact]
    public void Bank_buttons_and_solo_mode_are_recognized()
    {
        Assert.Equal(SurfaceButton.BankLeft,
            _profile.Decode(0x90, _profile.BankLeftNote, 127)!.Value.Button);
        Assert.Equal(SurfaceButton.BankRight,
            _profile.Decode(0x90, _profile.BankRightNote, 127)!.Value.Button);
        Assert.Equal(SurfaceButton.SoloMode,
            _profile.Decode(0x90, _profile.SoloModeNote!.Value, 127)!.Value.Button);
    }

    [Fact]
    public void Unknown_and_non_channel_messages_are_ignored()
    {
        Assert.Null(_profile.Decode(0xB0, 99, 1));
        Assert.Null(_profile.Decode(0x90, 99, 127));
        Assert.Null(_profile.Decode(0xE0, 0, 64));
        Assert.Null(_profile.Decode(0xB0, 99, 1));
        Assert.Equal("CC 99 on channel 1", ControllerProfile.UnmappedDescription(0xB0, 99));
        Assert.Equal("note 99 on channel 2", ControllerProfile.UnmappedDescription(0x91, 99));
        Assert.Null(ControllerProfile.UnmappedDescription(0xE0, 99));
    }
}
