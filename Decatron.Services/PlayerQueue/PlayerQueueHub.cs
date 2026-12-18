using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// /hubs/playerqueue. El panel se une al grupo del canal y recibe <c>PlayerQueueChanged</c> (sin datos) cada vez que la cola cambia;
    /// entonces pide el estado por la API con sesión, que es la que muestra el Riot ID. El aviso no lleva nada privado.
    /// El overlay de OBS (F6) no usa este hub: va por /hubs/overlay con la clave de la cuenta (PlayerQueueOverlay).
    /// </summary>
    public sealed class PlayerQueueHub : Hub
    {
        public const string ChangedEvent = "PlayerQueueChanged";
        public static string Group(long ownerId) => $"pq_{ownerId}";

        public Task Watch(long ownerId) => Groups.AddToGroupAsync(Context.ConnectionId, Group(ownerId));
        public Task Unwatch(long ownerId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(ownerId));
    }

    /// <summary>Conecta el evento <see cref="PlayerQueueService.Changed"/> con el hub. Se crea al arrancar (Program.cs).</summary>
    public sealed class PlayerQueueNotifier
    {
        public PlayerQueueNotifier(PlayerQueueService queue, IHubContext<PlayerQueueHub> hub)
        {
            queue.Changed += owner => hub.Clients.Group(PlayerQueueHub.Group(owner)).SendAsync(PlayerQueueHub.ChangedEvent, owner);
        }
    }
}
