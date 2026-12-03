using System.Security.Claims;
using MediaLib.Api.Agents;
using MediaLib.Api.Notifications;
using MediaLib.Api.Services;
using MediaLib.Shared;

namespace MediaLib.Api.Endpoints;

public static class AgentEndpoints
{
    static AgentContexte Contexte(ClaimsPrincipal u)
    {
        var nom = u.FindFirst("name")?.Value ?? "Visiteur";
        return new AgentContexte(u.UserId(), nom, u.FindAll("role").Select(c => c.Value));
    }

    public static void MapAgents(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/agents").WithTags("Agents");

        g.MapPost("/discussion", async (AssistantRequest requete, HttpContext http, IAgentsService s, CancellationToken ct) =>
            {
                var ctx = Contexte(http.User);
                return Results.Ok(await s.DiscuterAsync(ctx, requete, ct));
            })
            .Valide<AssistantRequest>().AllowAnonymous().RequireRateLimiting("assistant")
            .WithName("DiscuterAvecLesAgents").WithSummary("Dialoguer avec l'agent central, qui coordonne les agents spécialisés")
            .Produces<AgentReponse>().ProducesValidationProblem().ProducesProblem(429);

        g.MapPost("/actions/{id}/confirmer", async (string id, HttpContext http, IAgentsService s) =>
            {
                var r = await s.ConfirmerAsync(Contexte(http.User), id);
                return Results.Ok(r);
            })
            .RequireAuthorization(Policies.PeutEmprunter).RequireRateLimiting("assistant")
            .WithName("ConfirmerActionAgent").WithSummary("Confirmer une action proposée par un agent")
            .Produces<ConfirmationResultat>().ProducesProblem(401).ProducesProblem(429);

        g.MapPost("/actions/{id}/annuler", async (string id, HttpContext http, IAgentsService s) =>
                Results.Ok(await s.AnnulerAsync(Contexte(http.User), id)))
            .RequireAuthorization(Policies.PeutEmprunter)
            .WithName("AnnulerActionAgent").WithSummary("Annuler une action proposée par un agent")
            .Produces<ConfirmationResultat>().ProducesProblem(401);
        g.MapGet("/historique", async (HttpContext http, IAgentsService s) =>
        Results.Ok(await s.HistoriqueAsync(http.User.UserId()!, 100)))
    .RequireAuthorization()
    .WithName("HistoriqueAgents").WithSummary("Mon historique de conversation avec les agents")
    .Produces<IReadOnlyList<MessageHistoriqueDto>>().ProducesProblem(401);

        g.MapDelete("/historique", async (HttpContext http, IAgentsService s) =>
        {
            await s.EffacerHistoriqueAsync(http.User.UserId()!);
            return Results.Ok(true);
        })
            .RequireAuthorization()
            .WithName("EffacerHistoriqueAgents").WithSummary("Effacer mon historique de conversation")
            .Produces<bool>().ProducesProblem(401);
        g.MapGet("/", async (HttpContext http, IAgentsService s, CancellationToken ct) =>
                Results.Ok(await s.StatutAsync(Contexte(http.User), ct)))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("StatutAgents").WithSummary("État du modèle local, de WhatsApp et liste des agents")
            .Produces<AgentsStatutDto>().ProducesProblem(401).ProducesProblem(403);

        g.MapGet("/traces", async (int? max, IAgentsService s) => Results.Ok(await s.TracesAsync(max ?? 50)))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("TracesAgents").WithSummary("Journal d'audit des appels d'outils des agents")
            .Produces<IReadOnlyList<TraceAgentDto>>().ProducesProblem(401).ProducesProblem(403);

        var n = app.MapGroup("/api/notifications").WithTags("Notifications WhatsApp");

        n.MapGet("/", async (int? max, INotificationService s) => Results.Ok(await s.ListerAsync(null, max ?? 50)))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("JournalNotifications").WithSummary("Journal des messages WhatsApp (personnel)")
            .Produces<IReadOnlyList<NotificationDto>>().ProducesProblem(401).ProducesProblem(403);

        n.MapGet("/moi", async (HttpContext http, INotificationService s) => Results.Ok(await s.ListerAsync(http.User.UserId()!, 30)))
            .RequireAuthorization(Policies.PeutEmprunter)
            .WithName("MesNotifications").WithSummary("Mes messages WhatsApp")
            .Produces<IReadOnlyList<NotificationDto>>().ProducesProblem(401);

        n.MapGet("/modeles", () => Results.Ok(ModelesMessages.Definitions.Select(d => new ModeleDto(d.Nom, d.Corps, d.Usage)).ToList()))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("ModelesWhatsApp").WithSummary("Modèles de messages à créer et faire approuver dans WhatsApp Business")
            .Produces<IReadOnlyList<ModeleDto>>().ProducesProblem(401).ProducesProblem(403);

        n.MapPost("/planifier", async (bool? apercu, PlanificateurNotifications p, DistributeurNotifications d, INotificationService s, TimeProvider time, CancellationToken ct) =>
            {
                var maintenant = time.GetUtcNow().UtcDateTime;
                if (apercu ?? true)
                {
                    var plan = await p.CalculerAsync(maintenant);
                    var liste = plan.Select(x => new NotificationDto(0, x.Type, Telephone.Masquer(x.Destinataire), x.Message.Texte, "Apercu", maintenant, null, null, 0)).ToList();
                    return Results.Ok(new PlanificationResultat(liste.Count, liste));
                }
                var nombre = await p.PlanifierAsync(maintenant);
                await d.EnvoyerEnAttenteAsync(ct);
                return Results.Ok(new PlanificationResultat(nombre, await s.ListerAsync(null, 20)));
            })
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("PlanifierNotifications").WithSummary("Aperçu (apercu=true) ou planification immédiate des rappels et alertes")
            .Produces<PlanificationResultat>().ProducesProblem(401).ProducesProblem(403);

        n.MapPost("/test", async (HttpContext http, INotificationService s) => (await s.EnvoyerTestAsync(http.User.UserId()!)).ToHttp())
            .RequireAuthorization(Policies.PeutEmprunter).RequireRateLimiting("assistant")
            .WithName("MessageTestWhatsApp").WithSummary("Envoyer un message WhatsApp de test à mon numéro")
            .Produces<string>().ProducesProblem(400).ProducesProblem(401).ProducesProblem(429);
    }
}
