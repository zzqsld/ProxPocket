using ProxPocket.Core.Common;
using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.App.ViewModels;

public abstract class PageViewModelBase : ObservableObject
{
    protected PageViewModelBase(Pm3Service service)
    {
        Service = service;
    }

    public Pm3Service Service { get; }
    public abstract string Title { get; }

    protected async Task RunAsync(Func<CancellationToken, Task<Pm3CommandResult>> action, CancellationToken token = default)
    {
        await action(token);
    }

    protected static string Text(Pm3CommandResult result, string fallback = "") => result.LooksSuccessful ? fallback : result.RawText;
}
