using System.Windows.Input;
using System.Windows.Media;
using DubStemMix.Core.Models;

namespace DubStemMix.App.ViewModels;

/// <summary>The three bus cards above the strips: model, return and a small activity meter.</summary>
public sealed class BusViewModel : ObservableObject
{
    private readonly Action<BusViewModel> _open;
    private readonly Action<BusViewModel>? _cycleModel;
    private string _modelLabel = string.Empty;
    private string _info = string.Empty;
    private string _returnText = string.Empty;
    private double _level;

    public BusViewModel(SendBus bus, string title, Brush accent, Action<BusViewModel> open,
        Action<BusViewModel>? cycleModel = null)
    {
        Bus = bus;
        Title = title;
        Accent = accent;
        _open = open;
        _cycleModel = cycleModel;
        OpenCommand = new RelayCommand(() => _open(this));
        CycleModelCommand = new RelayCommand(() => _cycleModel?.Invoke(this),
            () => _cycleModel is not null);
    }

    public SendBus Bus { get; }
    public string Title { get; }
    public Brush Accent { get; }
    public ICommand OpenCommand { get; }
    public ICommand CycleModelCommand { get; }
    public bool CanCycleModel => _cycleModel is not null;

    public string ModelLabel
    {
        get => _modelLabel;
        set => SetProperty(ref _modelLabel, value);
    }

    public string Info
    {
        get => _info;
        set => SetProperty(ref _info, value);
    }

    public string ReturnText
    {
        get => _returnText;
        set => SetProperty(ref _returnText, value);
    }

    public double Level
    {
        get => _level;
        set => SetProperty(ref _level, Math.Clamp(value, 0, 1));
    }
}
