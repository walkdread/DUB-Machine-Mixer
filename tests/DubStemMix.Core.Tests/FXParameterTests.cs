using DubStemMix.Core.Models;

namespace DubStemMix.Core.Tests;

public class FXParameterTests
{
    [Fact]
    public void Every_default_is_normalized()
    {
        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            double value = parameter.DefaultValue();
            Assert.InRange(value, 0, 1);
        }
    }

    [Fact]
    public void Every_parameter_has_a_label_and_a_display()
    {
        foreach (FXParameter parameter in Enum.GetValues<FXParameter>())
        {
            Assert.False(string.IsNullOrWhiteSpace(parameter.Label()), parameter.ToString());
            foreach (double value in new[] { 0.0, 0.5, 1.0 })
            {
                string text = parameter.Display(value);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{parameter} @ {value}");
                Assert.DoesNotContain("NaN", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("∞∞", text);
            }
        }
    }

    [Fact]
    public void Step_lands_in_the_middle_of_each_bucket()
    {
        for (int i = 0; i < FXParameterExtensions.HighPassSteps.Length; i++)
        {
            double normalized = FXParameterExtensions.Step(i, FXParameterExtensions.HighPassSteps.Length);
            Assert.Equal(FXParameterExtensions.HighPassSteps[i],
                FXParameter.masterHighPass.Value(normalized), 3);
        }

        for (int i = 0; i < FXParameterExtensions.HeadPatterns.Length; i++)
        {
            double normalized = FXParameterExtensions.Step(i, FXParameterExtensions.HeadPatterns.Length);
            Assert.Equal(i, (int)FXParameter.delayHeads.Value(normalized));
        }
    }

    [Fact]
    public void Delay_time_is_logarithmic_and_bounded()
    {
        Assert.Equal(0.04f, FXParameter.delayTime.Value(0), 4);
        Assert.Equal(1.5f, FXParameter.delayTime.Value(1), 4);
        Assert.True(FXParameter.delayTime.Value(0.5) > 0.04f
                    && FXParameter.delayTime.Value(0.5) < 1.5f);
    }

    [Fact]
    public void Send_parameters_belong_to_their_bus()
    {
        Assert.Equal(SendBus.delay, FXParameter.delayToReverb.Bus());
        Assert.Equal(SendBus.reverb, FXParameter.reverbSend.Bus());
        Assert.Equal(SendBus.bus3, FXParameter.bus3Send.Bus());
        Assert.Null(FXParameter.masterHighPass.Bus());
        Assert.Equal(FXParameter.delayToReverb, FXParameterExtensions.BusSendFrom(SendBus.delay));
        Assert.Equal(FXParameter.reverbSend, FXParameterExtensions.BusSendFrom(SendBus.reverb));
        Assert.Equal(FXParameter.bus3Send, FXParameterExtensions.BusSendFrom(SendBus.bus3));
    }

    [Fact]
    public void Effect_strip_layout_is_complete()
    {
        Assert.Equal(2, FXParameterExtensions.EffectStripLayout.Length);
        Assert.All(FXParameterExtensions.EffectStripLayout, column => Assert.Equal(3, column.Length));
        Assert.Equal(2, FXParameterExtensions.EffectStripFaders.Length);
        Assert.Equal(8, FXParameterExtensions.Layout.Length);
        Assert.Equal(8, FXParameterExtensions.MasterLayout.Length);
    }

    [Fact]
    public void Send_label_names_the_source_and_the_target()
    {
        Assert.Equal("DLY→REV", FXParameter.delayToReverb.SendLabel(SendBus.reverb));
        Assert.Equal("REV→PHS", FXParameter.reverbSend.SendLabel(SendBus.bus3));
        Assert.Equal("TIME", FXParameter.delayTime.SendLabel(SendBus.reverb));
    }
}
