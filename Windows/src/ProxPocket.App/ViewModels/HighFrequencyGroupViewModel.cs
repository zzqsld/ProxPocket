using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public sealed class HighFrequencyGroupViewModel : PageViewModelBase
{
    public HighFrequencyGroupViewModel(
        HighFrequencyViewModel iso14443a,
        Iso15ViewModel iso15693,
        FelicaViewModel felica,
        EmrtdViewModel emrtd,
        SeosViewModel seos,
        FmcosViewModel fmcos)
        : base(iso14443a.Service)
    {
        Tabs = [iso14443a, iso15693, felica, emrtd, seos, fmcos];
    }

    public override string Title => "高频卡片";

    public IReadOnlyList<PageViewModelBase> Tabs { get; }
}