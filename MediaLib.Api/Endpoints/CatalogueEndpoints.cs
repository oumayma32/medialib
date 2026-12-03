using MediaLib.Api.Data;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Endpoints;

public static class CatalogueEndpoints
{
    public static void MapCatalogue(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/livres").WithTags("Livres");

        g.MapGet("/", async ([AsParameters] LivreFiltre filtre, ILivreService s) => TypedResults.Ok(await s.RechercherAsync(filtre)))
            .WithName("ListerLivres").WithSummary("Liste paginée des livres (recherche titre/auteur, filtre catégorie, tri)")
            .Produces<PagedResult<LivreDto>>();

        g.MapGet("/recents", async (int? n, ILivreService s) => TypedResults.Ok(await s.DerniersAjoutsAsync(n ?? 8)))
            .WithName("DerniersLivres").WithSummary("Derniers livres ajoutés").Produces<IReadOnlyList<LivreDto>>();

        g.MapGet("/populaires", async (int? n, ILivreService s) => TypedResults.Ok(await s.PopulairesAsync(n ?? 8)))
            .WithName("LivresPopulaires").WithSummary("Livres les plus empruntés").Produces<IReadOnlyList<LivreDto>>();

        g.MapGet("/{id:int}/couverture", async (int id, HttpContext ctx, AppDbContext db) =>
            {
                var l = await db.Livres.AsNoTracking().Where(x => x.Id == id)
                    .Select(x => new { x.Id, x.CategorieId, x.Titre, x.AnneePublication, Auteur = x.Auteur.Prenom + " " + x.Auteur.Nom })
                    .FirstOrDefaultAsync();
                if (l is null) return Results.NotFound();
                ctx.Response.Headers.CacheControl = "public,max-age=3600";
                return Results.Text(CouvertureSvg.Generer(l.Id, l.CategorieId, l.Titre, l.Auteur, l.AnneePublication), "image/svg+xml; charset=utf-8");
            })
            .WithName("CouvertureLivre").WithSummary("Couverture du livre (image SVG générée)")
            .Produces(200, contentType: "image/svg+xml").ProducesProblem(404);

        g.MapGet("/recommandations", async (HttpContext ctx, ILivreService s) =>
                TypedResults.Ok(await s.RecommandationsAsync(ctx.User.UserId()!, 8)))
            .RequireAuthorization(Policies.PeutEmprunterLivre)
            .WithName("RecommandationsLivres").WithSummary("Livres recommandés selon vos catégories préférées")
            .Produces<IReadOnlyList<LivreDto>>().ProducesProblem(401);

        g.MapGet("/{id:int}", async (int id, ILivreService s) =>
                await s.ObtenirAsync(id) is { } l
                    ? (IResult)TypedResults.Ok(l)
                    : TypedResults.Problem(detail: "Livre introuvable.", statusCode: 404, title: "Ressource introuvable"))
            .WithName("ObtenirLivre").WithSummary("Détail d'un livre").Produces<LivreDto>().ProducesProblem(404);

        g.MapGet("/{id:int}/similaires", async (int id, ILivreService s) => TypedResults.Ok(await s.SimilairesAsync(id, 4)))
            .WithName("LivresSimilaires").WithSummary("Livres du même auteur ou de la même catégorie")
            .Produces<IReadOnlyList<LivreDto>>();

        g.MapPost("/", async (LivreEditDto dto, ILivreService s) =>
                (await s.CreerAsync(dto)).ToHttp(l => TypedResults.Created($"/api/livres/{l.Id}", l)))
            .Valide<LivreEditDto>().RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("CreerLivre").WithSummary("Créer un livre")
            .Produces<LivreDto>(201).ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(409);

        g.MapPut("/{id:int}", async (int id, LivreEditDto dto, ILivreService s) => (await s.ModifierAsync(id, dto)).ToHttp())
            .Valide<LivreEditDto>().RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("ModifierLivre").WithSummary("Modifier un livre")
            .Produces<LivreDto>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);

        g.MapDelete("/{id:int}", async (int id, ILivreService s) => (await s.SupprimerAsync(id)).ToHttp(_ => TypedResults.NoContent()))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("SupprimerLivre").WithSummary("Supprimer un livre (refusé s'il a un historique d'emprunts)")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);

        g.MapGet("/{id:int}/avis", async (int id, IAvisService s) => TypedResults.Ok(await s.ListerAsync(id)))
            .WithName("ListerAvis").WithSummary("Avis des lecteurs sur un livre").Produces<IReadOnlyList<AvisDto>>();

        g.MapPost("/{id:int}/avis", async (int id, AvisCreateDto dto, HttpContext ctx, IAvisService s) =>
                (await s.PublierAsync(ctx.User.UserId()!, id, dto)).ToHttp())
            .Valide<AvisCreateDto>().RequireAuthorization(Policies.PeutEmprunterLivre)
            .WithName("PublierAvis").WithSummary("Noter un livre déjà emprunté (une note par livre, modifiable)")
            .Produces<AvisDto>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);

        var a = app.MapGroup("/api/auteurs").WithTags("Auteurs");
        a.MapGet("/", async (IAuteurService s) => TypedResults.Ok(await s.ListerAsync()))
            .WithName("ListerAuteurs").WithSummary("Liste des auteurs").Produces<IReadOnlyList<AuteurDto>>();
        a.MapGet("/{id:int}", async (int id, IAuteurService s) =>
                await s.ObtenirAsync(id) is { } x ? (IResult)TypedResults.Ok(x)
                    : TypedResults.Problem(detail: "Auteur introuvable.", statusCode: 404, title: "Ressource introuvable"))
            .WithName("ObtenirAuteur").WithSummary("Détail d'un auteur").Produces<AuteurDto>().ProducesProblem(404);
        a.MapPost("/", async (AuteurEditDto dto, IAuteurService s) =>
                (await s.CreerAsync(dto)).ToHttp(x => TypedResults.Created($"/api/auteurs/{x.Id}", x)))
            .Valide<AuteurEditDto>().RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("CreerAuteur").WithSummary("Créer un auteur")
            .Produces<AuteurDto>(201).ProducesValidationProblem().ProducesProblem(400).ProducesProblem(401).ProducesProblem(403);
        a.MapPut("/{id:int}", async (int id, AuteurEditDto dto, IAuteurService s) => (await s.ModifierAsync(id, dto)).ToHttp())
            .Valide<AuteurEditDto>().RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("ModifierAuteur").WithSummary("Modifier un auteur")
            .Produces<AuteurDto>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        a.MapDelete("/{id:int}", async (int id, IAuteurService s) => (await s.SupprimerAsync(id)).ToHttp(_ => TypedResults.NoContent()))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("SupprimerAuteur").WithSummary("Supprimer un auteur (refusé s'il est lié à un livre)")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);

        var c = app.MapGroup("/api/categories").WithTags("Catégories");
        c.MapGet("/", async (ICategorieService s) => TypedResults.Ok(await s.ListerAsync()))
            .WithName("ListerCategories").WithSummary("Liste des catégories").Produces<IReadOnlyList<CategorieDto>>();
        c.MapGet("/{id:int}", async (int id, ICategorieService s) =>
                await s.ObtenirAsync(id) is { } x ? (IResult)TypedResults.Ok(x)
                    : TypedResults.Problem(detail: "Catégorie introuvable.", statusCode: 404, title: "Ressource introuvable"))
            .WithName("ObtenirCategorie").WithSummary("Détail d'une catégorie").Produces<CategorieDto>().ProducesProblem(404);
        c.MapPost("/", async (CategorieEditDto dto, ICategorieService s) =>
                (await s.CreerAsync(dto)).ToHttp(x => TypedResults.Created($"/api/categories/{x.Id}", x)))
            .Valide<CategorieEditDto>().RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("CreerCategorie").WithSummary("Créer une catégorie")
            .Produces<CategorieDto>(201).ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(409);
        c.MapPut("/{id:int}", async (int id, CategorieEditDto dto, ICategorieService s) => (await s.ModifierAsync(id, dto)).ToHttp())
            .Valide<CategorieEditDto>().RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("ModifierCategorie").WithSummary("Modifier une catégorie")
            .Produces<CategorieDto>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        c.MapDelete("/{id:int}", async (int id, ICategorieService s) => (await s.SupprimerAsync(id)).ToHttp(_ => TypedResults.NoContent()))
            .RequireAuthorization(Policies.PeutGererCatalogue)
            .WithName("SupprimerCategorie").WithSummary("Supprimer une catégorie (refusé si elle est liée à un livre)")
            .Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
    }
}
