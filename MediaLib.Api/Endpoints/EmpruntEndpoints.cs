using MediaLib.Api.Services;
using MediaLib.Shared;

namespace MediaLib.Api.Endpoints;

public static class EmpruntEndpoints
{
    public static void MapEmprunts(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/emprunts").WithTags("Emprunts");

        g.MapPost("/", async (EmpruntCreateDto dto, HttpContext ctx, IEmpruntService s) =>
                (await s.EmprunterAsync(ctx.User.UserId()!, dto.LivreId)).ToHttp(e => TypedResults.Created($"/api/emprunts/{e.Id}", e)))
            .Valide<EmpruntCreateDto>().RequireAuthorization(Policies.PeutEmprunterLivre)
            .WithName("EmprunterLivre").WithSummary("Emprunter un livre (21 jours, 5 emprunts en cours maximum)")
            .Produces<EmpruntDto>(201).ProducesValidationProblem().ProducesProblem(401).ProducesProblem(404).ProducesProblem(409);

        g.MapGet("/moi", async (HttpContext ctx, IEmpruntService s) => TypedResults.Ok(await s.MesEmpruntsAsync(ctx.User.UserId()!)))
            .RequireAuthorization(Policies.PeutEmprunterLivre)
            .WithName("MesEmprunts").WithSummary("Mes emprunts en cours et mon historique")
            .Produces<IReadOnlyList<EmpruntDto>>().ProducesProblem(401);

        g.MapGet("/{id:int}", async (int id, HttpContext ctx, IEmpruntService s) =>
            {
                var gestionnaire = ctx.User.IsInRole(Roles.Bibliothecaire) || ctx.User.IsInRole(Roles.Admin);
                return (await s.ObtenirAsync(id, ctx.User.UserId()!, gestionnaire)).ToHttp();
            })
            .RequireAuthorization(Policies.PeutEmprunter)
            .WithName("ObtenirEmprunt").WithSummary("Détail d'un emprunt (le sien, ou n'importe lequel pour le personnel)")
            .Produces<EmpruntDto>().ProducesProblem(401).ProducesProblem(404);

        g.MapPost("/{id:int}/retour", async (int id, IEmpruntService s) => (await s.RetournerAsync(id)).ToHttp())
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("RetourEmprunt").WithSummary("Enregistrer le retour d'un livre")
            .Produces<EmpruntDto>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);

        g.MapGet("/", async (bool? enRetard, bool? enCours, DateOnly? du, DateOnly? au, IEmpruntService s) =>
            {
                var minimum = new DateOnly(2000, 1, 1);
                var maximum = new DateOnly(2100, 12, 31);
                var erreurs = new Dictionary<string, string[]>();
                if (du is { } d1 && (d1 < minimum || d1 > maximum)) erreurs["du"] = ["Date de début hors limites (2000 à 2100)."];
                if (au is { } d2 && (d2 < minimum || d2 > maximum)) erreurs["au"] = ["Date de fin hors limites (2000 à 2100)."];
                if (du is { } a && au is { } b && a > b) erreurs["au"] = ["La date de fin doit être postérieure ou égale à la date de début."];
                if (erreurs.Count > 0) return Results.ValidationProblem(erreurs);
                var liste = await s.ListerAsync(enRetard, enCours,
                    du?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), au?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                return Results.Ok(liste);
            })
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("ListerEmprunts").WithSummary("Tous les emprunts, filtrables (enRetard, enCours, du, au)")
            .Produces<IReadOnlyList<EmpruntDto>>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403);

        app.MapGet("/api/stats", async (IStatsService s) => TypedResults.Ok(await s.CalculerAsync()))
            .RequireAuthorization(Policies.PeutGererCatalogue).WithTags("Tableau de bord")
            .WithName("Statistiques").WithSummary("Indicateurs du tableau de bord (personnel)")
            .Produces<StatsDto>().ProducesProblem(401).ProducesProblem(403);
    }
}
