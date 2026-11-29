using ProxPocket.Core.Models;
using ProxPocket.Core.Services;

namespace ProxPocket.Core.CardSystems;

public interface ICardSystemPlugin
{
    string Id { get; }
    string DisplayName { get; }
    IReadOnlyList<string> Tags { get; }
    bool CanHandle(CardInfo card, DeviceInfo? device);
    Task<Pm3CommandResult?> ReadAsync(Pm3Service service, CardInfo card, CancellationToken token);
}

public sealed class CardSystemRegistry
{
    private readonly List<ICardSystemPlugin> _plugins = [];

    public IReadOnlyList<ICardSystemPlugin> Plugins => _plugins;

    public void Register(ICardSystemPlugin plugin)
    {
        if (!_plugins.Any(p => p.Id.Equals(plugin.Id, StringComparison.OrdinalIgnoreCase)))
        {
            _plugins.Add(plugin);
        }
    }

    public ICardSystemPlugin? Resolve(CardInfo card, DeviceInfo? device) =>
        _plugins.FirstOrDefault(p => p.CanHandle(card, device));
}
