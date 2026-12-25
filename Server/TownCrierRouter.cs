using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using TownCrier.Server.Events;
using TownCrier.Server.Services;

namespace TownCrier.Server;

[Injectable(TypePriority = OnLoadOrder.Routers + 1)]
public sealed class TownCrierRouter(JsonUtil jsonUtil, EventManager events, PriceService prices) : StaticRouter(jsonUtil, [
    new RouteAction<RaidEventRequest>("/client/towncrier/event", async (_, request, _, _, _) => { events.Publish(request.ToEvent()); return "null"; }),
    new RouteAction<EmptyRequestData>("/client/towncrier/prices", async (_, _, _, _, _) => prices.GetPricesJson())
]) { }
