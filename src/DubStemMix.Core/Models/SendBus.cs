namespace DubStemMix.Core.Models;

/// <summary>The three shared effect buses of the console.</summary>
public enum SendBus
{
    delay,
    reverb,
    bus3,
}

public static class SendBusExtensions
{
    public static string Key(this SendBus bus) => bus switch
    {
        SendBus.delay => "delay",
        SendBus.reverb => "reverb",
        SendBus.bus3 => "bus3",
        _ => throw new ArgumentOutOfRangeException(nameof(bus)),
    };

    public static string DisplayName(this SendBus bus) => bus switch
    {
        SendBus.delay => "Delay",
        SendBus.reverb => "Reverb",
        SendBus.bus3 => "Bus 3",
        _ => throw new ArgumentOutOfRangeException(nameof(bus)),
    };

    public static string ShortName(this SendBus bus) => bus switch
    {
        SendBus.delay => "DLY",
        SendBus.reverb => "REV",
        SendBus.bus3 => "PHS",
        _ => throw new ArgumentOutOfRangeException(nameof(bus)),
    };

    public static SendBus? FromKey(string? key) => key?.ToLowerInvariant() switch
    {
        "delay" or "dly" => SendBus.delay,
        "reverb" or "rev" => SendBus.reverb,
        "bus3" or "b3" => SendBus.bus3,
        _ => null,
    };
}
